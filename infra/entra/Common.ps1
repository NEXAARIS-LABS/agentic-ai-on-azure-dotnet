#Requires -Version 7.2
# Shared by setup.ps1 and teardown.ps1. Nothing here prints a tenant id, a client id or a secret.

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:Graph = 'https://graph.microsoft.com/v1.0'
$script:GraphAttempts = 6
$script:GraphRetrySeconds = 3
$script:Here = $PSScriptRoot
$script:Root = Resolve-Path (Join-Path $PSScriptRoot '../..')
$script:AppHost = Join-Path $script:Root 'src/AppHost'
$script:Manifest = Get-Content (Join-Path $PSScriptRoot 'apps.json') -Raw | ConvertFrom-Json

. (Join-Path $PSScriptRoot '../TimeLimit.ps1')
# How long one Azure CLI call may take, in seconds, or 0 for no limit. preflight.ps1 sets one, so that a CLI that never
# answers fails a check instead of hanging. The scripts that change things wait as long as a change takes.
$script:AzTimeoutSeconds = 0

# Runs the Azure CLI within $script:AzTimeoutSeconds and returns Invoke-WithTimeLimit's result, with $LASTEXITCODE set.
# Throws a TimeoutException if it doesn't answer in time.
function Invoke-AzCli([string[]] $Arguments) {
    $run = Invoke-WithTimeLimit az $Arguments -Seconds $script:AzTimeoutSeconds
    if (-not $run.Found) {
        throw [Management.Automation.CommandNotFoundException]::new('The Azure CLI (az) is needed, and it isn''t on PATH. Nothing was changed.')
    }
    if ($run.TimedOut) {
        # The first two words name the command; the arguments after them can hold ids.
        $command = @($Arguments | Select-Object -First 2) -join ' '
        throw [TimeoutException]::new("The Azure CLI didn't answer within $script:AzTimeoutSeconds seconds (az $command). It may be renewing the sign-in, or waiting on a slow or blocked network: check the connection and any proxy, run az account show in a terminal to see whether it answers there, and sign in again with az login if it asks. Nothing was changed.")
    }
    $global:LASTEXITCODE = $run.ExitCode
    return $run
}

# Reads tenant.local.json. A file that isn't a JSON object stops with a message that says only where the error is:
# PowerShell's own message quotes the text around it, and the file holds ids.
function Read-PinFile([string] $File) {
    $pins = $null
    try {
        $pins = Get-Content $File -Raw | ConvertFrom-Json -ErrorAction Stop
    }
    catch {
        $where = if ("$($_.Exception.Message)" -match 'line (\d+), position (\d+)' -and [int]$Matches[1] -gt 0) { " (line $($Matches[1]), position $($Matches[2]))" } else { '' }
        throw "tenant.local.json isn't valid JSON$where. Write it again as in 4.2 of docs/getting-started.md. Nothing was changed."
    }
    if ($pins -isnot [Management.Automation.PSCustomObject]) {
        throw "tenant.local.json doesn't hold a JSON object. Write it again as in 4.2 of docs/getting-started.md. Nothing was changed."
    }
    return $pins
}

# Stops unless the Azure CLI is signed in to the one tenant named in tenant.local.json, which git ignores.
function Assert-AllowedTenant {
    $file = Join-Path $script:Here 'tenant.local.json'
    if (-not (Test-Path $file)) {
        throw "Create infra/entra/tenant.local.json from tenant.local.json.example, with the id of the only tenant these scripts may change. Nothing was changed."
    }

    $pins = Read-PinFile $file
    $allowed = if ($pins.PSObject.Properties['tenantId']) { "$($pins.tenantId)" } else { '' }
    $parsed = [guid]::Empty
    if (-not [guid]::TryParse($allowed, [ref]$parsed) -or $parsed -eq [guid]::Empty) {
        throw "tenant.local.json must hold a tenantId that is a GUID. Nothing was changed."
    }

    if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
        throw "The Azure CLI (az) is needed. Nothing was changed."
    }

    $account = Invoke-AzCli @('account', 'show', '--query', 'tenantId', '--output', 'tsv')
    $signedIn = $account.Lines | Select-Object -First 1
    if ($account.ExitCode -ne 0 -or -not $signedIn) {
        throw "The Azure CLI isn't signed in. Run 'az login --allow-no-subscriptions' with your own tenant. Nothing was changed."
    }

    if (-not [string]::Equals($signedIn.Trim(), $parsed.ToString(), [StringComparison]::OrdinalIgnoreCase)) {
        throw "The Azure CLI is signed in to a tenant that isn't the one in tenant.local.json. These scripts refuse to change any other tenant. Nothing was changed."
    }

    Write-Host 'The signed-in tenant matches tenant.local.json.'
    $script:AllowedTenant = $parsed.ToString()
    return $script:AllowedTenant
}

