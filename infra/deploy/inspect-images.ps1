#Requires -Version 7.2
<#
.SYNOPSIS
Pulls the six deployable images without credentials and reports what they hold. Changes nothing in Azure or GitHub.

.DESCRIPTION
For each image, built by the Images workflow and tagged with a commit, it reports:
- Public: whether it can be pulled without signing in. Docker runs with an empty configuration folder, so no stored
  credentials or credential helpers are used. Container Apps pulls the images the same way.
- User: whether it runs as a user other than root.
- Environment: the names of the variables it sets, and whether any of them looks like a secret. Values aren't shown.
- Revision: whether its org.opencontainers.image.revision label, if it has one, names the commit.
- Files: whether the app's files hold anything that looks like a secret: a private key, a storage account key, a
  shared access signature, a token, a password in a connection string, or a client secret. In the settings files it
  also looks for GUIDs, email addresses and tenant domains, which would be ids or user names.
- Settings: whether each settings file in the image is the same as the file in the repository at that commit.

Each finding names the file and the kind of match, never the value. It exits with 1 if any check fails.

It needs Docker and Git, and the commit in the local repository (git fetch). Images it pulled are removed afterwards
unless -KeepImages is given; images that were already on this computer are left.

.EXAMPLE
pwsh infra/deploy/inspect-images.ps1 -Tag $env:TF_VAR_image_tag

.EXAMPLE
pwsh infra/deploy/inspect-images.ps1 -Tag 0123456789abcdef0123456789abcdef01234567 -Image api, dab
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingWriteHost', '', Justification = 'Output for a person at a console.')]
[CmdletBinding()]
param(
    # The commit the Images workflow built, as its summary printed it.
    [Parameter(Mandatory)]
    [ValidatePattern('^[0-9a-f]{40}$')]
    [string] $Tag,

    [ValidatePattern('^[a-z0-9.-]+(/[a-z0-9._-]+)+$')]
    [string] $Registry = 'ghcr.io/nexaaris-labs/agentic-ai-on-azure-dotnet',

    # Some of web, api, mcp, indexer, migrator and dab, as a list or separated by commas.
    [string[]] $Image = @('web', 'api', 'mcp', 'indexer', 'migrator', 'dab'),

    [switch] $KeepImages
)

. (Join-Path $PSScriptRoot 'Guard.ps1')

# Where each image keeps the app, and where its settings files come from in the repository.
$script:Images = [ordered]@{
    web      = @{ Folder = 'app'; Source = 'src/Web' }
    api      = @{ Folder = 'app'; Source = 'src/ApiService' }
    mcp      = @{ Folder = 'app'; Source = 'src/McpServer' }
    indexer  = @{ Folder = 'app'; Source = 'src/Indexer' }
    migrator = @{ Folder = 'app'; Source = 'src/DatabaseMigrator' }
    dab      = @{ Folder = 'App'; Source = 'src/AppHost/entra'; Settings = @('dab-config.json') }
}

$script:TextExtensions = @('.json', '.xml', '.config', '.yaml', '.yml', '.txt', '.env', '.ini', '.properties', '.sh', '.ps1', '.cs', '.pem', '.key', '.crt', '.cer', '.md', '.html', '.js')
$script:ForbiddenFiles = @('*.pfx', '*.p12', '*.pem', '*.key', 'id_rsa*', '.env', 'secrets.json', '*.publishsettings', '*.user')
$script:SecretPatterns = [ordered]@{
    'a private key'                         = '-----BEGIN (?:RSA |EC |OPENSSH |ENCRYPTED )?PRIVATE KEY-----'
    'a storage account key'                 = '(?i)AccountKey\s*=\s*[A-Za-z0-9+/=]{20,}'
    'a shared access signature'             = '(?i)(?:SharedAccessSignature\s*=|[?&]sig=[A-Za-z0-9%+/=]{20,})'
    'a shared access key'                   = '(?i)SharedAccessKey\s*=\s*[A-Za-z0-9+/=]{20,}'
    # Not a placeholder such as password=... or password=<value>, which schemas and samples use: the whole value must
    # be the placeholder, so password=xxxSecret is still found.
    'a password in a connection string'     = '(?i)(?:Password|Pwd)\s*=\s*(?!(?:\.{3,}|\*{3,}|x{3,})(?:[;,"''\s]|$))[^;"''\s{}$<>]{3,}'
    'a client secret'                       = '(?i)client_?secret"?\s*[:=]\s*"?[A-Za-z0-9~._-]{8,}'
    'a token (JWT)'                         = 'eyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}'
    'a GitHub token'                        = '(?:gh[pousr]_[A-Za-z0-9]{36}|github_pat_[A-Za-z0-9_]{40,})'
    'an AWS access key'                     = '\bAKIA[0-9A-Z]{16}\b'
    'a tenant domain'                       = '(?i)[a-z0-9-]+\.onmicrosoft\.com'
}
$script:SettingsPatterns = [ordered]@{
    'a GUID'          = '\b(?!00000000-0000-0000-0000-000000000000)[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b'
    'an email address' = '[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}'
}
# Names of environment variables that would hold a secret if they had a value.
$script:SecretNames = '(?i)(KEY|SECRET|PASSWORD|PWD|TOKEN|CONNECTIONSTRING|CREDENTIAL|SAS)'

