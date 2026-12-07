#Requires -Version 7.2
<#
.SYNOPSIS
Offline tests of setup.ps1, teardown.ps1 and Common.ps1. They change nothing in any tenant.

.DESCRIPTION
The scripts run as they are, from a copy in a temporary folder with a made-up tenant.local.json, so the real one is
never read. Stand-ins replace the Azure CLI, Microsoft Graph and dotnet user-secrets: Graph is a list in memory. Each
case starts with no, one or several app registrations already in that list. Exits with 1 if any check fails.

.EXAMPLE
pwsh infra/entra/tests/Test-EntraScripts.ps1
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidGlobalVars', '', Justification = 'The stand-ins are called from the scripts under test, in their scopes.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingWriteHost', '', Justification = 'A test report for a person.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '', Justification = 'They change only the stand-ins.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', '', Justification = 'The stand-in takes every parameter the scripts send.')]
param()

$ErrorActionPreference = 'Stop'
$source = Split-Path $PSScriptRoot -Parent
$work = Join-Path ([IO.Path]::GetTempPath()) "entra-tests-$([guid]::NewGuid().ToString('n'))"
$scripts = Join-Path $work 'infra/entra'
New-Item -ItemType Directory -Path $scripts | Out-Null
foreach ($file in 'Common.ps1', 'setup.ps1', 'teardown.ps1', 'apps.json') {
    Copy-Item (Join-Path $source $file) $scripts
}

# Made-up ids, so a check can show that none of them is printed.
$tenant = '11111111-1111-1111-1111-111111111111'
$otherTenant = '22222222-2222-2222-2222-222222222222'
@{ tenantId = $tenant } | ConvertTo-Json | Set-Content (Join-Path $scripts 'tenant.local.json')
$manifest = Get-Content (Join-Path $source 'apps.json') -Raw | ConvertFrom-Json

function Reset-Fake([object[]] $Apps = @(), [string] $SignedIn = $tenant, [int] $PageSize = 100, [string[]] $NotYetSeen = @()) {
    $global:EntraFake = @{
        Tenant      = $SignedIn
        Apps        = [Collections.Generic.List[object]]::new()
        Principals  = [Collections.Generic.List[object]]::new()
        Passwords   = [Collections.Generic.List[object]]::new()
        Assignments = [Collections.Generic.List[object]]::new()
        Requests    = [Collections.Generic.List[object]]::new()
        Secrets     = $null
        Removed     = [Collections.Generic.List[string]]::new()
        TokenCalls  = 0
        PageSize    = $PageSize
        # Requests, by method and path pattern, that fail once as if the object they name hasn't reached every replica.
        NotYetSeen  = [Collections.Generic.List[string]]::new([string[]]$NotYetSeen)
    }
    foreach ($app in $Apps) { $global:EntraFake.Apps.Add($app) }
}

function New-FakeApp([string] $Name, [string[]] $Tags = @($manifest.tag)) {
    [pscustomobject]@{ id = [guid]::NewGuid().ToString(); appId = [guid]::NewGuid().ToString(); displayName = $Name; tags = $Tags }
}

# The Azure CLI: the signed-in tenant, a Graph token and the signed-in user.
function global:az {
    $global:LASTEXITCODE = 0
    $line = $args -join ' '
    if ($line -like 'account show*') { return $global:EntraFake.Tenant }
    if ($line -like 'account get-access-token*') {
        $global:EntraFake.TokenCalls++
        $expires = [DateTimeOffset]::UtcNow.AddHours(1).ToUnixTimeSeconds()
        return "{`"accessToken`":`"made-up-token`",`"tenant`":`"$($global:EntraFake.Tenant)`",`"expires_on`":$expires}"
    }
    if ($line -like 'ad signed-in-user show*') { return '33333333-3333-3333-3333-333333333333' }
    throw "The az stand-in doesn't know: $line"
}

# dotnet user-secrets: records what would be set or removed.
function global:dotnet {
    $global:LASTEXITCODE = 0
    if ($args[0] -ne 'user-secrets') { throw "The dotnet stand-in doesn't know: $($args -join ' ')" }
    if ($args[1] -eq 'set') { $global:EntraFake.Secrets = ($input | Out-String | ConvertFrom-Json -AsHashtable) }
    if ($args[1] -eq 'remove') { $global:EntraFake.Removed.Add($args[2]) }
}

