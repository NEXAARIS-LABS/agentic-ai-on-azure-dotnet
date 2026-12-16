#Requires -Version 7.2
<#
.SYNOPSIS
Offline tests of setup.ps1, teardown.ps1, Common.ps1 and Azure.ps1. They change nothing in any tenant.

.DESCRIPTION
The scripts run as they are, from a copy in a temporary folder with a made-up tenant.local.json, so the real one is
never read. Stand-ins replace the Azure CLI, Terraform, Microsoft Graph and dotnet user-secrets: Graph is a list in
memory, and Terraform's state holds made-up outputs. Each case starts with no, one or several app registrations already
in that list. Exits with 1 if any check fails.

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
$deploy = Join-Path $work 'infra/deploy'
$workload = Join-Path $work 'infra/terraform'
foreach ($folder in $scripts, $deploy, $workload) { New-Item -ItemType Directory -Path $folder | Out-Null }
foreach ($file in 'Common.ps1', 'Azure.ps1', 'setup.ps1', 'teardown.ps1', 'apps.json') {
    Copy-Item (Join-Path $source $file) $scripts
}
Copy-Item (Join-Path $source '../deploy/Guard.ps1') $deploy
Copy-Item (Join-Path $source '../TimeLimit.ps1') (Join-Path $work 'infra')
'resource_group_name = "made-up"' | Set-Content (Join-Path $workload 'backend.hcl')

# Made-up ids, so a check can show that none of them is printed.
$tenant = '11111111-1111-1111-1111-111111111111'
$otherTenant = '22222222-2222-2222-2222-222222222222'
$subscription = '44444444-4444-4444-4444-444444444444'
$otherSubscription = '55555555-5555-5555-5555-555555555555'
@{ tenantId = $tenant; subscriptionId = $subscription } | ConvertTo-Json | Set-Content (Join-Path $scripts 'tenant.local.json')
# The deployment, as Terraform's state gives it to setup.ps1 -Azure.
$webHost = 'ca-agenticai-demo-web.blue-sky-1a2b.uksouth.azurecontainerapps.io'
$identities = @{
    web = 'aaaaaaaa-0000-0000-0000-000000000001'; api = 'aaaaaaaa-0000-0000-0000-000000000002'
    mcp = 'aaaaaaaa-0000-0000-0000-000000000003'; dab = 'aaaaaaaa-0000-0000-0000-000000000004'
}
$manifest = Get-Content (Join-Path $source 'apps.json') -Raw | ConvertFrom-Json

function Reset-Fake([object[]] $Apps = @(), [string] $SignedIn = $tenant, [int] $PageSize = 100, [string[]] $NotYetSeen = @(), [string] $Default = $subscription) {
    $global:EntraFake = @{
        Tenant      = $SignedIn
        Default     = $Default
        Ids         = @{ Tenant = $tenant; Subscription = $subscription; OtherTenant = $otherTenant }
        # Terraform's outputs, or $null when nothing is deployed; managed identities' names, by object id.
        Outputs     = $null
        Identities  = @{}
        Credentials = [Collections.Generic.List[object]]::new()
        TfCalls     = [Collections.Generic.List[string]]::new()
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
    foreach ($name in 'ARM_SUBSCRIPTION_ID', 'ARM_TENANT_ID', 'TF_VAR_subscription_id', 'TF_VAR_location') {
        Remove-Item "env:$name" -ErrorAction SilentlyContinue
    }
}

function New-FakeApp([string] $Name, [string[]] $Tags = @($manifest.tag)) {
    [pscustomobject]@{ id = [guid]::NewGuid().ToString(); appId = [guid]::NewGuid().ToString(); displayName = $Name; tags = $Tags }
}

# The Azure CLI: the signed-in tenant, the default subscription, a Graph token and the signed-in user.
function global:az {
    $global:LASTEXITCODE = 0
    $fake = $global:EntraFake
    $line = $args -join ' '
    if ($line -like 'account show --query id*') { return $fake.Default }
    if ($line -like 'account show --subscription*') {
        $named = $args[[array]::IndexOf($args, '--subscription') + 1]
        $owner = if ($named -eq $fake.Ids.Subscription) { $fake.Ids.Tenant } else { $fake.Ids.OtherTenant }
        return (@{ id = $named; tenantId = $owner; name = 'Visual Studio Enterprise Subscription'; state = 'Enabled' } | ConvertTo-Json -Compress)
    }
    if ($line -like 'account show*') { return $fake.Tenant }
    if ($line -like 'account get-access-token*') {
        $global:EntraFake.TokenCalls++
        $expires = [DateTimeOffset]::UtcNow.AddHours(1).ToUnixTimeSeconds()
        return "{`"accessToken`":`"made-up-token`",`"tenant`":`"$($global:EntraFake.Tenant)`",`"expires_on`":$expires}"
    }
    if ($line -like 'ad signed-in-user show*') { return '33333333-3333-3333-3333-333333333333' }
    throw "The az stand-in doesn't know: $line"
}