# pwsh -File passes "api,dab" as one argument, so a list separated by commas is split here.
$Image = @($Image | ForEach-Object { "$_" -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ } | Select-Object -Unique)
$unknown = @($Image | Where-Object { -not $script:Images.Contains($_) })
if ($unknown.Count -gt 0 -or $Image.Count -eq 0) {
    throw "-Image takes some of $($script:Images.Keys -join ', '), not $($unknown -join ', '). Nothing was pulled."
}

foreach ($tool in 'docker', 'git') {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool is needed to inspect the images. Nothing was pulled." }
}
& git -C $script:DeployRoot cat-file -e "$Tag^{commit}" 2>$null
if ($LASTEXITCODE -ne 0) {
    throw 'That commit is not in this repository. Run git fetch, or check the tag the Images workflow printed. Nothing was pulled.'
}

$script:Failures = 0
function Write-Check([ValidateSet('PASS', 'FAIL', 'NOTE')] [string] $Outcome, [string] $Name, [string] $Text) {
    if ($Outcome -eq 'FAIL') { $script:Failures++ }
    ('{0,-5} {1,-9} {2}' -f $Outcome, $Name, $Text) | Write-Safe
}

# The content of a text file, with line endings and a byte order mark made the same, so a file checked out on Windows
# compares equal to the one built on Linux.
function Get-NormalText([string] $Text) { ($Text -replace "^`u{FEFF}", '' -replace "`r`n", "`n").TrimEnd() }

$empty = Join-Path ([IO.Path]::GetTempPath()) "inspect-images-$([guid]::NewGuid().ToString('n'))"
$config = Join-Path $empty 'docker-config'
New-Item -ItemType Directory -Path $config -Force | Out-Null
# Docker reads only this folder's config.json for credentials. A config with no credentials at all would make it look
# for the platform's credential helper, such as wincred on Windows, which may hold a sign-in to the registry. One
# entry for a host that doesn't exist stops that: no credential store or helper is used, and the registry is asked
# anonymously. DOCKER_AUTH_CONFIG, which Docker reads as credentials too, is removed while the script runs.
'{ "auths": { "no-credentials.invalid": {} } }' | Set-Content -Path (Join-Path $config 'config.json') -Encoding utf8NoBOM
$authConfig = $env:DOCKER_AUTH_CONFIG
Remove-Item env:DOCKER_AUTH_CONFIG -ErrorAction SilentlyContinue
function Invoke-Docker { & docker --config $config @args 2>&1 | ForEach-Object { "$_" } }