# Microsoft Graph, as a list in memory. Lists come back in pages, as Graph's do.
function global:Invoke-RestMethod {
    param($Method, $Uri, $Authentication, $Token, $ContentType, $Body)
    $fake = $global:EntraFake
    if ($Token -isnot [securestring]) { throw 'The token must be a SecureString.' }
    $path = $Uri -replace '^https://graph\.microsoft\.com/v1\.0', ''
    $fake.Requests.Add([pscustomobject]@{ Method = $Method; Path = $path })
    $sent = if ($Body) { $Body | ConvertFrom-Json } else { $null }
    $late = @($fake.NotYetSeen | Where-Object { "$Method $path" -match $_ }) | Select-Object -First 1
    if ($late) {
        $fake.NotYetSeen.Remove($late) | Out-Null
        $status = if ($late -like '*appRoleAssignedTo*') { 400 } else { 404 }
        throw [Microsoft.PowerShell.Commands.HttpResponseException]::new('Not found yet', [Net.Http.HttpResponseMessage]::new($status))
    }

    switch -Regex ("$Method $path") {
        '^GET /applications\?\$filter=startswith\(displayName,''([^'']+)''\)(&\$skip=(\d+))?$' {
            $prefix = $Matches[1]
            $skip = if ($Matches[3]) { [int]$Matches[3] } else { 0 }
            $all = @($fake.Apps | Where-Object { $_.displayName.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) })
            $page = @($all | Select-Object -Skip $skip -First $fake.PageSize)
            $result = [ordered]@{ value = $page }
            if ($skip + $fake.PageSize -lt $all.Count) {
                $result['@odata.nextLink'] = "https://graph.microsoft.com/v1.0/applications?`$filter=startswith(displayName,'$prefix')&`$skip=$($skip + $fake.PageSize)"
            }
            # As Invoke-RestMethod gives it: parsed from JSON, so an empty list is an empty array.
            return ($result | ConvertTo-Json -Depth 5 | ConvertFrom-Json)
        }
        '^POST /applications$' {
            $app = [pscustomobject]@{ id = [guid]::NewGuid().ToString(); appId = [guid]::NewGuid().ToString(); displayName = $sent.displayName; tags = @($sent.tags) }
            $fake.Apps.Add($app)
            return $app
        }
        '^PATCH /applications/([^/]+)$' { return $null }
        '^POST /servicePrincipals$' {
            $principal = [pscustomobject]@{ id = [guid]::NewGuid().ToString(); appId = $sent.appId }
            $fake.Principals.Add($principal)
            return $principal
        }
        '^POST /applications/([^/]+)/addPassword$' {
            $secret = "made-up-secret-$($fake.Passwords.Count)"
            $fake.Passwords.Add($secret)
            return [pscustomobject]@{ secretText = $secret }
        }
        '^POST /servicePrincipals/([^/]+)/appRoleAssignedTo$' {
            $fake.Assignments.Add($sent)
            return $sent
        }
        '^DELETE /applications/([^/]+)$' {
            $id = $Matches[1]
            $fake.Apps.RemoveAll({ param($a) $a.id -eq $id }) | Out-Null
            return $null
        }
        '^DELETE /directory/deletedItems/([^/]+)$' { return $null }
        default { throw "The Graph stand-in doesn't know: $Method $path" }
    }
}

$script:Failures = 0
function Test-Case([string] $Name, [scriptblock] $Check) {
    try {
        $outcome = & $Check
        if ($outcome -is [bool] -and $outcome) { Write-Host "ok    $Name" }
        else { Write-Host "FAIL  $Name"; $script:Failures++ }
    }
    catch {
        Write-Host "FAIL  $Name : $($_.Exception.Message)"
        $script:Failures++
    }
}

# Runs a script in a new PowerShell scope and returns everything it printed, and the error that stopped it, if any.
function Invoke-Script([string] $Name, [hashtable] $Arguments = @{}) {
    $path = Join-Path $scripts $Name
    $output = [Collections.Generic.List[string]]::new()
    $failure = $null
    try {
        & $path @Arguments *>&1 | ForEach-Object { $output.Add("$_") }
    }
    catch {
        $failure = $_.Exception.Message
    }
    [pscustomobject]@{ Output = $output -join "`n"; Error = $failure }
}

