#Requires -Version 7.2
# Shared by setup.ps1 and teardown.ps1. Nothing here prints a tenant id, a client id or a secret.

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:Graph = 'https://graph.microsoft.com/v1.0'
$script:Here = $PSScriptRoot
$script:Root = Resolve-Path (Join-Path $PSScriptRoot '../..')
$script:AppHost = Join-Path $script:Root 'src/AppHost'
$script:Manifest = Get-Content (Join-Path $PSScriptRoot 'apps.json') -Raw | ConvertFrom-Json

# Stops unless the Azure CLI is signed in to the one tenant named in tenant.local.json, which git ignores.
function Assert-AllowedTenant {
    $file = Join-Path $script:Here 'tenant.local.json'
    if (-not (Test-Path $file)) {
        throw "Create infra/entra/tenant.local.json from tenant.local.json.example, with the id of the only tenant these scripts may change. Nothing was changed."
    }

    $allowed = (Get-Content $file -Raw | ConvertFrom-Json).tenantId
    $parsed = [guid]::Empty
    if (-not [guid]::TryParse($allowed, [ref]$parsed) -or $parsed -eq [guid]::Empty) {
        throw "tenant.local.json must hold a tenantId that is a GUID. Nothing was changed."
    }

    if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
        throw "The Azure CLI (az) is needed. Nothing was changed."
    }

    $signedIn = az account show --query tenantId --output tsv 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $signedIn) {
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
        [object] $Body
    )

    $request = @{
        Method         = $Method
        Uri            = "$script:Graph$Path"
        Authentication = 'Bearer'
        Token          = Get-GraphToken
        ContentType    = 'application/json; charset=utf-8'
    }
    if ($null -ne $Body) {
        $request.Body = $Body | ConvertTo-Json -Depth 10
    }

    try {
        return Invoke-RestMethod @request
    }
    catch {
        # Graph's own error code and message say what to fix, such as missing permissions. Ids are hidden.
        $detail = ''
        if ($_.ErrorDetails -and $_.ErrorDetails.Message) {
            # A body that isn't JSON, such as a proxy's error page, keeps the plain message.
            try {
                $reason = ($_.ErrorDetails.Message | ConvertFrom-Json).error
                if ($reason) { $detail = ": $($reason.code): $($reason.message)" }
            }
            catch {
                $detail = ''
            }
        }
        throw ("Microsoft Graph refused $Method $Path$detail" -replace '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}', '{id}')
    }
}

# The app registrations these scripts made: their names start with the prefix, and they carry the tag.
function Get-OurApps {
    $found = Invoke-Graph -Method GET -Path "/applications?`$filter=startswith(displayName,'$($script:Manifest.namePrefix)')"
    return @($found.value | Where-Object {
            $_.displayName.StartsWith($script:Manifest.namePrefix, [StringComparison]::Ordinal) -and $_.tags -contains $script:Manifest.tag
        })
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
