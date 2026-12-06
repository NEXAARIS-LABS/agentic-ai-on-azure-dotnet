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
    return $parsed.ToString()
}

# Calls Microsoft Graph through the Azure CLI, sending the body from a temporary file so that nothing is quoted wrongly.
function Invoke-Graph {
    param(
        [Parameter(Mandatory)] [ValidateSet('GET', 'POST', 'PATCH', 'DELETE')] [string] $Method,
        [Parameter(Mandatory)] [string] $Path,
        [object] $Body
    )

    $arguments = @('rest', '--method', $Method, '--uri', "$script:Graph$Path", '--only-show-errors')
    $arguments += @('--headers', 'Content-Type=application/json')
    $file = $null
    try {
        if ($null -ne $Body) {
            $file = New-TemporaryFile
            $Body | ConvertTo-Json -Depth 10 | Set-Content -Path $file -Encoding utf8NoBOM
            $arguments += @('--body', "@$file")
        }

        $output = az @arguments
        if ($LASTEXITCODE -ne 0) {
            throw "Microsoft Graph refused $Method $($Path -replace '[0-9a-fA-F-]{36}', '{id}')."
        }

        if ($output) { return ($output | Out-String | ConvertFrom-Json) }
    }
    finally {
        if ($file) { Remove-Item $file -Force }
    }
}

# The app registrations these scripts made: their names start with the prefix, and they carry the tag. One query
# parameter only, because az is a batch file on Windows and cmd.exe would split a URL at an ampersand.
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