function Get-Changes { @($global:EntraFake.Requests | Where-Object Method -ne 'GET') }

# No id from the fake tenant, and no secret, may appear in what a script prints.
function Test-NothingPrinted([string] $Text) {
    $ids = @($tenant) + @($global:EntraFake.Apps | ForEach-Object { $_.appId; $_.id }) + @($global:EntraFake.Passwords)
    -not ($ids | Where-Object { $_ -and $Text.Contains($_) })
}

$several = @('api', 'mcp', 'web') | ForEach-Object { New-FakeApp "agenticai-$_" }

try {
    Write-Host 'setup.ps1'

    foreach ($case in @(
            @{ Name = 'no existing registrations'; Apps = @() },
            @{ Name = 'exactly one'; Apps = @(New-FakeApp 'agenticai-api') },
            @{ Name = 'several'; Apps = $several })) {
        Reset-Fake -Apps $case.Apps
        $run = Invoke-Script 'setup.ps1' @{ WhatIf = $true }
        if ($case.Apps.Count -eq 0) {
            Test-Case "a dry run with $($case.Name) changes nothing and stops for no error" {
                $null -eq $run.Error -and (Get-Changes).Count -eq 0 -and $null -eq $global:EntraFake.Secrets
            }
        }
        else {
            Test-Case "a dry run with $($case.Name) refuses and changes nothing" {
                $run.Error -like '*Run teardown.ps1 first. Nothing was changed.*' -and (Get-Changes).Count -eq 0
            }
        }

        Reset-Fake -Apps $case.Apps
        $run = Invoke-Script 'setup.ps1'
        if ($case.Apps.Count -eq 0) {
            $fake = $global:EntraFake
            $expectedSecrets = @($manifest.apps | Where-Object secret).Count
            Test-Case 'a run with no existing registrations finishes' { $null -eq $run.Error -and $run.Output -like '*Done.*' }
            Test-Case 'it creates the six app registrations, tagged' {
                $fake.Apps.Count -eq 6 -and @($fake.Apps | Where-Object { $_.tags -contains $manifest.tag }).Count -eq 6
            }
            Test-Case 'it creates a service principal for each' { $fake.Principals.Count -eq 6 }
            Test-Case 'it adds a secret to each app that needs one' { $fake.Passwords.Count -eq $expectedSecrets }
            Test-Case 'it makes every role assignment in apps.json' { $fake.Assignments.Count -eq @($manifest.assignments).Count }
            Test-Case 'it writes every user-secret that teardown.ps1 removes, and only those' {
                . (Join-Path $scripts 'Common.ps1')
                $keys = @(Get-SecretKeys)
                $null -ne $fake.Secrets -and $fake.Secrets.Count -eq $keys.Count -and
                -not ($keys | Where-Object { -not $fake.Secrets[$_] })
            }
            Test-Case 'it prints no tenant id, client id or secret' { Test-NothingPrinted $run.Output }
        }
        else {
            Test-Case "a run with $($case.Name) refuses and changes nothing" {
                $run.Error -like '*Run teardown.ps1 first. Nothing was changed.*' -and (Get-Changes).Count -eq 0 -and
                $global:EntraFake.Apps.Count -eq $case.Apps.Count
            }
        }
    }

    Reset-Fake -SignedIn $otherTenant
    $run = Invoke-Script 'setup.ps1'
    Test-Case 'it refuses another tenant before calling Graph' {
        $run.Error -like "*isn't the one in tenant.local.json*" -and $global:EntraFake.Requests.Count -eq 0 -and
        -not $run.Output.Contains($otherTenant) -and -not "$($run.Error)".Contains($otherTenant)
    }

    Reset-Fake -NotYetSeen @('^POST /servicePrincipals$', '^POST /servicePrincipals/[^/]+/appRoleAssignedTo$')
    $run = Invoke-Script 'setup.ps1'
    Test-Case 'it tries again when Graph doesn''t yet know an object it has just made' {
        $null -eq $run.Error -and $global:EntraFake.Principals.Count -eq 6 -and $global:EntraFake.Assignments.Count -eq @($manifest.assignments).Count -and
        @($global:EntraFake.Requests | Where-Object { $_.Method -eq 'POST' -and $_.Path -eq '/servicePrincipals' }).Count -eq 7
    }

    Reset-Fake -NotYetSeen @('^GET /applications')
    $run = Invoke-Script 'setup.ps1'
    Test-Case 'it doesn''t try other refusals again' {
        $run.Error -like 'Microsoft Graph refused GET /applications*' -and $global:EntraFake.Requests.Count -eq 1
    }

    Write-Host 'teardown.ps1'

    foreach ($case in @(
            @{ Name = 'no existing registrations'; Apps = @() },
            @{ Name = 'exactly one'; Apps = @(New-FakeApp 'agenticai-api') },
            @{ Name = 'several'; Apps = $several })) {
        Reset-Fake -Apps $case.Apps
        $run = Invoke-Script 'teardown.ps1' @{ WhatIf = $true }
        Test-Case "a dry run with $($case.Name) deletes nothing" {
            $null -eq $run.Error -and (Get-Changes).Count -eq 0 -and $global:EntraFake.Removed.Count -eq 0
        }

        Reset-Fake -Apps $case.Apps
        $run = Invoke-Script 'teardown.ps1'
        Test-Case "a run with $($case.Name) deletes each of them and clears the user-secrets" {
            $deletes = @(Get-Changes | Where-Object Method -eq 'DELETE')
            $null -eq $run.Error -and $deletes.Count -eq $case.Apps.Count -and $global:EntraFake.Apps.Count -eq 0 -and
            $global:EntraFake.Removed.Count -gt 0 -and (($case.Apps.Count -eq 0) -eq ($run.Output -like '*No app registrations from setup.ps1 were found.*'))
        }
    }

    $foreign = @((New-FakeApp 'agenticai-someone-elses' -Tags @('another-tag')), (New-FakeApp 'other-app'))
    Reset-Fake -Apps (@(New-FakeApp 'agenticai-api') + $foreign)
    $run = Invoke-Script 'teardown.ps1'
    Test-Case 'it deletes only registrations with both the prefix and the tag' {
        $null -eq $run.Error -and $global:EntraFake.Apps.Count -eq 2 -and
        -not ($foreign | Where-Object { $global:EntraFake.Apps.id -notcontains $_.id })
    }

    Reset-Fake -Apps $several -PageSize 2
    $run = Invoke-Script 'teardown.ps1'
    Test-Case 'it follows Graph''s pages, so none is missed' { $null -eq $run.Error -and $global:EntraFake.Apps.Count -eq 0 }

    Reset-Fake -Apps $several -SignedIn $otherTenant
    $run = Invoke-Script 'teardown.ps1'
    Test-Case 'it refuses another tenant before calling Graph' {
        $run.Error -like "*isn't the one in tenant.local.json*" -and $global:EntraFake.Requests.Count -eq 0 -and $global:EntraFake.Removed.Count -eq 0
    }

    Write-Host 'Common.ps1'

    Reset-Fake
    $run = Invoke-Script 'setup.ps1' @{ WhatIf = $true }
    Test-Case 'one Graph token is fetched and reused' { $global:EntraFake.TokenCalls -eq 1 }

    Test-Case 'a refusal names Graph''s reason and hides ids' {
        $global:EntraFake.Tenant = $tenant
        . (Join-Path $scripts 'Common.ps1')
        Assert-AllowedTenant | Out-Null
        try { Invoke-Graph -Method GET -Path "/unknown/$otherTenant" | Out-Null; $false }
        catch { $m = $_.Exception.Message; $m -like 'Microsoft Graph refused GET /unknown/{id}*' -and -not $m.Contains($otherTenant) }
    }
}
finally {
    Remove-Item -Recurse -Force $work
    Remove-Item function:global:az, function:global:dotnet, function:global:Invoke-RestMethod -ErrorAction SilentlyContinue
    Remove-Variable EntraFake -Scope Global -ErrorAction SilentlyContinue
}

Write-Host ''
if ($script:Failures -gt 0) {
    Write-Host "$script:Failures failed."
    exit 1
}
Write-Host 'All passed.'