Write-Host "Inspecting $($Image.Count) images tagged with the commit $($Tag.Substring(0, 12)), pulled without credentials."
Write-Host ''
$checked = 0
try {
    foreach ($name in $Image) {
        $definition = $script:Images[$name]
        $reference = "$Registry/${name}:$Tag"
        $checked++

        Invoke-Docker image inspect $reference --format '{{.Id}}' | Out-Null
        $wasHere = $LASTEXITCODE -eq 0
        $pull = @(Invoke-Docker pull --quiet $reference)
        if ($LASTEXITCODE -ne 0) {
            $why = if (($pull -join ' ') -match '(?i)denied|unauthorized|forbidden') { 'it is private, or needs signing in: make the package public (README, Deploy to Azure, step 2)' }
            elseif (($pull -join ' ') -match '(?i)not found|manifest unknown') { 'no image has that tag: check the tag the Images workflow printed' }
            else { "Docker said: $($pull | Select-Object -Last 1)" }
            Write-Check FAIL $name "Public: can't be pulled without credentials. $why."
            continue
        }
        Write-Check PASS $name 'Public: pulled without credentials.'

        $container = $null
        $folder = Join-Path $empty $name
        try {
            $settings = (Invoke-Docker image inspect $reference --format '{{json .Config}}') -join "`n" | ConvertFrom-Json

            $user = if ($settings.PSObject.Properties['User']) { "$($settings.User)" } else { '' }
            # USER is user[:group]. Only the user decides root: 0:1654 and root:app run as root too, and so does 00.
            $userPart = ($user -split ':', 2)[0].Trim()
            if (-not $userPart -or $userPart -eq 'root' -or $userPart -match '^0+$') { Write-Check FAIL $name 'User: runs as root.' }
            else { Write-Check PASS $name "User: runs as $user, not root." }

            $variables = @(if ($settings.PSObject.Properties['Env']) { $settings.Env })
            $names = @($variables | ForEach-Object { ("$_" -split '=', 2)[0] })
            $risky = @($variables | Where-Object {
                    $pair = "$_" -split '=', 2
                    $pair.Count -eq 2 -and $pair[1] -and ($pair[0] -match $script:SecretNames -or @($script:SecretPatterns.Values | Where-Object { $pair[1] -match $_ }).Count -gt 0)
                } | ForEach-Object { ("$_" -split '=', 2)[0] })
            if ($risky.Count -gt 0) { Write-Check FAIL $name "Environment: these look like secrets: $($risky -join ', ')." }
            else { Write-Check PASS $name "Environment: no secrets among $($names -join ', ')." }

            $labels = if ($settings.PSObject.Properties['Labels'] -and $settings.Labels) { $settings.Labels } else { $null }
            $revision = if ($labels -and $labels.PSObject.Properties['org.opencontainers.image.revision']) { "$($labels.'org.opencontainers.image.revision')" } else { '' }
            if (-not $revision) { Write-Check NOTE $name 'Revision: no org.opencontainers.image.revision label, so the tag is the only record of the commit.' }
            elseif ($Tag.StartsWith($revision.ToLowerInvariant()) -or $revision.ToLowerInvariant().StartsWith($Tag)) { Write-Check PASS $name 'Revision: the label names the commit.' }
            else { Write-Check FAIL $name 'Revision: the label names another commit than the tag.' }

            $container = (Invoke-Docker create $reference | Select-Object -Last 1).Trim()
            if ($LASTEXITCODE -ne 0) { throw "Docker couldn't create a container from the image." }
            Invoke-Docker cp "${container}:/$($definition.Folder)" $folder | Out-Null
            if ($LASTEXITCODE -ne 0 -or -not (Test-Path $folder)) { throw "The image has no /$($definition.Folder) folder." }

            $settingsFiles = @(if ($definition.ContainsKey('Settings')) { $definition.Settings }
                else { Get-ChildItem -LiteralPath $folder -File -Filter 'appsettings*.json' | ForEach-Object Name })

            $findings = [Collections.Generic.List[string]]::new()
            foreach ($file in Get-ChildItem -LiteralPath $folder -File -Recurse -Force) {
                $relative = "$($definition.Folder)/" + [IO.Path]::GetRelativePath($folder, $file.FullName).Replace('\', '/')
                if (@($script:ForbiddenFiles | Where-Object { $file.Name -like $_ }).Count -gt 0) {
                    $findings.Add("$relative is a kind of file that holds keys or secrets")
                    continue
                }
                if ($file.Extension.ToLowerInvariant() -notin $script:TextExtensions -or $file.Length -gt 20MB) { continue }
                $text = [IO.File]::ReadAllText($file.FullName)
                $patterns = @($script:SecretPatterns.GetEnumerator())
                if ($file.Name -in $settingsFiles) { $patterns += @($script:SettingsPatterns.GetEnumerator()) }
                foreach ($pattern in $patterns) {
                    if ($text -match $pattern.Value) { $findings.Add("$relative holds $($pattern.Key)") }
                }
            }
            if ($findings.Count -gt 0) {
                foreach ($finding in $findings) { Write-Check FAIL $name "Files: $finding." }
            }
            else { Write-Check PASS $name "Files: nothing that looks like a secret, an id or a user name in /$($definition.Folder)." }

            if ($settingsFiles.Count -eq 0) { Write-Check PASS $name 'Settings: the image has no settings file.' }
            foreach ($file in $settingsFiles) {
                $inImage = Join-Path $folder $file
                if (-not (Test-Path -LiteralPath $inImage)) { Write-Check FAIL $name "Settings: $file is missing from the image."; continue }
                $inRepository = (& git -C $script:DeployRoot show "${Tag}:$($definition.Source)/$file" 2>$null) -join "`n"
                if ($LASTEXITCODE -ne 0) { Write-Check FAIL $name "Settings: $file is not in the repository at that commit."; continue }
                if ((Get-NormalText ([IO.File]::ReadAllText($inImage))) -ceq (Get-NormalText $inRepository)) {
                    Write-Check PASS $name "Settings: $file is the same as $($definition.Source)/$file at that commit."
                }
                else { Write-Check FAIL $name "Settings: $file differs from $($definition.Source)/$file at that commit." }
            }
        }
        catch {
            Write-Check FAIL $name "The image couldn't be inspected: $($_.Exception.Message)"
        }
        finally {
            if ($container) { Invoke-Docker rm --force $container | Out-Null }
            if (-not $wasHere -and -not $KeepImages) { Invoke-Docker image rm $reference | Out-Null }
        }
    }
}
finally {
    Remove-Item -LiteralPath $empty -Recurse -Force -ErrorAction SilentlyContinue
    if ($null -ne $authConfig) { $env:DOCKER_AUTH_CONFIG = $authConfig }
}

Write-Host ''
if ($script:Failures -gt 0) {
    Write-Host "Checked $checked images: $script:Failures checks failed. Don't deploy this tag until each FAIL is understood."
    exit 1
}
Write-Host "Checked $checked images: every check passed."
exit 0
