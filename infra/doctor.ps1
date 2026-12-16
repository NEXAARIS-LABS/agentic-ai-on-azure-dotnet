#Requires -Version 7.2
<#
.SYNOPSIS
Checks that this computer can run the app, and prints PASS, WARN or FAIL for each check.

.DESCRIPTION
Checks the tools on PATH and their versions, that Docker is running, the memory, the free disk space and that the app's
ports are free. With -Entra it also checks that the Azure CLI is signed in to the tenant in infra/entra/tenant.local.json
and that setup.ps1 has written the AppHost's user-secrets. It changes nothing.

It prints no tenant id, subscription id, client id, secret, user name or path under your user profile. The tenant
check says only whether the two ids match.

Each check that runs a program gives it a few seconds, set by -TimeoutSeconds. A program that doesn't answer in that
time is stopped, and its check fails with the likely cause and what to do, rather than the doctor waiting for ever.

Exits with 1 if any check fails. A warning doesn't fail it.

.EXAMPLE
pwsh infra/doctor.ps1

.EXAMPLE
pwsh infra/doctor.ps1 -Entra
#>
[CmdletBinding()]
param(
    # Also check what signing in with Entra ID needs.
    [switch] $Entra,

    # The clone to check. This one by default.
    [string] $Root = (Split-Path $PSScriptRoot -Parent),

    # How long each check may wait for a program to answer.
    [ValidateRange(1, 300)] [int] $TimeoutSeconds = 10
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TimeLimit.ps1')

$root = (Resolve-Path $Root).Path
$script:Failures = 0
$script:Warnings = 0

function Write-Check([ValidateSet('PASS', 'WARN', 'FAIL', 'SKIP')] [string] $Outcome, [string] $Name, [string] $Detail) {
    $colour = @{ PASS = 'Green'; WARN = 'Yellow'; FAIL = 'Red'; SKIP = 'DarkGray' }[$Outcome]
    if ($Outcome -eq 'FAIL') { $script:Failures++ }
    if ($Outcome -eq 'WARN') { $script:Warnings++ }
    Write-Host ('{0,-5} {1,-30} {2}' -f $Outcome, $Name, $Detail) -ForegroundColor $colour
}

# Runs a program with the time limit. Nothing it prints is shown. Returns:
# - Late: true if it didn't answer in time and was stopped;
# - Lines: what it printed, empty if it isn't there or fails;
# - Line: the first of them that isn't blank, or $null.
function Invoke-Quietly([string] $Command, [string[]] $Arguments) {
    $run = Invoke-WithTimeLimit $Command $Arguments -Seconds $TimeoutSeconds
    $lines = if ($run.Found -and -not $run.TimedOut -and $run.ExitCode -eq 0) { @($run.Lines) } else { @() }
    [pscustomobject]@{ Late = $run.TimedOut; Lines = $lines; Line = $lines | Where-Object { "$_".Trim() } | Select-Object -First 1 }
}

# How a check that timed out begins.
$late = "didn't answer within $TimeoutSeconds seconds"

# Where Windows installers usually put a tool, to say so when it is installed but not on PATH.
function Get-KnownFolder([string] $Tool) {
    if (-not $IsWindows) { return $null }
    $folder = @{
        docker = Join-Path $env:ProgramFiles 'Docker\Docker\resources\bin'
        git    = Join-Path $env:ProgramFiles 'Git\cmd'
        az     = Join-Path ${env:ProgramFiles(x86)} 'Microsoft SDKs\Azure\CLI2\wbin'
    }[$Tool]
    if ($folder -and (Test-Path (Join-Path $folder "$Tool.*"))) { return $folder }
    return $null
}

# PASS with the version if the tool answers. -Read turns what it printed into the version to show; the first line by
# default.
function Test-OnPath([string] $Tool, [string] $Name, [string[]] $VersionArguments, [string] $Install, [string] $Stuck, [scriptblock] $Read = { param($Run) $Run.Line }) {
    $run = Invoke-Quietly $Tool $VersionArguments
    if ($run.Late) {
        Write-Check FAIL $Name "$Tool $($VersionArguments -join ' ') $late. $Stuck"
        return $false
    }
    $version = try { & $Read $run } catch { $null }
    if ($version) {
        Write-Check PASS $Name "$version".Trim()
        return $true
    }

    $known = Get-KnownFolder $Tool
    if ($known) {
        $folder = $known.Replace($env:ProgramFiles, '%ProgramFiles%')
        if (${env:ProgramFiles(x86)}) { $folder = $folder.Replace(${env:ProgramFiles(x86)}, '%ProgramFiles(x86)%') }
        Write-Check FAIL $Name "Installed in $folder, but that folder isn't on PATH. See 'Prerequisites' in docs/getting-started.md."
    }
    else {
        Write-Check FAIL $Name "Not found. $Install"
    }
    return $false
}

Write-Host 'Tools'

Write-Check PASS 'PowerShell' "$($PSVersionTable.PSVersion)"

# global.json names the SDK, and its rollForward allows a later patch of the same major and minor version.
$wanted = [version]((Get-Content (Join-Path $root 'global.json') -Raw | ConvertFrom-Json).sdk.version)
$listed = Invoke-Quietly dotnet @('--list-sdks')
$sdks = @($listed.Lines | ForEach-Object { ($_ -split ' ')[0] } | Where-Object { $_ -match '^\d+\.\d+\.\d+$' } | ForEach-Object { [version]$_ })
$matching = @($sdks | Where-Object { $_.Major -eq $wanted.Major -and $_.Minor -eq $wanted.Minor -and $_.Build -ge $wanted.Build } | Sort-Object -Descending)
if ($listed.Late) {
    Write-Check FAIL '.NET SDK' "dotnet --list-sdks $late. A first-run step or a broken install can hold it: run it in a terminal to see what it waits for, and reinstall the .NET $($wanted.Major) SDK if it hangs there too."
}
elseif ($matching.Count -gt 0) {
    Write-Check PASS '.NET SDK' "$($matching[0]) (global.json asks for $wanted or a later $($wanted.Major).$($wanted.Minor) SDK)"
}
elseif ($sdks.Count -gt 0) {
    Write-Check FAIL '.NET SDK' "None of the installed SDKs is $wanted or a later $($wanted.Major).$($wanted.Minor). Install the .NET $($wanted.Major) SDK."
}
else {
    Write-Check FAIL '.NET SDK' "dotnet isn't on PATH. Install the .NET $($wanted.Major) SDK."
}

$hung = 'Run it in a terminal to see what it waits for, and reinstall it if it hangs there too.'
Test-OnPath git 'Git' @('--version') 'Install Git.' $hung | Out-Null
$hasDocker = Test-OnPath docker 'Docker command' @('--version') 'Install Docker Desktop, or Docker Engine on Linux.' 'Docker Desktop may be part-way through an update: restart it, or reinstall it if it hangs again.'

# The docker command asks the engine, and waits for it however long it takes when the engine is stuck.
$engineStuck = 'Docker is installed but its engine isn''t responding: start or restart Docker Desktop (on Linux: sudo systemctl restart docker), wait until it says it is running, then run this again.'
if ($hasDocker) {
    $server = Invoke-Quietly docker @('info', '--format', '{{.ServerVersion}}')
    if ($server.Late) {
        Write-Check FAIL 'Docker engine running' "docker info $late. $engineStuck"
    }
    elseif ($server.Line) {
        Write-Check PASS 'Docker engine running' "Server $($server.Line)"
        $memory = Invoke-Quietly docker @('info', '--format', '{{.MemTotal}}')
        if ($memory.Late) {
            Write-Check FAIL 'Memory Docker can use' "docker info $late. $engineStuck"
        }
        elseif ($memory.Line) {
            $gib = [math]::Round([double]$memory.Line / 1GB, 1)
            if ($gib -ge 8) { Write-Check PASS 'Memory Docker can use' "$gib GiB" }
            else { Write-Check WARN 'Memory Docker can use' "$gib GiB. The containers and models need about 5 GiB on the small profile; give Docker at least 8 GiB." }
        }
    }
    else {
        Write-Check FAIL 'Docker engine running' 'The docker command works, but the engine doesn''t answer. Start Docker Desktop and wait until it says it is running.'
    }
}
else {
    Write-Check SKIP 'Docker engine running' 'Needs the docker command.'
}

Write-Host ''
Write-Host 'Computer'

$totalMemory = $null
if ($IsWindows) {
    # Windows answers through its management service (WMI), which can be stuck.
    try { $totalMemory = (Get-CimInstance Win32_ComputerSystem -OperationTimeoutSec $TimeoutSeconds).TotalPhysicalMemory }
    catch { Write-Check FAIL 'Memory' "Windows $late with the memory size: its management service (WMI) is busy or stuck. Restart the computer, then run this again." }
}
elseif ($IsLinux) { $totalMemory = [double]((Get-Content /proc/meminfo | Select-String '^MemTotal:\s+(\d+)').Matches[0].Groups[1].Value) * 1KB }
else {
    $size = Invoke-Quietly sysctl @('-n', 'hw.memsize')
    if ($size.Late) { Write-Check FAIL 'Memory' "sysctl $late. Restart the computer, then run this again." }
    elseif ($size.Line) { $totalMemory = [double]$size.Line }
}
if ($totalMemory) {
    $totalGib = [math]::Round($totalMemory / 1GB, 1)
    # A 16 GiB machine reports a little less, because the firmware and the kernel keep some.
    if ($totalGib -ge 15) { Write-Check PASS 'Memory' "$totalGib GiB" }
    else { Write-Check WARN 'Memory' "$totalGib GiB. The app with the small profile uses about 9 GiB; 16 GiB is recommended." }
}

# The repository's drive, and on Windows the system drive, where Docker Desktop keeps its images by default.
$drives = @((Get-Item $root).PSDrive)
if ($IsWindows -and $env:SystemDrive) {
    $system = Get-PSDrive -Name $env:SystemDrive.TrimEnd(':') -ErrorAction SilentlyContinue
    if ($system -and $drives.Name -notcontains $system.Name) { $drives += $system }
}
foreach ($drive in $drives) {
    $free = [math]::Round($drive.Free / 1GB, 1)
    $label = if ($IsWindows) { "Free disk on $($drive.Name):" } else { 'Free disk' }
    if ($free -ge 25) { Write-Check PASS $label "$free GB" }
    else { Write-Check WARN $label "$free GB. A first run downloads about 18 GB on the small profile, and about 37 GB with local-gpu." }
}

Write-Host ''
Write-Host 'Ports'

# The web app, the API, the MCP server and the Aspire dashboard. See 'Ports' in docs/getting-started.md.
$ports = [ordered]@{ 5300 = 'web, development sign-in'; 5301 = 'web, Entra ID'; 5310 = 'API'; 5320 = 'MCP server'; 15300 = 'Aspire dashboard'; 19300 = 'dashboard telemetry'; 20300 = 'dashboard resources' }
$listening = [System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | ForEach-Object Port
# Number keys in an ordered dictionary would be read as positions, so each entry is taken whole.
foreach ($entry in $ports.GetEnumerator()) {
    $port = $entry.Key
    if ($listening -notcontains $port) {
        Write-Check PASS "Port $port free" $entry.Value
        continue
    }

    # Which program holds it, from Windows' management service, which can be stuck. Without the answer the port still
    # fails, only without the program's name.
    $owner = $null
    if ($IsWindows) {
        $id = try {
            # State 2 is listening.
            Get-CimInstance -Namespace ROOT/StandardCimv2 -ClassName MSFT_NetTCPConnection -Filter "LocalPort = $port AND State = 2" -OperationTimeoutSec $TimeoutSeconds |
                Select-Object -First 1 -ExpandProperty OwningProcess
        }
        catch { $null }
        $owner = if ($id) { (Get-Process -Id $id -ErrorAction SilentlyContinue)?.ProcessName }
    }

    # Aspire's orchestrator (dcp) and the app's own processes hold these ports while the app runs.
    if ($owner -match '^(dcp|AgenticAi\.)') {
        Write-Check WARN "Port $port free" "Held by the app, which is running ($($entry.Value)). Stop it with Ctrl+C before starting it again."
    }
    else {
        $by = if ($owner) { " by $owner" } else { '' }
        Write-Check FAIL "Port $port free" "In use$by ($($entry.Value)). Stop whatever holds it, or the app can't start."
    }
}

# The model mode, from the AppHost's user-secrets or the environment. Only this setting is read.
$secretsId = ([xml](Get-Content (Join-Path $root 'src/AppHost/AppHost.csproj') -Raw)).Project.PropertyGroup.UserSecretsId | Where-Object { $_ } | Select-Object -First 1
$secretsFile = if ($IsWindows) { Join-Path $env:APPDATA "Microsoft/UserSecrets/$secretsId/secrets.json" } else { Join-Path $HOME ".microsoft/usersecrets/$secretsId/secrets.json" }
$secrets = if (Test-Path $secretsFile) { Get-Content $secretsFile -Raw | ConvertFrom-Json -AsHashtable } else { @{} }
$mode = if ($env:Ollama__Mode) { $env:Ollama__Mode } elseif ($secrets['Ollama:Mode']) { $secrets['Ollama:Mode'] } else { 'Cpu' }

Write-Host ''
Write-Host "Models (Ollama:Mode is $mode)"
switch ($mode) {
    'Gpu' {
        $card = Invoke-Quietly nvidia-smi @('--query-gpu=name,memory.total', '--format=csv,noheader')
        if ($card.Late) { Write-Check FAIL 'NVIDIA graphics card' "nvidia-smi $late, which usually means the graphics driver is stuck. Restart the computer, and reinstall the NVIDIA driver if it hangs again." }
        elseif ($card.Line) { Write-Check PASS 'NVIDIA graphics card' $card.Line.Trim() }
        else { Write-Check FAIL 'NVIDIA graphics card' 'nvidia-smi isn''t on PATH or found no card. Ollama:Mode=Gpu needs an NVIDIA card that Docker can use.' }
    }
    'Existing' {
        $endpoint = if ($env:Ollama__Endpoint) { $env:Ollama__Endpoint } elseif ($secrets['Ollama:Endpoint']) { $secrets['Ollama:Endpoint'] } else { 'http://localhost:11434' }
        try {
            $version = (Invoke-RestMethod "$($endpoint.TrimEnd('/'))/api/version" -TimeoutSec 5).version
            Write-Check PASS 'Your own Ollama' "Version $version answers"
        }
        catch {
            Write-Check FAIL 'Your own Ollama' 'It doesn''t answer at the Ollama:Endpoint address. Start it, or use Ollama:Mode=Cpu.'
        }
    }
    default { Write-Check PASS 'Ollama in a container' 'On the processor. Nothing to install.' }
}

if (-not $Entra) {
    Write-Host ''
    Write-Check SKIP 'Entra ID' 'Run with -Entra to check what signing in with Entra ID needs.'
}
else {
    Write-Host ''
    Write-Host 'Entra ID'

    if ($env:AZURE_CONFIG_DIR) { Write-Check PASS 'Azure CLI profile' 'AZURE_CONFIG_DIR is set, so this terminal uses its own Azure CLI sign-in.' }

    # az version, not az --version, which also asks the internet for the latest version and can take longer than that.
    $hasAz = Test-OnPath az 'Azure CLI' @('version', '--output', 'json') 'Install the Azure CLI.' $hung -Read {
        param($Run)
        $found = (($Run.Lines -join "`n") | ConvertFrom-Json).'azure-cli'
        if ($found) { "azure-cli $found" }
    }
    $file = Join-Path $root 'infra/entra/tenant.local.json'
    $allowed = $null
    if (-not (Test-Path $file)) {
        Write-Check FAIL 'tenant.local.json' 'Missing. See ''Entra ID'' in docs/getting-started.md.'
    }
    else {
        $parsed = [guid]::Empty
        # PowerShell's own error quotes the text around the mistake, and the file holds ids, so only where it is is shown.
        $pins = $null
        $unreadable = $null
        try { $pins = Get-Content $file -Raw | ConvertFrom-Json -ErrorAction Stop }
        catch {
            $where = if ("$($_.Exception.Message)" -match 'line (\d+), position (\d+)' -and [int]$Matches[1] -gt 0) { " (line $($Matches[1]), position $($Matches[2]))" } else { '' }
            $unreadable = "Isn't valid JSON$where. Write it again as in 4.2 of docs/getting-started.md."
        }
        if (-not $unreadable -and $pins -isnot [Management.Automation.PSCustomObject]) {
            $unreadable = 'Doesn''t hold a JSON object. Write it again as in 4.2 of docs/getting-started.md.'
        }
        $value = if ($unreadable) { $null } else { $pins.PSObject.Properties['tenantId']?.Value }
        if ($unreadable) {
            Write-Check FAIL 'tenant.local.json' $unreadable
        }
        elseif ([guid]::TryParse("$value", [ref]$parsed) -and $parsed -ne [guid]::Empty) {
            $allowed = $parsed.ToString()
            Write-Check PASS 'tenant.local.json' 'Holds a tenant id.'
        }
        else {
            Write-Check FAIL 'tenant.local.json' 'Its tenantId isn''t a GUID, or is the all-zero placeholder.'
        }

        $ignored = Invoke-Quietly git @('-C', $root, 'check-ignore', 'infra/entra/tenant.local.json')
        if ($ignored.Late) { Write-Check FAIL 'tenant.local.json ignored' "git check-ignore $late, so whether Git ignores the file is unknown. Run git check-ignore infra/entra/tenant.local.json in a terminal to see what it waits for. Don't commit the file meanwhile." }
        elseif ($ignored.Line) { Write-Check PASS 'tenant.local.json ignored' 'Git ignores it, so it is never committed.' }
        else { Write-Check FAIL 'tenant.local.json ignored' 'Git doesn''t ignore it. Don''t commit it; check .gitignore.' }
    }

    if ($hasAz) {
        $account = Invoke-Quietly az @('account', 'show', '--query', 'tenantId', '--output', 'tsv')
        $signedIn = $account.Line
        if ($account.Late) {
            Write-Check FAIL 'Azure CLI signed in' "az account show $late. It may be renewing the sign-in over a slow or blocked network: check the connection and any proxy, or sign in again with az login --tenant <your-tenant-id> --allow-no-subscriptions."
        }
        elseif (-not $signedIn) {
            Write-Check FAIL 'Azure CLI signed in' 'Run: az login --tenant <your-tenant-id> --allow-no-subscriptions'
        }
        elseif ($allowed) {
            if ([string]::Equals($signedIn.Trim(), $allowed, [StringComparison]::OrdinalIgnoreCase)) {
                Write-Check PASS 'Azure CLI tenant' 'Matches tenant.local.json.'
            }
            else {
                Write-Check FAIL 'Azure CLI tenant' 'Doesn''t match tenant.local.json. The scripts refuse to run until they match. To give this project its own sign-in, apart from any other tenant''s, run . infra/tools/Use-AzureProfile.ps1 in this terminal, then the az login command it prints. Or fix the file: see 4.2 in docs/getting-started.md.'
            }
        }
        else {
            Write-Check SKIP 'Azure CLI tenant' 'Needs a valid tenant.local.json.'
        }
    }

    # Names only: no value is read into the output.
    $needed = @('Parameters:entra-tenant-id') +
        @('web', 'api', 'mcp', 'dab' | ForEach-Object { "Parameters:entra-$_-client-id" }) +
        @('web', 'api', 'mcp' | ForEach-Object { "Parameters:entra-$_-client-secret" }) +
        @('DocumentsAndData', 'DocumentsOnly' | ForEach-Object { "EntraTests:${_}:ClientId"; "EntraTests:${_}:ClientSecret" })
    $missing = @($needed | Where-Object { -not $secrets.ContainsKey($_) -or -not "$($secrets[$_])" })
    if ($missing.Count -eq 0) { Write-Check PASS 'AppHost user-secrets' "All $($needed.Count) Entra settings are there." }
    else { Write-Check FAIL 'AppHost user-secrets' "$($missing.Count) of $($needed.Count) Entra settings are missing. Run: pwsh infra/entra/setup.ps1" }

    $certificate = Invoke-WithTimeLimit dotnet @('dev-certs', 'https', '--check', '--trust') -Seconds $TimeoutSeconds
    if ($certificate.TimedOut) { Write-Check FAIL 'HTTPS developer certificate' "dotnet dev-certs $late. On macOS and Linux it can wait for a keychain or password prompt: run dotnet dev-certs https --check --trust in a terminal to answer it." }
    elseif ($certificate.Found -and $certificate.ExitCode -eq 0) { Write-Check PASS 'HTTPS developer certificate' 'Trusted, for https://localhost:5301.' }
    else { Write-Check FAIL 'HTTPS developer certificate' 'Missing or not trusted. Run: dotnet dev-certs https --trust' }
}

Write-Host ''
if ($script:Failures -gt 0) {
    Write-Host "$script:Failures failed, $script:Warnings warned. Fix the failures, then run this again." -ForegroundColor Red
    exit 1
}
Write-Host "Ready. $script:Warnings warned." -ForegroundColor Green