# A token for Microsoft Graph in the allowed tenant, from the Azure CLI, kept only in memory and reused until shortly
# before it expires. It is never printed.
function Get-GraphToken {
    # The Azure CLI returns the token as text, and Invoke-RestMethod's -Token takes a SecureString.
    [Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingConvertToSecureStringWithPlainText', '')]
    param()

    if (-not (Test-Path variable:script:AllowedTenant)) {
        throw 'Assert-AllowedTenant must run before Microsoft Graph is called.'
    }

    if ((Test-Path variable:script:GraphToken) -and $script:GraphTokenExpires -gt [DateTimeOffset]::UtcNow.AddMinutes(5)) {
        return $script:GraphToken
    }

    $json = az account get-access-token --resource-type ms-graph --tenant $script:AllowedTenant --output json --only-show-errors 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $json) {
        throw "The Azure CLI couldn't get a token for Microsoft Graph in the allowed tenant."
    }

    $token = $json | Out-String | ConvertFrom-Json
    if (-not [string]::Equals($token.tenant, $script:AllowedTenant, [StringComparison]::OrdinalIgnoreCase)) {
        throw "The Azure CLI gave a token for a tenant that isn't the one in tenant.local.json."
    }

    $script:GraphToken = ConvertTo-SecureString $token.accessToken -AsPlainText -Force
    $script:GraphTokenExpires = [DateTimeOffset]::UtcNow.AddMinutes(30)
    if ($token.PSObject.Properties['expires_on'] -and $token.expires_on) {
        $script:GraphTokenExpires = [DateTimeOffset]::FromUnixTimeSeconds([long]$token.expires_on)
    }
    return $script:GraphToken
}

# Calls Microsoft Graph with a token from the Azure CLI. The request doesn't go through az itself: on Windows az is a
# batch file, and cmd.exe misreads the parentheses, quotes and ampersands in Graph's query strings.
function Invoke-Graph {
    param(
        [Parameter(Mandatory)] [ValidateSet('GET', 'POST', 'PATCH', 'DELETE')] [string] $Method,
        [Parameter(Mandatory)] [string] $Path,
        [object] $Body,
        # For a call about an object made moments before: Graph can answer 400 or 404 until the new object has reached
        # every replica, so these are tried again a few times before giving up.
        [switch] $AfterCreate
    )

    # A path from Graph itself, such as the next page of a list, is already a whole URL.
    $uri = if ($Path.StartsWith("$script:Graph/", [StringComparison]::Ordinal)) { $Path } else { "$script:Graph$Path" }
    $request = @{
        Method         = $Method
        Uri            = $uri
        Authentication = 'Bearer'
        Token          = Get-GraphToken
        ContentType    = 'application/json; charset=utf-8'
    }
    if ($null -ne $Body) {
        $request.Body = $Body | ConvertTo-Json -Depth 10
    }

    for ($attempt = 1; ; $attempt++) {
        try {
            return Invoke-RestMethod @request
        }
        catch {
            $response = $_.Exception.PSObject.Properties['Response']
            $status = if ($response -and $response.Value) { [int]$response.Value.StatusCode } else { 0 }
            if (-not $AfterCreate -or $status -notin 400, 404 -or $attempt -ge $script:GraphAttempts) {
                throw (Get-GraphFailureMessage -Method $Method -Path $Path -Failure $_)
            }

            Start-Sleep -Seconds ($script:GraphRetrySeconds * $attempt)
        }
    }
}

# The message for a refusal, with Graph's own error code and message, which say what to fix, such as missing
# permissions. Ids are hidden.
function Get-GraphFailureMessage([string] $Method, [string] $Path, [Management.Automation.ErrorRecord] $Failure) {
    $detail = ''
    if ($Failure.ErrorDetails -and $Failure.ErrorDetails.Message) {
        # A body that isn't JSON, such as a proxy's error page, keeps the plain message.
        try {
            $reason = ($Failure.ErrorDetails.Message | ConvertFrom-Json).error
            if ($reason) { $detail = ": $($reason.code): $($reason.message)" }
        }
        catch {
            $detail = ''
        }
    }
    return "Microsoft Graph refused $Method $($Path.Replace($script:Graph, ''))$detail" -replace '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}', '{id}'
}

# Every item of a Graph list, following its pages. The caller wraps the call in @() to count it: PowerShell passes an
# empty list on as nothing and a list of one as the item itself, and strict mode has no Count on nothing.
function Get-GraphList([Parameter(Mandatory)] [string] $Path) {
    $next = $Path
    while ($next) {
        $page = Invoke-Graph -Method GET -Path $next
        foreach ($item in @($page.value)) { $item }
        $link = $page.PSObject.Properties['@odata.nextLink']
        $next = if ($link) { $link.Value } else { $null }
    }
}

# The app registrations these scripts made: their names start with the prefix, and they carry the tag. Wrap the call
# in @(), as above.
function Get-OurApps {
    Get-GraphList "/applications?`$filter=startswith(displayName,'$($script:Manifest.namePrefix)')" | Where-Object {
        $_.displayName.StartsWith($script:Manifest.namePrefix, [StringComparison]::Ordinal) -and @($_.tags) -contains $script:Manifest.tag
    }
}

# Sets the AppHost's user-secrets from a hashtable, through standard input, so that no secret is on a command line.
function Set-AppHostSecrets([hashtable] $Values) {
    $Values | ConvertTo-Json | dotnet user-secrets set --project $script:AppHost | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'dotnet user-secrets failed.' }
}

# The user-secrets keys that setup.ps1 writes, so that teardown.ps1 removes exactly those.
function Get-SecretKeys {
    $keys = @('Parameters:entra-tenant-id')
    foreach ($service in 'web', 'api', 'mcp', 'dab') { $keys += "Parameters:entra-$service-client-id" }
    foreach ($service in 'web', 'api', 'mcp') { $keys += "Parameters:entra-$service-client-secret" }
    foreach ($client in 'DocumentsAndData', 'DocumentsOnly') {
        $keys += "EntraTests:${client}:ClientId"
        $keys += "EntraTests:${client}:ClientSecret"
    }

    return $keys
}