# Terraform: init, and the workload's outputs from its state.
function global:terraform {
    $global:LASTEXITCODE = 0
    $fake = $global:EntraFake
    $call = @($args | ForEach-Object { "$_" })
    $fake.TfCalls.Add($call -join ' ')
    $command = @($call | Where-Object { $_ -notlike '-chdir=*' })[0]
    if ($command -eq 'init') { return 'Terraform has been successfully initialized!' }
    if ($command -eq 'output') {
        if ($null -eq $fake.Outputs) { return '{}' }
        return ($fake.Outputs | ConvertTo-Json -Depth 6)
    }
    throw "The terraform stand-in doesn't know: $($call -join ' ')"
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
        '^GET /applications/([^/?]+)\?\$select=web$' {
            $id = $Matches[1]
            return (@($fake.Apps | Where-Object id -eq $id)[0] | Select-Object web)
        }
        '^PATCH /applications/([^/]+)$' {
            $id = $Matches[1]
            $app = @($fake.Apps | Where-Object id -eq $id)[0]
            foreach ($name in 'appRoles', 'web') {
                if ($sent.PSObject.Properties[$name]) { $app | Add-Member -Force -NotePropertyName $name -NotePropertyValue $sent.$name }
            }
            return $null
        }
        '^GET /applications/([^/]+)/federatedIdentityCredentials$' {
            $id = $Matches[1]
            return [pscustomobject]@{ value = @($fake.Credentials | Where-Object application -eq $id) }
        }
        '^POST /applications/([^/]+)/federatedIdentityCredentials$' {
            $id = $Matches[1]
            if (@($fake.Credentials | Where-Object { $_.application -eq $id -and $_.name -eq $sent.name }).Count -gt 0) {
                throw [Microsoft.PowerShell.Commands.HttpResponseException]::new('Name taken', [Net.Http.HttpResponseMessage]::new(409))
            }
            $credential = [pscustomobject]@{
                id = [guid]::NewGuid().ToString(); application = $id; name = $sent.name; issuer = $sent.issuer
                subject = $sent.subject; audiences = @($sent.audiences)
            }
            $fake.Credentials.Add($credential)
            return $credential
        }
        '^DELETE /applications/([^/]+)/federatedIdentityCredentials/([^/]+)$' {
            $id = $Matches[1]
            $name = $Matches[2]
            $fake.Credentials.RemoveAll({ param($c) $c.application -eq $id -and $c.name -eq $name }) | Out-Null
            return $null
        }
        '^POST /servicePrincipals$' {
            $app = @($fake.Apps | Where-Object appId -eq $sent.appId)[0]
            $roles = if ($app -and $app.PSObject.Properties['appRoles']) { @($app.appRoles) } else { @() }
            $principal = [pscustomobject]@{ id = [guid]::NewGuid().ToString(); appId = $sent.appId; displayName = $app.displayName; appRoles = $roles }
            $fake.Principals.Add($principal)
            return $principal
        }
        '^GET /servicePrincipals\(appId=''([^'']+)''\)$' {
            $appId = $Matches[1]
            $principal = $fake.Principals | Where-Object appId -eq $appId | Select-Object -First 1
            if (-not $principal) { throw [Microsoft.PowerShell.Commands.HttpResponseException]::new('Not found', [Net.Http.HttpResponseMessage]::new(404)) }
            return $principal
        }
        '^GET /servicePrincipals/([^/]+)/appRoleAssignedTo$' {
            $id = $Matches[1]
            return [pscustomobject]@{ value = @($fake.Assignments | Where-Object resourceId -eq $id) }
        }
        '^DELETE /servicePrincipals/([^/]+)/appRoleAssignedTo/([^/]+)$' {
            $id = $Matches[2]
            $fake.Assignments.RemoveAll({ param($a) $a.id -eq $id }) | Out-Null
            return $null
        }
        '^POST /applications/([^/]+)/addPassword$' {
            $secret = "made-up-secret-$($fake.Passwords.Count)"
            $fake.Passwords.Add($secret)
            return [pscustomobject]@{ secretText = $secret }
        }
        '^POST /servicePrincipals/([^/]+)/appRoleAssignedTo$' {
            # Graph names the principal: an app's service principal, a managed identity or a user.
            $app = $fake.Principals | Where-Object id -eq $sent.principalId | Select-Object -First 1
            $type, $name = if ($app) { 'ServicePrincipal', $app.displayName }
            elseif ($fake.Identities.ContainsKey($sent.principalId)) { 'ServicePrincipal', $fake.Identities[$sent.principalId] }
            else { 'User', 'Someone' }
            $assignment = [pscustomobject]@{
                id = [guid]::NewGuid().ToString(); principalId = $sent.principalId; resourceId = $sent.resourceId
                appRoleId = $sent.appRoleId; principalType = $type; principalDisplayName = $name
            }
            $fake.Assignments.Add($assignment)
            return $assignment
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
    $ids = @($tenant, $subscription, $webHost) + @($identities.Values) + @($global:EntraFake.Apps | ForEach-Object { $_.appId; $_.id }) +
    @($global:EntraFake.Principals.id) + @($global:EntraFake.Passwords)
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

    $pinFile = Join-Path $scripts 'tenant.local.json'
    # A comma missing between the two fields.
    Set-Content $pinFile "{ `"tenantId`": `"$tenant`" `"subscriptionId`": `"$subscription`" }"
    Reset-Fake
    try { $run = Invoke-Script 'setup.ps1' }
    finally { @{ tenantId = $tenant; subscriptionId = $subscription } | ConvertTo-Json | Set-Content $pinFile }
    Test-Case 'it refuses a tenant.local.json that isn''t valid JSON before calling Graph, and says where the error is, not what is in the file' {
        $run.Error -like "*tenant.local.json isn't valid JSON (line 1, position *). Write it again as in 4.2 of docs/getting-started.md. Nothing was changed.*" -and
        $global:EntraFake.Requests.Count -eq 0 -and -not "$($run.Output)$($run.Error)".Contains($tenant)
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

    Write-Host 'setup.ps1 -Azure'

    # The app registrations from a local setup.ps1, and a deployment made with their client ids.
    function Initialize-Deployed([hashtable] $Principals = $identities, [switch] $OtherClientIds, [string] $Web = "https://$webHost") {
        Reset-Fake
        $local = Invoke-Script 'setup.ps1'
        if ($local.Error) { throw "The local setup failed: $($local.Error)" }
        $fake = $global:EntraFake
        $clientIds = @{}
        foreach ($key in 'web', 'api', 'mcp', 'dab') {
            $clientIds[$key] = if ($OtherClientIds) { [guid]::NewGuid().ToString() } else { @($fake.Apps | Where-Object displayName -eq "agenticai-$key")[0].appId }
        }
        Set-Deployment -Principals $Principals -ClientIds $clientIds -Web $Web
        $fake.Requests.Clear()
    }

    function Set-Deployment([hashtable] $Principals, [hashtable] $ClientIds, [string] $Web) {
        $fake = $global:EntraFake
        $fake.Outputs = @{
            addresses              = @{ value = @{ web = $Web; chat = 'https://apim.azure-api.net/agents' } }
            identity_principal_ids = @{ value = $Principals }
            entra_client_ids       = @{ value = $ClientIds }
        }
        foreach ($key in $Principals.Keys) { $fake.Identities[$Principals[$key]] = "id-agenticai-demo-uksouth-001-$key" }
    }

    function Get-App([string] $Key) { @($global:EntraFake.Apps | Where-Object displayName -eq "agenticai-$Key")[0] }
    function Get-Principal([string] $Key) { @($global:EntraFake.Principals | Where-Object appId -eq (Get-App $Key).appId)[0] }
    function Get-RoleId([string] $Key, [string] $Role) { "$(@((Get-Principal $Key).appRoles | Where-Object value -eq $Role)[0].id)" }
    function Test-Holds([string] $Identity, [string] $Resource, [string] $Role) {
        @($global:EntraFake.Assignments | Where-Object {
                $_.principalId -eq $identities[$Identity] -and $_.resourceId -eq (Get-Principal $Resource).id -and $_.appRoleId -eq (Get-RoleId $Resource $Role)
            }).Count -eq 1
    }
    $localUris = @($manifest.apps | Where-Object key -eq 'web')[0].redirectUris
    $azureUris = @($manifest.azure.signInPaths | ForEach-Object { "https://$webHost$_" })

    Initialize-Deployed
    $run = Invoke-Script 'setup.ps1' @{ Azure = $true; WhatIf = $true }
    Test-Case 'a dry run changes nothing' { $null -eq $run.Error -and (Get-Changes).Count -eq 0 }

    Initialize-Deployed
    $run = Invoke-Script 'setup.ps1' @{ Azure = $true }
    $fake = $global:EntraFake
    $web = Get-App 'web'
    Test-Case 'a run finishes and says how to undo it' { $null -eq $run.Error -and $run.Output -like '*teardown.ps1 -Azure*' }
    Test-Case 'it adds the deployed sign-in and sign-out addresses beside the local ones' {
        $uris = @($web.web.redirectUris)
        $uris.Count -eq ($localUris.Count + $azureUris.Count) -and -not (@($localUris) + $azureUris | Where-Object { $uris -notcontains $_ })
    }
    Test-Case 'it keeps the logout address' { $web.web.logoutUrl -eq @($manifest.apps | Where-Object key -eq 'web')[0].logoutUrl }
    Test-Case 'it adds one federated credential, trusting the web app''s managed identity' {
        $credentials = @($fake.Credentials)
        $credentials.Count -eq 1 -and $credentials[0].application -eq $web.id -and $credentials[0].subject -eq $identities.web -and
        $credentials[0].issuer -eq "https://login.microsoftonline.com/$tenant/v2.0" -and
        @($credentials[0].audiences).Count -eq 1 -and $credentials[0].audiences[0] -eq 'api://AzureADTokenExchange'
    }
    Test-Case 'it gives the API''s managed identity Tools.Call on the MCP server' { Test-Holds -Identity 'api' -Resource 'mcp' -Role 'Tools.Call' }
    Test-Case 'it gives the MCP server''s managed identity Data.Read on Data API builder' { Test-Holds -Identity 'mcp' -Resource 'dab' -Role 'Data.Read' }
    Test-Case 'it gives the managed identities nothing else' {
        @($fake.Assignments | Where-Object { $identities.Values -contains $_.principalId }).Count -eq 2
    }
    Test-Case 'it creates no app registration, secret or user-secret' {
        $fake.Apps.Count -eq 6 -and @(Get-Changes | Where-Object { $_.Path -eq '/applications' -or $_.Path -like '*addPassword' }).Count -eq 0
    }
    Test-Case 'it reads the state and changes nothing in Azure' {
        @($fake.TfCalls | Where-Object { $_ -match ' (plan|apply|destroy|import|state rm)\b' }).Count -eq 0 -and
        @($fake.TfCalls | Where-Object { $_ -match ' output -json' }).Count -eq 1
    }
    Test-Case 'it prints no tenant, subscription, client or object id, and no address' { Test-NothingPrinted $run.Output }

    $fake.Requests.Clear()
    $run = Invoke-Script 'setup.ps1' @{ Azure = $true }
    Test-Case 'a second run changes nothing' { $null -eq $run.Error -and (Get-Changes).Count -eq 0 }

    $redeployed = $identities.Clone()
    $redeployed.web = 'aaaaaaaa-0000-0000-0000-000000000009'
    $fake.Outputs.identity_principal_ids.value = $redeployed
    $fake.Requests.Clear()
    $run = Invoke-Script 'setup.ps1' @{ Azure = $true }
    Test-Case 'after a redeploy it replaces the federated credential with one for the new managed identity' {
        $null -eq $run.Error -and @($fake.Credentials).Count -eq 1 -and $fake.Credentials[0].subject -eq $redeployed.web -and
        @(Get-Changes | Where-Object { $_.Method -eq 'DELETE' -and $_.Path -like '*/federatedIdentityCredentials/azure-web-app' }).Count -eq 1
    }

    Initialize-Deployed -OtherClientIds
    $run = Invoke-Script 'setup.ps1' @{ Azure = $true }
    Test-Case 'it refuses a deployment made with other app registrations, and changes nothing' {
        $run.Error -like '*deploy again. Nothing was changed.*' -and (Get-Changes).Count -eq 0 -and (Test-NothingPrinted "$($run.Error)")
    }

    Initialize-Deployed -Web 'http://not-secure.example'
    $run = Invoke-Script 'setup.ps1' @{ Azure = $true }
    Test-Case 'it refuses a web address that isn''t https, and changes nothing' {
        $run.Error -like "*isn't an https address. Nothing was changed.*" -and (Get-Changes).Count -eq 0
    }

    Initialize-Deployed
    $global:EntraFake.Outputs = $null
    $run = Invoke-Script 'setup.ps1' @{ Azure = $true }
    Test-Case 'it refuses when nothing is deployed, before calling Graph' {
        $run.Error -like '*has not been deployed*Nothing was changed.*' -and $global:EntraFake.Requests.Count -eq 0
    }

    Reset-Fake
    Set-Deployment -Principals $identities -ClientIds @{ web = $tenant; api = $tenant; mcp = $tenant; dab = $tenant } -Web "https://$webHost"
    $run = Invoke-Script 'setup.ps1' @{ Azure = $true }
    Test-Case 'it refuses when setup.ps1 hasn''t made the app registrations, and changes nothing' {
        $run.Error -like "*wasn't found*Nothing was changed.*" -and (Get-Changes).Count -eq 0
    }

    Reset-Fake -SignedIn $otherTenant
    $global:EntraFake.Outputs = @{}
    $run = Invoke-Script 'setup.ps1' @{ Azure = $true }
    Test-Case 'it refuses another tenant before reading the state or calling Graph' {
        $run.Error -like "*isn't the one in tenant.local.json*" -and $global:EntraFake.Requests.Count -eq 0 -and $global:EntraFake.TfCalls.Count -eq 0
    }

    Reset-Fake -Default $otherSubscription
    $run = Invoke-Script 'setup.ps1' @{ Azure = $true }
    Test-Case 'it refuses another default subscription before reading the state' {
        $run.Error -like "*default subscription isn't the one in tenant.local.json*" -and $global:EntraFake.TfCalls.Count -eq 0 -and
        -not "$($run.Output)$($run.Error)".Contains($otherSubscription)
    }

    Write-Host 'teardown.ps1 -Azure'

    Initialize-Deployed
    Invoke-Script 'setup.ps1' @{ Azure = $true } | Out-Null
    $fake = $global:EntraFake
    $fake.Requests.Clear()
    $fake.TfCalls.Clear()
    $run = Invoke-Script 'teardown.ps1' @{ Azure = $true; WhatIf = $true }
    Test-Case 'a dry run removes nothing' { $null -eq $run.Error -and (Get-Changes).Count -eq 0 }

    $run = Invoke-Script 'teardown.ps1' @{ Azure = $true }
    $web = Get-App 'web'
    Test-Case 'a run removes the deployed addresses and keeps the local ones' {
        $null -eq $run.Error -and @($web.web.redirectUris).Count -eq $localUris.Count -and
        -not ($localUris | Where-Object { @($web.web.redirectUris) -notcontains $_ }) -and
        $web.web.logoutUrl -eq @($manifest.apps | Where-Object key -eq 'web')[0].logoutUrl
    }
    Test-Case 'it removes the federated credential' { $fake.Credentials.Count -eq 0 }
    Test-Case 'it removes the managed identities'' app roles and keeps every local one' {
        @($fake.Assignments | Where-Object { $identities.Values -contains $_.principalId }).Count -eq 0 -and
        $fake.Assignments.Count -eq @($manifest.assignments).Count
    }
    Test-Case 'it keeps the app registrations and the user-secrets, and needs no Terraform' {
        $fake.Apps.Count -eq 6 -and $fake.Removed.Count -eq 0 -and $fake.TfCalls.Count -eq 0
    }
    Test-Case 'it prints no id or address' { Test-NothingPrinted $run.Output }

    $fake.Requests.Clear()
    $run = Invoke-Script 'teardown.ps1' @{ Azure = $true }
    Test-Case 'with nothing left to remove it changes nothing' { $null -eq $run.Error -and (Get-Changes).Count -eq 0 }

    Reset-Fake
    $run = Invoke-Script 'teardown.ps1' @{ Azure = $true }
    Test-Case 'with no app registrations it changes nothing and says so' {
        $null -eq $run.Error -and (Get-Changes).Count -eq 0 -and $run.Output -like '*No app registrations from setup.ps1 were found.*'
    }

    Reset-Fake
    $run = Invoke-Script 'teardown.ps1' @{ Azure = $true; Purge = $true }
    Test-Case 'it refuses -Purge with -Azure before calling Graph' {
        $run.Error -like '*Use one or the other. Nothing was changed.*' -and $global:EntraFake.Requests.Count -eq 0
    }

    Reset-Fake -SignedIn $otherTenant
    $run = Invoke-Script 'teardown.ps1' @{ Azure = $true }
    Test-Case 'it refuses another tenant before calling Graph' {
        $run.Error -like "*isn't the one in tenant.local.json*" -and $global:EntraFake.Requests.Count -eq 0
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
    foreach ($name in 'az', 'terraform', 'dotnet', 'Invoke-RestMethod') { Remove-Item "Function:\$name" -ErrorAction SilentlyContinue }
    Remove-Variable EntraFake -Scope Global -ErrorAction SilentlyContinue
    foreach ($name in 'ARM_SUBSCRIPTION_ID', 'ARM_TENANT_ID', 'TF_VAR_subscription_id') { Remove-Item "env:$name" -ErrorAction SilentlyContinue }
}

Write-Host ''
if ($script:Failures -gt 0) {
    Write-Host "$script:Failures failed."
    exit 1
}
Write-Host 'All passed.'
