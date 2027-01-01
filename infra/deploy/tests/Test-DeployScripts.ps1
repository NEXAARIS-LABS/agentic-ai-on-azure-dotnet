#Requires -Version 7.2
<#
.SYNOPSIS
Offline tests of the deploy scripts in infra/deploy. They reach no tenant and no subscription.

.DESCRIPTION
The scripts run as they are, from a copy in a temporary folder with a made-up tenant.local.json, so the real one is
never read. Stand-ins replace the Azure CLI and Terraform: they record every call, answer from a list in memory, and
print made-up ids, host names, user names and resource names, so a check can show that none of them reaches the
screen. Exits with 1 if any check fails.

.EXAMPLE
pwsh infra/deploy/tests/Test-DeployScripts.ps1
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidGlobalVars', '', Justification = 'The stand-ins are called from the scripts under test, in their scopes.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingWriteHost', '', Justification = 'A test report for a person.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '', Justification = 'They change only the stand-ins.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseDeclaredVarsMoreThanAssignments', 'DeployFake', Justification = 'The stand-ins read it, from the global scope.')]
param()

$ErrorActionPreference = 'Stop'
$repo = Resolve-Path (Join-Path $PSScriptRoot '../../..')
$work = Join-Path ([IO.Path]::GetTempPath()) "deploy-tests-$([guid]::NewGuid().ToString('n'))"
$entra = Join-Path $work 'infra/entra'
$deploy = Join-Path $work 'infra/deploy'
$workload = Join-Path $work 'infra/terraform'
$policy = Join-Path $work 'infra/policy'
foreach ($folder in $entra, $deploy, $workload, $policy) { New-Item -ItemType Directory -Path $folder | Out-Null }
foreach ($file in 'Common.ps1', 'apps.json') { Copy-Item (Join-Path $repo "infra/entra/$file") $entra }
Copy-Item (Join-Path $repo 'infra/TimeLimit.ps1') (Join-Path $work 'infra')
foreach ($file in 'Guard.ps1', 'deploy.ps1', 'teardown.ps1', 'bootstrap-state.ps1', 'preflight.ps1', 'leftovers.ps1') {
    Copy-Item (Join-Path $repo "infra/deploy/$file") $deploy
}
# Programs that stand in for a tool that never returns, for the time-limit tests.
. (Join-Path $repo 'infra/tests/StandIns.ps1')
# Azure's public price list, and the SQL capabilities answers recorded from Azure.
. (Join-Path $PSScriptRoot 'RetailPrices.ps1')
$recordedSql = @{}
foreach ($answer in 'available', 'visible-subscriptions-restricted', 'visible-provisioning-restricted') {
    $recordedSql[$answer] = Get-Content (Join-Path $PSScriptRoot "recorded/sql-capabilities-$answer.json") -Raw
}
# The regions the subscription can use, by name and by the name the resource providers give them.
$regionNames = [ordered]@{
    uksouth = 'UK South'; ukwest = 'UK West'; northeurope = 'North Europe'; westeurope = 'West Europe'; swedencentral = 'Sweden Central'
    francecentral = 'France Central'; germanywestcentral = 'Germany West Central'; eastus2 = 'East US 2'
}
# A made-up global.json, so the .NET SDK checks don't depend on the repository's.
'{ "sdk": { "version": "10.0.404", "rollForward": "latestFeature" } }' | Set-Content (Join-Path $work 'global.json')

# Made-up ids, so a check can show that none of them is printed.
$tenant = '11111111-1111-1111-1111-111111111111'
$subscription = '44444444-4444-4444-4444-444444444444'
$otherTenant = '22222222-2222-2222-2222-222222222222'
$otherSubscription = '55555555-5555-5555-5555-555555555555'
$me = '33333333-3333-3333-3333-333333333333'
$pinFile = Join-Path $entra 'tenant.local.json'
$pound = [char]0xA3
$backend = Join-Path $workload 'backend.hcl'
# This deployment's names, from the same hash of the subscription id that Guard.ps1 and the naming module use.
$suffix = 'agenticai-demo-uksouth-001'
$unique = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("$subscription-$suffix"))).ToLowerInvariant().Substring(0, 4)
$ourNames = @{ ContentSafety = "cs-$suffix-$unique"; ApiManagement = "apim-$suffix-$unique"; KeyVault = "kvagenticaidemo$unique"; ResourceGroup = "rg-$suffix" }
# What the Terraform stand-in prints in a plan: an id, a host, a user and two resource names.
$secretsInOutput = @(
    '66666666-6666-6666-6666-666666666666', 'ca-agenticai-demo-uksouth-001.blue-sky-1a2b.uksouth.azurecontainerapps.io',
    'someone@example.org', 'rg-agenticai-demo-uksouth-001', 'stagenticaidemo9f3c', '20.108.1.2'
)

function Set-Pins([hashtable] $Pins) { $Pins | ConvertTo-Json | Set-Content $pinFile }
function Set-Region([string] $Location) { Set-Pins @{ tenantId = $tenant; subscriptionId = $subscription; location = $Location } }

function Reset-Fake {
    param(
        [string] $SignedIn = $tenant,
        [string] $Default = $subscription,
        [string] $Name = 'Visual Studio Enterprise Subscription',
        [string] $State = 'Enabled',
        [string] $Offer = 'MSDN_2014-09-01',
        [string] $Spending = 'On',
        [bool] $Deployed = $false,
        [object[]] $Groups = @(),
        [object[]] $Resources = @(),
        [object[]] $DeletedAccounts = @(),
        [object[]] $DeletedGateways = @(),
        [object[]] $DeletedVaults = @(),
        [object[]] $Cosmos = @(),
        [object[]] $SearchServices = @(),
        [object[]] $Accounts = @(),
        # The action groups in the workload's resource group.
        [object[]] $ActionGroups = @(),
        [bool] $StateExists = $false,
        # What the tools print for their versions. $null means the tool isn't installed.
        [object] $AzVersion = '2.85.0',
        [AllowNull()] [string[]] $Sdks = @('10.0.405 [/usr/share/dotnet/sdk]', '11.0.100 [/usr/share/dotnet/sdk]'),
        [object] $GitVersion = 'git version 2.56.0',
        # Calls that fail: Azure CLI calls matching these patterns, and Terraform commands with these names.
        [string[]] $AzFail = @(),
        [string[]] $TfFail = @(),
        # Azure CLI calls matching these patterns time out, as Invoke-AzCli reports a call that never returns.
        [string[]] $AzTimeout = @(),
        # The location in tenant.local.json. Empty leaves it out, so the scripts use their default.
        [string] $Location = '',
        # What Azure SQL's capabilities API answers for each region: available, visible-subscriptions-restricted,
        # visible-provisioning-restricted (as recorded), other (a status with no reason) or error (the call fails).
        # A region not named here answers visible-provisioning-restricted.
        [hashtable] $Sql = @{ uksouth = 'available' },
        # The regions the subscription can use, and the regions the resource providers offer their types in.
        [string[]] $Regions = @($regionNames.Keys),
        [string[]] $ProviderLocations = @('UK South', 'UK West', 'Sweden Central'),
        # Kinds of AI services account whose SKUs are restricted for the subscription, or not offered, in the region.
        [string[]] $SkuRestricted = @(),
        [string[]] $SkuMissing = @(),
        # Regions where the chat model isn't offered as Global Standard.
        [string[]] $NoChatModel = @()
    )
    $global:DeployFake = @{
        Tenant = $SignedIn; Default = $Default; Name = $Name; State = $State; Offer = $Offer; Spending = $Spending
        Deployed = $Deployed; Groups = $Groups; Resources = $Resources; DeletedAccounts = $DeletedAccounts
        DeletedGateways = $DeletedGateways; DeletedVaults = $DeletedVaults; Cosmos = $Cosmos; StateExists = $StateExists; SearchServices = $SearchServices; Accounts = $Accounts
        AzFail = $AzFail; TfFail = $TfFail; AzTimeout = $AzTimeout; AzVersion = $AzVersion; Sdks = $Sdks; GitVersion = $GitVersion
        # The stand-ins read the made-up ids from here: PowerShell looks a variable up through its callers' scopes,
        # so a name like $tenant would find the scripts' own variables and parameters first.
        Printed = $secretsInOutput
        Ids = @{ Tenant = $tenant; Subscription = $subscription; OtherTenant = $otherTenant; Me = $me }
        ActionGroups = $ActionGroups
        Sql = $Sql; Recorded = $recordedSql; ProviderLocations = $ProviderLocations; SkuRestricted = $SkuRestricted; SkuMissing = $SkuMissing
        NoChatModel = $NoChatModel; Regions = @($Regions | ForEach-Object { @{ name = $_; displayName = $regionNames[$_] } })
        AzCalls = [Collections.Generic.List[object]]::new()
        TfCalls = [Collections.Generic.List[object]]::new()
        # Every Azure CLI and Terraform call, in the order they were made.
        Order = [Collections.Generic.List[string]]::new()
        Plans = @{}
    }
    foreach ($name in 'ARM_SUBSCRIPTION_ID', 'ARM_TENANT_ID', 'TF_VAR_subscription_id', 'TF_VAR_location') {
        Remove-Item "env:$name" -ErrorAction SilentlyContinue
    }
    Get-ChildItem $workload, $policy -Filter '*.tfplan' | Remove-Item -Force
    if ($Location) { Set-Region $Location } else { Set-Pins @{ tenantId = $tenant; subscriptionId = $subscription } }
    $global:RetailPricesDown = $false
    $global:RetailPriceRequests.Clear()
    'resource_group_name = "made-up"' | Set-Content $backend
}

# Saved plans are known by their folder's name and their file name, however the path to them is spelled.
function global:Get-PlanKey([string] $Folder, [string] $File) { "$(Split-Path $Folder -Leaf)/$File" }

function ConvertTo-FakeJson($Value) { ConvertTo-Json -InputObject $Value -Depth 8 -Compress -AsArray:($Value -is [array]) }

# What PowerShell throws for a command that isn't installed.
function global:New-NotInstalled([string] $Tool) {
    [Management.Automation.CommandNotFoundException]::new("The term '$Tool' is not recognized as a name of a cmdlet, function, script file, or executable program.")
}

# The .NET SDK's list of SDKs.
function global:dotnet {
    $global:LASTEXITCODE = 0
    if ($null -eq $global:DeployFake.Sdks) { throw (New-NotInstalled 'dotnet') }
    if ("$args" -eq '--list-sdks') { return $global:DeployFake.Sdks }
    throw "The dotnet stand-in doesn't know: dotnet $args"
}

# Git's version. Anything else goes to the real Git, which the last check uses.
function global:git {
    $global:LASTEXITCODE = 0
    if ("$args" -eq '--version') {
        if ($null -eq $global:DeployFake.GitVersion) { throw (New-NotInstalled 'git') }
        return $global:DeployFake.GitVersion
    }
    $real = Get-Command git -CommandType Application -ErrorAction Stop | Select-Object -First 1
    & $real @args
}

# The Azure CLI.
function global:az {
    $global:LASTEXITCODE = 0
    $fake = $global:DeployFake
    $call = @($args | ForEach-Object { "$_" })
    $fake.AzCalls.Add($call)
    $line = $call -join ' '
    $fake.Order.Add("az $line")
    if ($null -eq $fake.AzVersion) { throw (New-NotInstalled 'az') }
    if ($line -eq 'version --output json') { return ConvertTo-FakeJson @{ 'azure-cli' = $fake.AzVersion; 'azure-cli-core' = $fake.AzVersion; extensions = @{} } }
    if (@($fake.AzFail | Where-Object { $line -like $_ }).Count -gt 0) { $global:LASTEXITCODE = 1; return }
    if (@($fake.AzTimeout | Where-Object { $line -like $_ }).Count -gt 0) {
        throw [TimeoutException]::new("The Azure CLI didn't answer within 2 seconds (az $(@($call | Select-Object -First 2) -join ' ')). A made-up timeout.")
    }
    $named = if ($call -contains '--subscription') { $call[[array]::IndexOf($call, '--subscription') + 1] } else { $null }

    if ($line -like 'account show --query tenantId*') { return $fake.Tenant }
    if ($line -like 'account show --query id*') { return $fake.Default }
    if ($line -like 'account show --subscription*') {
        $owner = if ($named -eq $fake.Ids.Subscription) { $fake.Ids.Tenant } else { $fake.Ids.OtherTenant }
        return ConvertTo-FakeJson @{ id = $named; tenantId = $owner; name = $fake.Name; state = $fake.State; user = @{ name = 'someone@example.org' } }
    }
    if ($line -like 'ad signed-in-user show*') { return ConvertTo-FakeJson @{ id = $fake.Ids.Me; userPrincipalName = 'someone@example.org' } }
    if ($line -like 'rest --method get --url *') {
        $url = $call[4]
        if ($url -match '/providers/Microsoft\.Sql/locations/([^/]+)/capabilities\?api-version=2023-08-01$') {
            $answer = if ($fake.Sql.ContainsKey($Matches[1])) { $fake.Sql[$Matches[1]] } else { 'visible-provisioning-restricted' }
            if ($answer -eq 'error') { $global:LASTEXITCODE = 1; return }
            if ($answer -eq 'other') { return '{"name":"made-up","status":"Default","reason":null}' }
            return $fake.Recorded[$answer]
        }
        if ($url -match '/subscriptions/[^/?]+/locations\?') { return ConvertTo-FakeJson @{ value = @($fake.Regions) } }
        if ($url -match '/subscriptions/[^/?]+\?') {
            return ConvertTo-FakeJson @{ subscriptionPolicies = @{ quotaId = $fake.Offer; spendingLimit = $fake.Spending } }
        }
        return ConvertTo-FakeJson @{ value = @() }
    }
    if ($line -like 'group list*') { return ConvertTo-FakeJson @($fake.Groups) }
    if ($line -like 'group exists*') { if ($fake.StateExists) { return 'true' } else { return 'false' } }
    if ($line -like 'group create*' -or $line -like 'group delete*') { return '{}' }
    if ($line -like 'resource list --tag*') { return ConvertTo-FakeJson @($fake.Resources) }
    if ($line -like 'resource list --resource-type Microsoft.Search/searchServices*') { return ConvertTo-FakeJson @($fake.SearchServices) }
    if ($line -like 'resource list --resource-type*') { return '[]' }
    if ($line -like 'storage account show*') {
        if ($fake.StateExists) { return ConvertTo-FakeJson @{ id = '/subscriptions/x/st'; allowSharedKeyAccess = $false; allowBlobPublicAccess = $false } }
        $global:LASTEXITCODE = 3
        return
    }
    if ($line -like 'storage account create*') { return ConvertTo-FakeJson @{ id = "/subscriptions/$($fake.Ids.Subscription)/resourceGroups/rg-agenticai-state-uksouth-001/providers/Microsoft.Storage/storageAccounts/stagenticaistate123456"; allowSharedKeyAccess = $false; allowBlobPublicAccess = $false } }
    if ($line -like 'storage account blob-service-properties update*') { return '{}' }
    if ($line -like 'storage container create*') { return '{"created":true}' }
    if ($line -like 'role assignment list*--role*') { return '[]' }
    if ($line -like 'role assignment list*') { return '[{"roleDefinitionName":"Owner"}]' }
    if ($line -like 'role assignment create*') { return '{}' }
    if ($line -like 'provider show*') {
        $types = @('managedEnvironments', 'containerApps', 'jobs', 'service', 'accounts', 'searchServices', 'databaseAccounts', 'servers', 'vaults', 'storageAccounts', 'workspaces', 'components', 'userAssignedIdentities') |
            ForEach-Object { @{ resourceType = $_; locations = @($fake.ProviderLocations) } }
        return ConvertTo-FakeJson @{ registrationState = 'Registered'; resourceTypes = @($types) }
    }
    if ($line -like 'cosmosdb list*') { return ConvertTo-FakeJson @($fake.Cosmos) }
    if ($line -like 'cognitiveservices account list-skus*') {
        $kind = $call[[array]::IndexOf($call, '--kind') + 1]
        if ($fake.SkuMissing -contains $kind) { return ConvertTo-FakeJson @(@{ kind = $kind; name = 'S1'; restrictions = @() }) }
        $restrictions = if ($fake.SkuRestricted -contains $kind) { @(@{ type = 'Location'; reasonCode = 'NotAvailableForSubscription' }) } else { @() }
        return ConvertTo-FakeJson @(@{ kind = $kind; name = 'F0'; restrictions = $restrictions }, @{ kind = $kind; name = 'S0'; restrictions = $restrictions })
    }
    if ($line -like 'cognitiveservices account list-deleted*') { return ConvertTo-FakeJson @($fake.DeletedAccounts) }
    if ($line -like 'cognitiveservices account list*') { return ConvertTo-FakeJson @($fake.Accounts) }
    if ($line -like 'cognitiveservices account purge*') { return '' }
    if ($line -like 'cognitiveservices model list*') {
        $region = $call[[array]::IndexOf($call, '--location') + 1]
        $names = if ($fake.NoChatModel -contains $region) { @('text-embedding-3-small') } else { @('gpt-5.4-nano', 'text-embedding-3-small') }
        $models = $names | ForEach-Object { @{ model = @{ name = $_; version = '1'; skus = @(@{ name = 'GlobalStandard' }) } } }
        return ConvertTo-FakeJson @($models)
    }
    if ($line -like 'cognitiveservices usage list*') {
        $usages = 'gpt-5.4-nano', 'text-embedding-3-small' | ForEach-Object { @{ name = @{ value = "OpenAI.GlobalStandard.$_" }; currentValue = 0; limit = 1000 } }
        return ConvertTo-FakeJson @($usages)
    }
    if ($line -like 'apim deletedservice list*') { return ConvertTo-FakeJson @($fake.DeletedGateways) }
    if ($line -like 'apim deletedservice purge*') { return '' }
    if ($line -like 'keyvault list-deleted*') { return ConvertTo-FakeJson @($fake.DeletedVaults) }
    if ($line -like 'monitor log-analytics workspace list-deleted-workspaces*') { return '[]' }
    if ($line -like 'policy set-definition list*' -or $line -like 'policy assignment list*') { return '[]' }
    if ($line -like 'monitor action-group list*') { return ConvertTo-FakeJson @($fake.ActionGroups) }
    if ($line -like 'monitor action-group delete*') { return '' }
    throw "The az stand-in doesn't know: $line"
}

# Azure's public price list. Nothing else is asked for over HTTP.
function global:Invoke-RestMethod {
    param($Method, $Uri, $TimeoutSec)
    if (Test-RetailPriceRequest "$Uri") { return Get-RetailPriceAnswer "$Uri" }
    throw "The Invoke-RestMethod stand-in doesn't know: $Uri"
}

# Terraform. A plan records the subscription Terraform was given; show -json gives it back.
function global:terraform {
    $global:LASTEXITCODE = 0
    $fake = $global:DeployFake
    $call = @($args | ForEach-Object { "$_" })
    $folder = if ($call[0] -like '-chdir=*') { $call[0].Substring(7) } else { $null }
    $rest = if ($folder) { @($call | Select-Object -Skip 1) } else { $call }
    $fake.TfCalls.Add([pscustomobject]@{ Folder = $folder; Args = $rest; Subscription = $env:ARM_SUBSCRIPTION_ID; Variable = $env:TF_VAR_subscription_id; Location = $env:TF_VAR_location; CodePage = [Console]::OutputEncoding.CodePage })
    $fake.Order.Add("terraform $($rest[0]) $(if ($folder) { Split-Path $folder -Leaf })")
    if ($fake.TfFail -contains $rest[0]) { $global:LASTEXITCODE = 1; return 'Error: a made-up failure' }

    switch ($rest[0]) {
        'version' { return '{"terraform_version":"1.17.3"}' }
        'init' { return 'Terraform has been successfully initialized!' }
        'plan' {
            $out = ($rest | Where-Object { $_ -like '-out=*' }) -replace '^-out=', ''
            'plan' | Set-Content (Join-Path $folder $out)
            $fake.Plans[(Get-PlanKey $folder $out)] = @{ Subscription = $env:TF_VAR_subscription_id; Destroy = $rest -contains '-destroy' }
            return @(
                "  # azurerm_resource_group.main will be created"
                "      + id = `"/subscriptions/$($fake.Ids.Subscription)/resourceGroups/$($fake.Printed[3])`""
                "      + principal_id = `"$($fake.Printed[0])`""
                "      + fqdn = `"$($fake.Printed[1])`""
                "      + administrator = `"$($fake.Printed[2])`""
                "      + storage = `"$($fake.Printed[4])`""
                "      + outbound_ip = `"$($fake.Printed[5])`""
                'Plan: 3 to add, 0 to change, 0 to destroy.'
            )
        }
        'show' {
            $recorded = $fake.Plans[(Get-PlanKey $folder $rest[2])]
            $action = if ($recorded.Destroy) { 'delete' } else { 'create' }
            return ConvertTo-FakeJson @{
                variables        = @{ subscription_id = @{ value = $recorded.Subscription } }
                resource_changes = @(1..3 | ForEach-Object { @{ change = @{ actions = @($action) } } })
                errored          = $false
            }
        }
        'apply' { return "Apply complete! $($fake.Printed[3])" }
        'output' {
            if ($fake.Deployed) { return '{"resource_group_name":{"value":"rg-agenticai-demo-uksouth-001"}}' }
            return '{}'
        }
        'state' {
            if ($fake.Deployed) { return @('azurerm_resource_group.main', "azurerm_resource_group_policy_assignment.baseline") }
            return @()
        }
        default { throw "The terraform stand-in doesn't know: $($call -join ' ')" }
    }
}

$script:Failures = 0
$script:LastRun = $null
function Test-Case([string] $Name, [scriptblock] $Check) {
    try {
        $outcome = & $Check
        if ($outcome -is [bool] -and $outcome) { Write-Host "ok    $Name" }
        else {
            # The error of the last script run, if any, says why.
            $why = if ($script:LastRun -and $script:LastRun.Error) { " : $($script:LastRun.Error)" } else { '' }
            Write-Host "FAIL  $Name$why"
            $script:Failures++
        }
    }
    catch {
        Write-Host "FAIL  $Name : $($_.Exception.Message)"
        $script:Failures++
    }
}

# Runs a script in a new scope and returns what it printed, the error that stopped it and its exit code.
function Invoke-Script([string] $Name, [hashtable] $Arguments = @{}) {
    $path = Join-Path $deploy $Name
    $output = [Collections.Generic.List[string]]::new()
    $failure = $null
    $global:LASTEXITCODE = 0
    try {
        & $path @Arguments *>&1 | ForEach-Object { $output.Add("$_") }
    }
    catch {
        $failure = $_.Exception.Message
    }
    $script:LastRun = [pscustomobject]@{ Output = $output -join "`n"; Error = $failure; Exit = $global:LASTEXITCODE; Text = ($output -join "`n") + "`n$failure" }
    return $script:LastRun
}

function Get-TfCommands { @($global:DeployFake.TfCalls | ForEach-Object { $_.Args[0] }) }
# Calls whose command, in its first four words, changes something.
function Get-AzChanges {
    $verbs = 'create', 'delete', 'update', 'purge', 'set', 'register', 'recover', 'remove'
    @($global:DeployFake.AzCalls | Where-Object { @($_ | Select-Object -First 4 | Where-Object { $_ -in $verbs }).Count -gt 0 })
}

# None of the made-up ids, host names, user names or resource names may be printed.
function Test-NothingPrinted([string] $Text) {
    $never = @($tenant, $subscription, $otherTenant, $otherSubscription, $me) + $secretsInOutput + @('stagenticaistate')
    -not ($never | Where-Object { $Text.Contains($_) })
}

# Every Azure CLI call names the pinned subscription, except the two that read the CLI's own defaults, the ones about
# the directory, and ARM calls, whose address names it instead.
function Test-SubscriptionNamed {
    $bad = @($global:DeployFake.AzCalls | Where-Object {
            $line = $_ -join ' '
            if ($line -like 'account show --query *') { return $false }
            if ($line -eq 'version --output json') { return $false }
            if ($line -like 'ad *') { return $false }
            if ($line -like 'rest *') { return -not $line.Contains("/subscriptions/$subscription") }
            $index = [array]::IndexOf($_, '--subscription')
            $index -lt 0 -or $_[$index + 1] -ne $subscription
        })
    $bad.Count -eq 0
}

$refusals = @(
    @{ Name = 'there is no tenant.local.json'; Setup = { Remove-Item $pinFile }; Message = '*Create infra/entra/tenant.local.json*' },
    @{ Name = 'tenant.local.json has no subscriptionId'; Setup = { Set-Pins @{ tenantId = $tenant } }; Message = '*must hold a subscriptionId*' },
    @{ Name = 'the subscriptionId is not a GUID'; Setup = { Set-Pins @{ tenantId = $tenant; subscriptionId = 'my-subscription' } }; Message = '*must hold a subscriptionId*' },
    @{ Name = 'tenant.local.json is not valid JSON'; Setup = { Set-Content $pinFile "{ `"tenantId`": `"$tenant`" `"subscriptionId`": `"$subscription`" }" }; Message = "*tenant.local.json isn't valid JSON (line 1, position *). Write it again as in 4.2 of docs/getting-started.md*" },
    @{ Name = 'tenant.local.json is empty'; Setup = { Set-Content $pinFile '' }; Message = "*tenant.local.json doesn't hold a JSON object*" },
    @{ Name = 'the CLI is signed in to another tenant'; Setup = { $global:DeployFake.Tenant = $otherTenant }; Message = "*isn't the one in tenant.local.json*" },
    @{ Name = 'the CLI''s default subscription is another one'; Setup = { $global:DeployFake.Default = $otherSubscription }; Message = "*default subscription isn't the one in tenant.local.json*" },
    @{ Name = 'TF_VAR_location names another region than tenant.local.json'; Setup = { $env:TF_VAR_location = 'ukwest' }; Message = '*TF_VAR_location names a region other than the one in tenant.local.json*' },
    @{ Name = 'the location in tenant.local.json isn''t a region''s name'; Setup = { Set-Region 'UK South' }; Message = "*location must be the name of an Azure region in lower case*" }
)
# Only the scripts that create things check these, so teardown and the leftovers check still work once the spending
# limit has been reached and the subscription is disabled.
$createRefusals = @(
    @{ Name = 'the subscription is not Visual Studio Enterprise'; Setup = { $global:DeployFake.Name = 'Pay-As-You-Go' }; Message = "*isn't a Visual Studio Enterprise subscription*" },
    @{ Name = 'the subscription is disabled'; Setup = { $global:DeployFake.State = 'Disabled' }; Message = "*isn't enabled*" },
    @{ Name = 'the subscription is not on a Visual Studio offer'; Setup = { $global:DeployFake.Offer = 'PayAsYouGo_2014-09-01' }; Message = "*isn't on a Visual Studio offer*" },
    @{ Name = 'the spending limit is off'; Setup = { $global:DeployFake.Spending = 'Off' }; Message = "*spending limit isn't on*" },
    @{ Name = 'the spending limit can''t be read'; Setup = { $global:DeployFake.AzFail = @('rest --method get --url *') }; Message = "*couldn't be read*" }
)

try {
    foreach ($target in @(
            @{ Name = 'deploy.ps1'; Arguments = @{}; Create = $true },
            @{ Name = 'deploy.ps1'; Arguments = @{ Apply = $true }; Label = 'deploy.ps1 -Apply'; Create = $true },
            @{ Name = 'teardown.ps1'; Arguments = @{}; Deployed = $true },
            @{ Name = 'teardown.ps1'; Arguments = @{ Apply = $true }; Deployed = $true; Label = 'teardown.ps1 -Apply' },
            @{ Name = 'bootstrap-state.ps1'; Arguments = @{ CostCenter = 'demo'; OpsTeam = 'demo' }; Create = $true },
            @{ Name = 'leftovers.ps1'; Arguments = @{ Purge = $true }; Label = 'leftovers.ps1 -Purge' })) {
        $label = if ($target.Label) { $target.Label } else { $target.Name }
        Write-Host "$label refuses before changing anything when"
        foreach ($refusal in $refusals + $(if ($target['Create']) { $createRefusals } else { @() })) {
            Reset-Fake -Deployed ([bool]$target['Deployed']) -DeletedAccounts @(@{ name = 'cs-agenticai-demo-uksouth-001-ab12'; id = '/subscriptions/x/providers/Microsoft.CognitiveServices/locations/uksouth/resourceGroups/rg-agenticai-demo-uksouth-001/deletedAccounts/cs-agenticai-demo-uksouth-001-ab12' })
            & $refusal.Setup
            $run = Invoke-Script $target.Name $target.Arguments
            Test-Case "  $($refusal.Name)" {
                $run.Error -like $refusal.Message -and $run.Error -like '*Nothing was changed*' -and
                $global:DeployFake.TfCalls.Count -eq 0 -and (Get-AzChanges).Count -eq 0 -and (Test-NothingPrinted $run.Text)
            }
        }
    }

    Write-Host 'deploy.ps1'

    Reset-Fake
    $run = Invoke-Script 'deploy.ps1'
    $calls = $global:DeployFake.TfCalls
    Test-Case 'without -Apply it plans, saves the plan and applies nothing' {
        $null -eq $run.Error -and (Get-TfCommands) -contains 'plan' -and (Get-TfCommands) -notcontains 'apply' -and
        (Test-Path (Join-Path $workload 'demo.tfplan')) -and $run.Output -like '*Saved the plan: 3 to create*'
    }
    Test-Case 'it gives Terraform the pinned subscription explicitly, in every call' {
        $calls.Count -gt 0 -and -not ($calls | Where-Object { $_.Subscription -ne $subscription -or $_.Variable -ne $subscription })
    }
    Test-Case 'it plans with the demo profile and saves the plan to a file' {
        $plan = $calls | Where-Object { $_.Args[0] -eq 'plan' }
        $plan.Args -contains '-out=demo.tfplan' -and $plan.Args -contains '-var-file=profiles/demo.tfvars' -and $plan.Args -contains '-input=false'
    }
    Test-Case 'a plan ends with "Plan finished" and the time, with no cost warning or teardown commands, as nothing was deployed' {
        $text = $run.Output
        $text -match 'Plan finished at \d{2}:\d{2} on \d{1,2} \w+ \d{4} \(UTC[+-]\d{2}:\d{2}\)\. Nothing was deployed\.' -and
        $text -notlike '*Deploy finished*' -and $text -notlike "*about $($pound)3.76 a day*" -and $text -notlike '*tear everything down*' -and
        $text -like "*Applying it creates API Management, which costs about $($pound)0.157 an hour in uksouth until the teardown.*"
    }
    Test-Case 'it hides every id, host name, user name, IP address and resource name that Terraform prints' {
        (Test-NothingPrinted $run.Text) -and $run.Output -like '*{id}*' -and $run.Output -like '*{host}.azurecontainerapps.io*' -and
        $run.Output -like '*rg-{name}*' -and $run.Output -like '*st{name}*' -and $run.Output -like '*{user}*' -and $run.Output -like '*{ip}*'
    }
    Test-Case 'every Azure CLI call names the pinned subscription' { Test-SubscriptionNamed }

    Test-Case 'Terraform''s output is read as UTF-8, and the console''s own encoding is put back afterwards' {
        $before = [Console]::OutputEncoding
        try {
            # An encoding other than UTF-8, as a Windows console often has, so the test means something on any system.
            [Console]::OutputEncoding = [Text.Encoding]::ASCII
            Reset-Fake
            Invoke-Script 'deploy.ps1' | Out-Null
            $codePages = @($global:DeployFake.TfCalls | Where-Object { $_.Args[0] -in 'plan', 'show' } | ForEach-Object CodePage | Sort-Object -Unique)
            $after = [Console]::OutputEncoding.CodePage
            $codePages.Count -eq 1 -and $codePages[0] -eq 65001 -and $after -eq [Text.Encoding]::ASCII.CodePage
        }
        finally { [Console]::OutputEncoding = $before }
    }

    $elsewhere = '/subscriptions/x/resourceGroups/rg-other/providers'
    foreach ($used in @(
            @{ Name = 'Cosmos DB free tier'; Setup = @{ Cosmos = @(@{ id = "$elsewhere/Microsoft.DocumentDB/databaseAccounts/other"; enableFreeTier = $true }) } },
            @{ Name = 'AI Search Free'; Setup = @{ SearchServices = @(@{ id = "$elsewhere/Microsoft.Search/searchServices/other"; sku = @{ name = 'free' } }) } },
            @{ Name = 'Document Intelligence F0'; Setup = @{ Accounts = @(@{ id = "$elsewhere/Microsoft.CognitiveServices/accounts/other"; kind = 'FormRecognizer'; sku = @{ name = 'F0' } }) } })) {
        $setup = $used.Setup
        Reset-Fake @setup
        $run = Invoke-Script 'deploy.ps1'
        Test-Case "it refuses before planning when another resource already has the $($used.Name), and says how to check" {
            $run.Error -like "*$($used.Name): another*Check: az *Nothing was changed*" -and (Get-TfCommands) -notcontains 'plan' -and
            (Get-TfCommands) -notcontains 'init' -and (Get-AzChanges).Count -eq 0 -and (Test-NothingPrinted $run.Text)
        }
    }

    Reset-Fake -Cosmos @(@{ id = "/subscriptions/x/resourceGroups/rg-$suffix/providers/Microsoft.DocumentDB/databaseAccounts/ours"; enableFreeTier = $true })
    $run = Invoke-Script 'deploy.ps1'
    Test-Case 'a free tier that this deployment already has, on a second deploy, does not stop it' { $null -eq $run.Error -and (Get-TfCommands) -contains 'plan' }

    Reset-Fake
    $run = Invoke-Script 'deploy.ps1' @{ Apply = $true }
    Test-Case '-Apply refuses when there is no saved plan' {
        $run.Error -like '*no saved plan*Nothing was changed*' -and (Get-TfCommands) -notcontains 'apply'
    }

    Reset-Fake
    Invoke-Script 'deploy.ps1' | Out-Null
    $global:DeployFake.TfCalls.Clear()
    $run = Invoke-Script 'deploy.ps1' @{ Apply = $true }
    Test-Case '-Apply applies exactly the saved plan, and nothing else' {
        $apply = @($global:DeployFake.TfCalls | Where-Object { $_.Args[0] -eq 'apply' })
        $null -eq $run.Error -and $apply.Count -eq 1 -and $apply[0].Args[-1] -eq 'demo.tfplan' -and
        $apply[0].Args -notcontains '-auto-approve' -and $apply[0].Subscription -eq $subscription -and
        @($global:DeployFake.TfCalls | Where-Object { $_.Args[0] -eq 'plan' }).Count -eq 0 -and
        -not (Test-Path (Join-Path $workload 'demo.tfplan'))
    }
    Test-Case '-Apply starts and ends with the cost warning, and ends with "Deploy finished", the time and the teardown commands' {
        $text = $run.Output
        ([regex]::Matches($text, "about $($pound)3\.76 a day")).Count -ge 2 -and $text.IndexOf("$($pound)3.76") -lt $text.IndexOf('Apply complete') -and
        $text -match 'Deploy finished at \d{2}:\d{2} on \d{1,2} \w+ \d{4} \(UTC[+-]\d{2}:\d{2}\)\.' -and
        $text.IndexOf('Deploy finished at') -lt $text.LastIndexOf("$($pound)3.76") -and $text -notlike '*Plan finished*' -and
        $text.TrimEnd().EndsWith('# checks by tag that nothing is left') -and $text -like '*pwsh infra/deploy/teardown.ps1 -Apply*' -and (Test-NothingPrinted $run.Text)
    }

    Reset-Fake
    Invoke-Script 'deploy.ps1' | Out-Null
    $global:DeployFake.TfFail = @('apply')
    $run = Invoke-Script 'deploy.ps1' @{ Apply = $true }
    Test-Case 'when the apply stops part-way it warns about the cost, prints the teardown commands and removes the used plan' {
        $text = $run.Output
        $null -ne $run.Error -and $text -like "*about $($pound)3.76 a day*" -and $text -like '*apply stopped part-way*' -and $text -match 'Deploy stopped at \d{2}:\d{2} on ' -and
        $text -like '*pwsh infra/deploy/teardown.ps1 -Apply*' -and -not (Test-Path (Join-Path $workload 'demo.tfplan')) -and (Test-NothingPrinted $run.Text)
    }

    Reset-Fake
    Invoke-Script 'deploy.ps1' | Out-Null
    $global:DeployFake.Plans[(Get-PlanKey $workload 'demo.tfplan')].Subscription = $otherSubscription
    $global:DeployFake.TfCalls.Clear()
    $run = Invoke-Script 'deploy.ps1' @{ Apply = $true }
    Test-Case '-Apply refuses a saved plan made for another subscription' {
        $run.Error -like '*made for another subscription*Nothing was changed*' -and (Get-TfCommands) -notcontains 'apply' -and (Test-NothingPrinted $run.Text)
    }

    Reset-Fake
    $run = Invoke-Script 'deploy.ps1' @{ DeployProfile = 'secure' }
    Test-Case 'it refuses the secure profile, which is validate-only' {
        $run.Error -like '*secure profile is validate-only*Nothing was changed*' -and $global:DeployFake.TfCalls.Count -eq 0 -and $global:DeployFake.AzCalls.Count -eq 0
    }

    Reset-Fake
    $run = Invoke-Script 'deploy.ps1' @{ Part = 'policy' }
    Test-Case 'the policy refuses until the workload is deployed' {
        $run.Error -like '*workload has not been deployed yet*' -and (Get-TfCommands) -notcontains 'plan'
    }

    Reset-Fake -Deployed $true
    $run = Invoke-Script 'deploy.ps1' @{ Part = 'policy' }
    Test-Case 'the policy plan is assigned to the workload''s resource group, in its own state' {
        $plan = $global:DeployFake.TfCalls | Where-Object { $_.Args[0] -eq 'plan' }
        $init = $global:DeployFake.TfCalls | Where-Object { $_.Args[0] -eq 'init' -and (Split-Path $_.Folder -Leaf) -eq 'policy' }
        $null -eq $run.Error -and (Split-Path $plan.Folder -Leaf) -eq 'policy' -and
        $plan.Args -contains 'resource_group_name=rg-agenticai-demo-uksouth-001' -and
        $init.Args -contains '-backend-config=key=agenticai-demo-policy.tfstate' -and (Test-NothingPrinted $run.Text)
    }

    Reset-Fake
    Remove-Item $backend
    $run = Invoke-Script 'deploy.ps1'
    Test-Case 'it refuses without backend.hcl, before Terraform runs' {
        $run.Error -like '*backend.hcl is missing*' -and $global:DeployFake.TfCalls.Count -eq 0
    }

    Write-Host 'teardown.ps1'

    Reset-Fake -Deployed $true
    $run = Invoke-Script 'teardown.ps1'
    Test-Case 'without -Apply it saves a destroy plan for the policy and the workload, and destroys nothing' {
        $plans = @($global:DeployFake.TfCalls | Where-Object { $_.Args[0] -eq 'plan' })
        $null -eq $run.Error -and $plans.Count -eq 2 -and -not ($plans | Where-Object { $_.Args -notcontains '-destroy' -or $_.Args -notcontains '-out=demo.destroy.tfplan' }) -and
        (Get-TfCommands) -notcontains 'apply' -and (Split-Path $plans[0].Folder -Leaf) -eq 'policy'
    }
    Test-Case 'it gives Terraform the pinned subscription explicitly, and prints no ids' {
        -not ($global:DeployFake.TfCalls | Where-Object { $_.Subscription -ne $subscription }) -and (Test-NothingPrinted $run.Text)
    }

    $global:DeployFake.TfCalls.Clear()
    $run = Invoke-Script 'teardown.ps1' @{ Apply = $true }
    Test-Case '-Apply applies exactly the two saved destroy plans, policy first' {
        $apply = @($global:DeployFake.TfCalls | Where-Object { $_.Args[0] -eq 'apply' })
        $null -eq $run.Error -and $apply.Count -eq 2 -and (Split-Path $apply[0].Folder -Leaf) -eq 'policy' -and
        -not ($apply | Where-Object { $_.Args[-1] -ne 'demo.destroy.tfplan' -or $_.Args -contains '-auto-approve' }) -and
        $run.Output -like '*leftovers.ps1*'
    }

    Reset-Fake -Deployed $true
    $run = Invoke-Script 'teardown.ps1' @{ Apply = $true }
    Test-Case '-Apply refuses when there is no saved destroy plan' {
        $run.Error -like '*no saved destroy plan*' -and (Get-TfCommands) -notcontains 'apply'
    }

    Reset-Fake -Deployed $true
    Invoke-Script 'teardown.ps1' | Out-Null
    $global:DeployFake.Plans[(Get-PlanKey $policy 'demo.destroy.tfplan')].Subscription = $otherSubscription
    $global:DeployFake.TfCalls.Clear()
    $run = Invoke-Script 'teardown.ps1' @{ Apply = $true }
    Test-Case '-Apply refuses a destroy plan made for another subscription' {
        $run.Error -like '*made for another subscription*' -and (Get-TfCommands) -notcontains 'apply'
    }

    Reset-Fake
    $run = Invoke-Script 'teardown.ps1'
    Test-Case 'with nothing deployed it plans nothing' {
        $null -eq $run.Error -and (Get-TfCommands) -notcontains 'plan' -and $run.Output -like '*Nothing is deployed.*'
    }

    Reset-Fake -Deployed $true -TfFail @('state')
    $run = Invoke-Script 'teardown.ps1'
    Test-Case 'when the state can''t be read it stops, and never says nothing is deployed' {
        $null -ne $run.Error -and (Get-TfCommands) -notcontains 'plan' -and $run.Output -notlike '*Nothing is deployed*' -and (Test-NothingPrinted $run.Text)
    }

    Reset-Fake -Deployed $true -Spending 'Off' -State 'Disabled'
    $run = Invoke-Script 'teardown.ps1'
    Test-Case 'it still plans the teardown once the spending limit is reached and the subscription is disabled' {
        $null -eq $run.Error -and @($global:DeployFake.TfCalls | Where-Object { $_.Args[0] -eq 'plan' }).Count -eq 2
    }

    Reset-Fake -Deployed $true
    Invoke-Script 'teardown.ps1' | Out-Null
    $global:DeployFake.TfFail = @('apply')
    $run = Invoke-Script 'teardown.ps1' @{ Apply = $true }
    Test-Case 'when a destroy stops part-way it warns about the cost and says how to finish, and removes the used plan' {
        $null -ne $run.Error -and $run.Output -like "*about $($pound)3.76 a day*" -and $run.Output -like '*stopped part-way*' -and
        $run.Output -like '*pwsh infra/deploy/teardown.ps1 -Apply*' -and -not (Test-Path (Join-Path $policy 'demo.destroy.tfplan')) -and (Test-NothingPrinted $run.Text)
    }
    Test-Case 'when a destroy stops part-way it says the saved plan has been deleted and a fresh teardown.ps1 is needed first' {
        $run.Output -like '*The saved plan has been deleted, so a fresh one is needed*pwsh infra/deploy/teardown.ps1*pwsh infra/deploy/teardown.ps1 -Apply*'
    }

    # The action group Azure adds with Application Insights, and others whose names are close to it. Their ids name the
    # subscription, so a check that nothing is printed also shows that no id is.
    $actionGroupIds = "/subscriptions/$subscription/resourceGroups/rg-$suffix/providers/microsoft.insights/actionGroups"
    $smartDetection = @{ name = 'Application Insights Smart Detection'; id = "$actionGroupIds/Application Insights Smart Detection" }
    $lookalikes = @(
        @{ name = 'Application Insights Smart Detection (copy)'; id = "$actionGroupIds/Application Insights Smart Detection (copy)" },
        @{ name = 'Application Insights Smart Detection 2'; id = "$actionGroupIds/Application Insights Smart Detection 2" },
        @{ name = 'ag-alerts'; id = "$actionGroupIds/ag-alerts" }
    )
    function Get-OrderIndex([string] $Pattern) {
        $order = @($global:DeployFake.Order)
        @(0..($order.Count - 1) | Where-Object { $order[$_] -like $Pattern }) | Select-Object -First 1
    }

    Reset-Fake -Deployed $true -ActionGroups (@($smartDetection) + $lookalikes)
    $run = Invoke-Script 'teardown.ps1'
    Test-Case 'without -Apply it says the action group Azure added is there, by name only, and deletes nothing' {
        $null -eq $run.Error -and (Get-AzChanges).Count -eq 0 -and
        $run.Output -like '*holds the action group "Application Insights Smart Detection"*-Apply deletes it*' -and
        $run.Output -notlike '*actionGroups*' -and (Test-NothingPrinted $run.Text)
    }

    $global:DeployFake.Order.Clear()
    $run = Invoke-Script 'teardown.ps1' @{ Apply = $true }
    $changes = @(Get-AzChanges | ForEach-Object { $_ -join ' ' })
    Test-Case '-Apply deletes only the action group named exactly "Application Insights Smart Detection", in the workload''s resource group' {
        $null -eq $run.Error -and $changes.Count -eq 1 -and
        $changes[0] -like "monitor action-group delete --resource-group rg-$suffix --name Application Insights Smart Detection --subscription $subscription *"
    }
    Test-Case '-Apply deletes it after the policy''s destroy and before the workload''s' {
        $delete = Get-OrderIndex 'az monitor action-group delete *'
        $null -ne $delete -and (Get-OrderIndex 'terraform apply policy') -lt $delete -and (Get-OrderIndex 'terraform apply terraform') -gt $delete
    }
    Test-Case '-Apply says it deleted the action group by name, and prints no id' {
        $run.Output -like '*Deleted the action group "Application Insights Smart Detection"*' -and
        $run.Output -notlike '*actionGroups*' -and (Test-NothingPrinted $run.Text)
    }

    Reset-Fake -Deployed $true -ActionGroups $lookalikes
    $plan = Invoke-Script 'teardown.ps1'
    $run = Invoke-Script 'teardown.ps1' @{ Apply = $true }
    Test-Case 'when that action group isn''t there, it deletes nothing, says nothing about it, and destroys as before' {
        $null -eq $plan.Error -and $null -eq $run.Error -and (Get-AzChanges).Count -eq 0 -and
        @($global:DeployFake.TfCalls | Where-Object { $_.Args[0] -eq 'apply' }).Count -eq 2 -and
        "$($plan.Output)$($run.Output)" -notlike '*Smart Detection*'
    }

    Reset-Fake -Deployed $true -ActionGroups @($smartDetection)
    Invoke-Script 'teardown.ps1' | Out-Null
    $global:DeployFake.AzFail = @('monitor action-group list*')
    $run = Invoke-Script 'teardown.ps1' @{ Apply = $true }
    Test-Case 'when the action groups can''t be listed, it deletes nothing, says the destroy may stop at the group, and still destroys' {
        $null -eq $run.Error -and (Get-AzChanges).Count -eq 0 -and
        @($global:DeployFake.TfCalls | Where-Object { $_.Args[0] -eq 'apply' }).Count -eq 2 -and
        $run.Output -like '*couldn''t be listed*may stop at the resource group*' -and (Test-NothingPrinted $run.Text)
    }

    Reset-Fake -Deployed $true -ActionGroups @($smartDetection)
    Invoke-Script 'teardown.ps1' | Out-Null
    $global:DeployFake.AzFail = @('monitor action-group delete*')
    $run = Invoke-Script 'teardown.ps1' @{ Apply = $true }
    Test-Case 'when the action group can''t be deleted, it says so without an id and still destroys' {
        $null -eq $run.Error -and @($global:DeployFake.TfCalls | Where-Object { $_.Args[0] -eq 'apply' }).Count -eq 2 -and
        $run.Output -like '*"Application Insights Smart Detection" couldn''t be deleted*may stop at the resource group*' -and (Test-NothingPrinted $run.Text)
    }

    Write-Host 'bootstrap-state.ps1'

    Reset-Fake
    Remove-Item $backend
    $run = Invoke-Script 'bootstrap-state.ps1' @{ CostCenter = 'demo'; OpsTeam = 'demo'; WhatIf = $true }
    Test-Case '-WhatIf changes nothing and writes no backend.hcl' {
        $null -eq $run.Error -and (Get-AzChanges).Count -eq 0 -and -not (Test-Path $backend)
    }

    Reset-Fake
    Remove-Item $backend
    $run = Invoke-Script 'bootstrap-state.ps1' @{ CostCenter = 'demo'; OpsTeam = 'demo' }
    $created = @(Get-AzChanges | ForEach-Object { $_ -join ' ' })
    Test-Case 'it creates a keyless, private, tagged storage account for the state' {
        $account = $created | Where-Object { $_ -like 'storage account create*' }
        $null -eq $run.Error -and $account -like '*--allow-shared-key-access false*' -and $account -like '*--allow-blob-public-access false*' -and
        $account -like '*--min-tls-version TLS1_2*' -and $account -like '*app=agenticai*' -and $account -like '*env=state*' -and
        ($created | Where-Object { $_ -like 'storage container create*--auth-mode login*' })
    }
    Test-Case 'it gives you the data role on it, and no keys are used' {
        ($created | Where-Object { $_ -like 'role assignment create*Storage Blob Data Contributor*' }) -and
        -not ($global:DeployFake.AzCalls | Where-Object { ($_ -join ' ') -like '*keys list*' })
    }
    Test-Case 'it writes backend.hcl with names but no ids, and prints neither' {
        $content = Get-Content $backend -Raw
        $content -like '*use_azuread_auth     = true*' -and -not $content.Contains($subscription) -and -not $content.Contains($tenant) -and (Test-NothingPrinted $run.Text)
    }
    Test-Case 'every Azure CLI call names the pinned subscription' { Test-SubscriptionNamed }

    Reset-Fake -StateExists $true
    $run = Invoke-Script 'bootstrap-state.ps1' @{ CostCenter = 'demo'; OpsTeam = 'demo' }
    Test-Case 'run again on an existing account, it creates no account and sets versioning and soft delete again' {
        $changes = @(Get-AzChanges | ForEach-Object { $_ -join ' ' })
        $null -eq $run.Error -and -not ($changes | Where-Object { $_ -like 'storage account create*' }) -and
        ($changes | Where-Object { $_ -like 'storage account blob-service-properties update*--enable-versioning true*--delete-retention-days 7*' })
    }

    Reset-Fake -StateExists $true -Spending 'Off' -Groups @(@{ name = 'rg-agenticai-state-uksouth-001'; tags = @{ app = 'agenticai'; env = 'state' } })
    $run = Invoke-Script 'bootstrap-state.ps1' @{ Remove = $true; WhatIf = $true }
    Test-Case '-Remove still works once the spending limit is reached' {
        $null -eq $run.Error -and (Get-AzChanges).Count -eq 0 -and @($global:DeployFake.AzCalls | Where-Object { ($_ -join ' ') -like 'group list*' }).Count -gt 0
    }

    Reset-Fake -StateExists $true -Groups @(@{ name = 'rg-agenticai-demo-uksouth-001'; tags = @{ app = 'agenticai'; env = 'demo' } })
    $run = Invoke-Script 'bootstrap-state.ps1' @{ Remove = $true }
    Test-Case '-Remove refuses while the workload is deployed' {
        $run.Error -like '*workload is still deployed*' -and (Get-AzChanges).Count -eq 0
    }

    Write-Host 'preflight.ps1'

    Reset-Fake
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'it passes a ready subscription, and changes nothing' {
        $run.Exit -eq 0 -and $run.Output -like '*Ready to deploy*' -and $run.Output -notlike '*FAIL*' -and (Get-AzChanges).Count -eq 0 -and $global:DeployFake.TfCalls.Where({ $_.Args[0] -ne 'version' }).Count -eq 0
    }
    Test-Case 'it prints no ids, and names the pinned subscription in every call' { (Test-NothingPrinted $run.Text) -and (Test-SubscriptionNamed) }

    Reset-Fake -Spending 'Off'
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'it fails when the spending limit is off' { $run.Exit -eq 1 -and $run.Output -like '*FAIL*spending limit isn''t on*' }

    Reset-Fake -Cosmos @(@{ id = '/subscriptions/x/resourceGroups/rg-other/providers/Microsoft.DocumentDB/databaseAccounts/other'; enableFreeTier = $true })
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'it fails when another Cosmos DB account has the free tier' { $run.Exit -eq 1 -and $run.Output -like '*FAIL*Cosmos DB free tier*' }

    Reset-Fake -DeletedGateways @(@{ name = $ourNames.ApiManagement; location = 'UK South' })
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'it fails when a soft-deleted gateway holds a name the deploy needs, and hides the name' {
        $run.Exit -eq 1 -and $run.Output -like '*FAIL*Soft-deleted API Management*' -and $run.Output -notlike '*apim-agenticai-demo*'
    }

    Reset-Fake -DeletedGateways @(@{ name = 'apim-agenticai-demo-uksouth-001-other'; location = 'UK South' }) -DeletedAccounts @(
        @{ name = "cs-$suffix-other"; id = "/subscriptions/x/providers/Microsoft.CognitiveServices/locations/uksouth/resourceGroups/rg-$suffix/deletedAccounts/cs-$suffix-other" },
        @{ name = $ourNames.ContentSafety; id = "/subscriptions/x/providers/Microsoft.CognitiveServices/locations/uksouth/resourceGroups/rg-elsewhere/deletedAccounts/$($ourNames.ContentSafety)" })
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'soft-deleted resources with similar names that aren''t this deployment''s don''t fail it' { $run.Exit -eq 0 -and $run.Output -notlike '*FAIL*' }

    Reset-Fake -AzFail @('apim deletedservice list*')
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'it fails when the soft-deleted gateways can''t be read, rather than passing' {
        $run.Exit -eq 1 -and $run.Output -like '*FAIL*Soft-deleted API Management*could not be read*' -and (Test-NothingPrinted $run.Text)
    }

    Test-Case 'it shows each tool''s version and the version needed, and says Docker isn''t checked' {
        Reset-Fake
        $run = Invoke-Script 'preflight.ps1'
        $run.Output -like '*PASS  Azure CLI : 2.85.0 (2.85.0 or later needed)*' -and
        $run.Output -like '*PASS  .NET SDK : 10.0.405 (10.0.404 or a later 10.0 SDK needed, as global.json asks)*' -and
        $run.Output -like '*PASS  Git : 2.56.0 (2.0 or later needed)*' -and
        $run.Output -like '*INFO  Docker : not checked: the session doesn''t need it*' -and (Test-NothingPrinted $run.Text)
    }

    $tools = @(
        @{ Name = 'Azure CLI'; Newer = @{ AzVersion = '2.94.1' }; Old = @{ AzVersion = '2.80.0' }; Missing = @{ AzVersion = $null }
            Passed = '*PASS  Azure CLI : 2.94.1 (2.85.0 or later needed)*'; TooOld = '*FAIL  Azure CLI : 2.80.0 found; 2.85.0 or later is needed. Update it*'; NotFound = '*FAIL  Azure CLI : not found; 2.85.0 or later is needed*' },
        @{ Name = '.NET SDK'; Newer = @{ Sdks = @('10.0.500 [/usr/share/dotnet/sdk]') }; Old = @{ Sdks = @('10.0.100 [/usr/share/dotnet/sdk]', '11.0.100 [/usr/share/dotnet/sdk]') }; Missing = @{ Sdks = $null }
            Passed = '*PASS  .NET SDK : 10.0.500 (10.0.404 or a later 10.0 SDK needed*'; TooOld = '*FAIL  .NET SDK : 11.0.100, 10.0.100 found; 10.0.404 or a later 10.0 SDK is needed*'; NotFound = '*FAIL  .NET SDK : not found; 10.0.404 or a later 10.0 SDK is needed*' },
        @{ Name = 'Git'; Newer = @{ GitVersion = 'git version 2.97.1.windows.1' }; Old = @{ GitVersion = 'git version 1.9.5' }; Missing = @{ GitVersion = $null }
            Passed = '*PASS  Git : 2.97.1 (2.0 or later needed)*'; TooOld = '*FAIL  Git : 1.9.5 found; 2.0 or later is needed*'; NotFound = '*FAIL  Git : not found; 2.0 or later is needed*' }
    )
    foreach ($tool in $tools) {
        $setup = $tool.Newer
        Reset-Fake @setup
        $run = Invoke-Script 'preflight.ps1'
        Test-Case "$($tool.Name): present and new enough passes, with both versions" { $run.Exit -eq 0 -and $run.Output -like $tool.Passed -and (Test-NothingPrinted $run.Text) }

        $setup = $tool.Old
        Reset-Fake @setup
        $run = Invoke-Script 'preflight.ps1'
        Test-Case "$($tool.Name): present but too old fails, with both versions" { $run.Exit -eq 1 -and $run.Output -like $tool.TooOld -and (Test-NothingPrinted $run.Text) }

        $setup = $tool.Missing
        Reset-Fake @setup
        $run = Invoke-Script 'preflight.ps1'
        Test-Case "$($tool.Name): missing fails, with the version needed" { $run.Exit -eq 1 -and $run.Output -like $tool.NotFound -and (Test-NothingPrinted $run.Text) }
    }

    # A tool that never returns is a program on PATH, in place of its function stand-in, because only a program can be
    # stopped. Each run gives every tool and Azure CLI call two seconds.
    function Invoke-PreflightWithStuckTool([string] $Tool, [hashtable] $Answers = @{}) {
        $bin = Join-Path $work "stuck-$Tool-$([guid]::NewGuid().ToString('n'))"
        New-Item -ItemType Directory -Path $bin | Out-Null
        New-StandInProgram $bin $Tool $Answers
        $saved = (Get-Item "Function:\$Tool").ScriptBlock
        $path = $env:PATH
        $watch = [Diagnostics.Stopwatch]::StartNew()
        try {
            # A scope in a function path, as in function:global:az, is ignored by Remove-Item without an error, so
            # the plain path removes the one visible here: the global stand-in.
            Remove-Item "Function:\$Tool"
            $env:PATH = "$bin$([IO.Path]::PathSeparator)$path"
            $run = Invoke-Script 'preflight.ps1' @{ TimeoutSeconds = 2; AzureTimeoutSeconds = 2 }
        }
        finally {
            Set-Item "function:global:$Tool" $saved
            $env:PATH = $path
        }
        $run | Add-Member -NotePropertyName Seconds -NotePropertyValue $watch.Elapsed.TotalSeconds -PassThru
    }

    $stuck = @(
        @{ Tool = 'terraform'; Expected = "*FAIL  Terraform : terraform version didn't answer within 2 seconds*CHECKPOINT_DISABLE=1*" },
        @{ Tool = 'dotnet'; Expected = "*FAIL  .NET SDK : dotnet --list-sdks didn't answer within 2 seconds*reinstall the .NET 10 SDK*" },
        @{ Tool = 'git'; Expected = "*FAIL  Git : git --version didn't answer within 2 seconds*reinstall Git*" }
    )
    foreach ($case in $stuck) {
        Reset-Fake
        $run = Invoke-PreflightWithStuckTool $case.Tool
        Test-Case "$($case.Tool) that never returns fails at the time limit with what to do, leaves nothing running, and the other checks go on" {
            $run.Exit -eq 1 -and $run.Seconds -lt 30 -and $run.Output -like $case.Expected -and
            $run.Output -like '*PASS  Nothing of the workload is deployed*' -and (Test-NoStandInLeft) -and (Test-NothingPrinted $run.Text)
        }
    }

    Reset-Fake
    $run = Invoke-PreflightWithStuckTool 'az'
    Test-Case 'an Azure CLI that never returns fails the tool check and the guard, and skips the Azure checks' {
        $run.Exit -eq 1 -and $run.Seconds -lt 30 -and
        $run.Output -like "*FAIL  Azure CLI : az version didn't answer within 2 seconds*" -and
        $run.Output -like "*FAIL  Tenant and subscription : The Azure CLI didn't answer within 2 seconds (az account show)*az login*" -and
        $run.Output -like '*other checks need the right subscription, so they were skipped*' -and
        $run.Output -notlike '*Resource providers*' -and (Test-NoStandInLeft) -and (Test-NothingPrinted $run.Text)
    }

    Reset-Fake
    $run = Invoke-PreflightWithStuckTool 'az' @{ version = '{"azure-cli": "2.85.0"}' }
    Test-Case 'an Azure CLI that answers its version but never signs in passes the tool check and fails the guard' {
        $run.Exit -eq 1 -and $run.Seconds -lt 30 -and
        $run.Output -like '*PASS  Azure CLI : 2.85.0*' -and
        $run.Output -like "*FAIL  Tenant and subscription : The Azure CLI didn't answer within 2 seconds (az account show)*" -and
        (Test-NoStandInLeft) -and (Test-NothingPrinted $run.Text)
    }

    Reset-Fake -AzTimeout @('provider show*')
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'an Azure CLI call that times out after the guard stops the checks left, and says why' {
        $run.Exit -eq 1 -and
        $run.Output -like "*FAIL  Azure CLI : The Azure CLI didn't answer within 2 seconds (az provider show)*" -and
        $run.Output -like '*other Azure checks were skipped*' -and
        @($global:DeployFake.AzCalls | Where-Object { $_[0] -eq 'provider' }).Count -eq 1 -and
        $run.Output -notlike '*Free tiers*' -and (Test-NothingPrinted $run.Text)
    }

    Reset-Fake -AzTimeout @('apim deletedservice list*')
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'a timeout inside a check that would otherwise report could not be read still stops the checks left' {
        $run.Exit -eq 1 -and
        $run.Output -like "*FAIL  Azure CLI : The Azure CLI didn't answer within 2 seconds (az apim deletedservice)*" -and
        $run.Output -notlike '*Soft-deleted API Management*could not be read*' -and
        $run.Output -notlike '*Soft-deleted Key Vault*' -and @($global:DeployFake.AzCalls | Where-Object { $_[0] -eq 'keyvault' }).Count -eq 0
    }

    Reset-Fake -Default $otherSubscription
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'it fails, and checks nothing more, when the default subscription is another one' {
        $run.Exit -eq 1 -and $run.Output -like '*skipped*' -and @($global:DeployFake.AzCalls | Where-Object { $_[0] -eq 'provider' }).Count -eq 0
    }

    Write-Host 'leftovers.ps1'

    Reset-Fake
    $run = Invoke-Script 'leftovers.ps1'
    Test-Case 'with nothing left it says so and exits with 0' { $run.Exit -eq 0 -and $run.Output -like '*Nothing of the workload is left*' }

    $state = @{ name = 'stagenticaistate123456'; type = 'Microsoft.Storage/storageAccounts'; tags = @{ app = 'agenticai'; env = 'state' } }
    $left = @{ name = 'kvagenticaidemoab12'; type = 'Microsoft.KeyVault/vaults'; tags = @{ app = 'agenticai'; env = 'demo' } }
    Reset-Fake -Resources @($state)
    $run = Invoke-Script 'leftovers.ps1'
    Test-Case 'the state storage is listed as kept and does not fail the check' { $run.Exit -eq 0 -and $run.Output -like '*KEPT*Terraform state*' -and (Test-NothingPrinted $run.Text) }

    Reset-Fake -Resources @($state, $left)
    $run = Invoke-Script 'leftovers.ps1'
    Test-Case 'a workload resource left behind fails the check, with its name hidden' {
        $run.Exit -eq 1 -and $run.Output -like '*LEFT*Microsoft.KeyVault/vaults kv{name}*' -and $run.Output -notlike '*kvagenticaidemoab12*'
    }

    $deleted = @{ name = $ourNames.ContentSafety; id = "/subscriptions/$subscription/providers/Microsoft.CognitiveServices/locations/uksouth/resourceGroups/rg-$suffix/deletedAccounts/$($ourNames.ContentSafety)" }
    $gateway = @{ name = $ourNames.ApiManagement; location = 'UK South' }
    $vault = @{ name = $ourNames.KeyVault; properties = @{ scheduledPurgeDate = '2027-03-08T10:00:00Z' } }
    $otherAccount = @{ name = "cs-$suffix-other"; id = "/subscriptions/$subscription/providers/Microsoft.CognitiveServices/locations/uksouth/resourceGroups/rg-$suffix/deletedAccounts/cs-$suffix-other" }
    $otherGateway = @{ name = 'apim-agenticai-demo-uksouth-001-other'; location = 'UK South' }
    Reset-Fake -DeletedAccounts @($deleted) -DeletedGateways @($gateway) -DeletedVaults @($vault)
    $run = Invoke-Script 'leftovers.ps1'
    Test-Case 'soft-deleted resources that can be purged fail the check; a protected vault does not' {
        $run.Exit -eq 1 -and $run.Output -like '*LEFT*AI services account*' -and $run.Output -like '*LEFT*API Management*' -and
        $run.Output -like '*KEPT*Key Vault*can''t be purged*' -and (Get-AzChanges).Count -eq 0 -and (Test-NothingPrinted $run.Text) -and
        $run.Output -like '*LEFT*AI services account*Cost: nothing for this workload*' -and $run.Output -like '*LEFT*API Management*Cost: not stated*' -and
        $run.Output -like '*KEPT*Key Vault*Cost: nothing*' -and $run.Output -like '*Purged by this run: nothing.*'
    }

    Reset-Fake -DeletedAccounts @($deleted) -DeletedGateways @($gateway) -DeletedVaults @($vault)
    $run = Invoke-Script 'leftovers.ps1' @{ Purge = $true }
    Test-Case '-Purge purges the AI services account and the gateway, and not the vault' {
        $purges = @(Get-AzChanges | ForEach-Object { $_ -join ' ' })
        $run.Exit -eq 0 -and $purges.Count -eq 2 -and
        ($purges | Where-Object { $_ -like "cognitiveservices account purge --location uksouth --resource-group rg-$suffix --name $($ourNames.ContentSafety) *" }) -and
        ($purges | Where-Object { $_ -like "apim deletedservice purge --service-name $($ourNames.ApiManagement) --location UK South *" }) -and
        $run.Output -like '*Purged by this run: AI services account cs-{name}; API Management service apim-{name}.*' -and
        (Test-SubscriptionNamed) -and (Test-NothingPrinted $run.Text)
    }

    Reset-Fake -DeletedAccounts @($deleted)
    $run = Invoke-Script 'leftovers.ps1' @{ Purge = $true; WhatIf = $true }
    Test-Case '-Purge -WhatIf purges nothing' { (Get-AzChanges).Count -eq 0 }

    Reset-Fake -DeletedAccounts @($otherAccount) -DeletedGateways @($otherGateway)
    $run = Invoke-Script 'leftovers.ps1' @{ Purge = $true }
    Test-Case '-Purge leaves alone soft-deleted resources with similar names that aren''t this deployment''s' {
        $run.Exit -eq 0 -and (Get-AzChanges).Count -eq 0 -and $run.Output -like '*NOTE*1 other soft-deleted AI services accounts*left alone*' -and
        $run.Output -like '*NOTE*1 other soft-deleted API Management services*left alone*' -and (Test-NothingPrinted $run.Text)
    }

    foreach ($unread in 'policy assignment list*', 'apim deletedservice list*', 'keyvault list-deleted*', 'rest --method get --url *Microsoft.Sql/deletedServers*') {
        Reset-Fake -AzFail @($unread)
        $run = Invoke-Script 'leftovers.ps1'
        Test-Case "a list that can't be read makes the check incomplete and exits with 1: $($unread.TrimEnd('*'))" {
            $run.Exit -eq 1 -and $run.Output -like '*FAIL*couldn''t check*' -and $run.Output -like '*check is incomplete*' -and
            $run.Output -notlike '*Nothing of the workload is left*' -and (Test-NothingPrinted $run.Text)
        }
    }

    Reset-Fake -Spending 'Off' -State 'Disabled' -DeletedAccounts @($deleted)
    $run = Invoke-Script 'leftovers.ps1' @{ Purge = $true }
    Test-Case 'it still checks and purges once the spending limit is reached and the subscription is disabled' {
        $null -eq $run.Error -and $run.Exit -eq 0 -and @(Get-AzChanges).Count -eq 1
    }

    Write-Host 'The region, from location in tenant.local.json'

    function Get-PlanCall { @($global:DeployFake.TfCalls | Where-Object { $_.Args[0] -eq 'plan' }) | Select-Object -First 1 }
    # No price request may name the subscription or the tenant: the price list needs neither.
    function Test-PriceRequestsClean {
        $requests = @($global:RetailPriceRequests)
        $requests.Count -gt 0 -and -not ($requests | Where-Object { $_.Contains($subscription) -or $_.Contains($tenant) })
    }

    Reset-Fake
    $run = Invoke-Script 'deploy.ps1'
    Test-Case 'without a location it deploys to uksouth, and hands Terraform that region' {
        $null -eq $run.Error -and (Get-PlanCall).Location -eq 'uksouth' -and -not ($global:DeployFake.TfCalls | Where-Object { $_.Location -ne 'uksouth' })
    }

    Reset-Fake -Location 'swedencentral'
    $run = Invoke-Script 'deploy.ps1'
    Test-Case 'with location swedencentral it hands Terraform swedencentral in every call' {
        $null -eq $run.Error -and $global:DeployFake.TfCalls.Count -gt 0 -and -not ($global:DeployFake.TfCalls | Where-Object { $_.Location -ne 'swedencentral' })
    }
    Test-Case 'the plan gives API Management''s price in swedencentral, read from the price list without any id' {
        $run.Output -like "*Applying it creates API Management, which costs about $($pound)0.206 an hour in swedencentral until the teardown.*" -and
        (Test-PriceRequestsClean) -and @($global:RetailPriceRequests | Where-Object { [uri]::UnescapeDataString($_) -like "*armRegionName eq 'swedencentral'*" }).Count -gt 0
    }

    Reset-Fake -Location 'swedencentral'
    $env:TF_VAR_location = 'swedencentral'
    $run = Invoke-Script 'deploy.ps1'
    Test-Case 'a TF_VAR_location that names the same region is accepted' { $null -eq $run.Error -and (Get-TfCommands) -contains 'plan' }

    Reset-Fake -Location 'swedencentral'
    Invoke-Script 'deploy.ps1' | Out-Null
    $run = Invoke-Script 'deploy.ps1' @{ Apply = $true }
    Test-Case 'the cost warning gives the day''s and the hour''s price in swedencentral' {
        $null -eq $run.Error -and ([regex]::Matches($run.Output, "about $($pound)4\.94 a day \($($pound)0\.206 an hour\) in swedencentral")).Count -ge 2 -and (Test-PriceRequestsClean)
    }

    Reset-Fake
    $global:RetailPricesDown = $true
    Invoke-Script 'deploy.ps1' | Out-Null
    $plan = $script:LastRun
    $run = Invoke-Script 'deploy.ps1' @{ Apply = $true }
    Test-Case 'when the price list can''t be reached, the warning still says it is billed by the hour, and that the price couldn''t be read' {
        $null -eq $plan.Error -and $plan.Output -like '*billed by the hour until the teardown. Its price could not be read*' -and
        $null -eq $run.Error -and $run.Output -like '*COST: API Management Basic v2 is billed by the hour*couldn''t be read from Azure''s price list just now*' -and
        $run.Output -like '*Deploy finished*'
    }

    $ukGroup = @{ name = 'rg-agenticai-demo-uksouth-001'; location = 'uksouth'; tags = @{ app = 'agenticai'; env = 'demo' } }
    $ukState = @{ name = 'rg-agenticai-state-uksouth-001'; location = 'uksouth'; tags = @{ app = 'agenticai'; env = 'state' } }
    foreach ($target in @(
            @{ Name = 'deploy.ps1'; Arguments = @{} },
            @{ Name = 'deploy.ps1'; Arguments = @{ Part = 'policy' }; Label = 'deploy.ps1 -Part policy' },
            @{ Name = 'teardown.ps1'; Arguments = @{} },
            @{ Name = 'teardown.ps1'; Arguments = @{ Apply = $true }; Label = 'teardown.ps1 -Apply' },
            @{ Name = 'leftovers.ps1'; Arguments = @{ Purge = $true }; Label = 'leftovers.ps1 -Purge' })) {
        $label = if ($target.Label) { $target.Label } else { $target.Name }
        Reset-Fake -Location 'swedencentral' -Deployed $true -Groups @($ukGroup, $ukState)
        $run = Invoke-Script $target.Name $target.Arguments
        Test-Case "$label stops when the workload is deployed in another region, and says which, before Terraform runs" {
            $run.Error -like '*The workload is deployed in uksouth, but tenant.local.json names swedencentral. Set location in tenant.local.json back to uksouth*Nothing was changed*' -and
            $global:DeployFake.TfCalls.Where({ $_.Args[0] -ne 'version' }).Count -eq 0 -and (Get-AzChanges).Count -eq 0 -and (Test-NothingPrinted $run.Text)
        }
    }

    Reset-Fake -Location 'swedencentral' -Groups @($ukState)
    $run = Invoke-Script 'deploy.ps1'
    Test-Case 'the state storage in another region doesn''t stop a deploy' { $null -eq $run.Error -and (Get-TfCommands) -contains 'plan' }

    Reset-Fake -Location 'swedencentral' -Groups @(@{ name = 'rg-agenticai-demo-uksouth-001'; tags = @{ app = 'agenticai'; env = 'demo' } })
    $run = Invoke-Script 'deploy.ps1'
    Test-Case 'a resource group whose location isn''t given is left out of the region check' { $null -eq $run.Error }

    Reset-Fake -Location 'swedencentral' -Groups @($ukState) -StateExists $true
    Remove-Item $backend
    $run = Invoke-Script 'bootstrap-state.ps1' @{ CostCenter = 'demo'; OpsTeam = 'demo' }
    $created = @(Get-AzChanges | ForEach-Object { $_ -join ' ' })
    Test-Case 'bootstrap-state keeps the state storage it finds by its tags in another region, and says so' {
        $null -eq $run.Error -and -not ($created | Where-Object { $_ -like 'group create*' -or $_ -like 'storage account create*' }) -and
        (Get-Content $backend -Raw) -like '*resource_group_name  = "rg-agenticai-state-uksouth-001"*' -and
        $run.Output -like '*The Terraform state stays where it was made, in uksouth. The workload goes to swedencentral.*' -and (Test-NothingPrinted $run.Text)
    }

    Reset-Fake -Location 'swedencentral'
    Remove-Item $backend
    $run = Invoke-Script 'bootstrap-state.ps1' @{ CostCenter = 'demo'; OpsTeam = 'demo' }
    $created = @(Get-AzChanges | ForEach-Object { $_ -join ' ' })
    Test-Case 'with no state storage yet, bootstrap-state makes it in the chosen region' {
        $null -eq $run.Error -and
        ($created | Where-Object { $_ -like 'group create --name rg-agenticai-state-swedencentral-001 --location swedencentral *' }) -and
        ($created | Where-Object { $_ -like 'storage account create*--location swedencentral *' })
    }

    Reset-Fake -Location 'swedencentral' -Groups @($ukState, @{ name = 'rg-agenticai-state-swedencentral-001'; location = 'swedencentral'; tags = @{ app = 'agenticai'; env = 'state' } })
    $run = Invoke-Script 'bootstrap-state.ps1' @{ CostCenter = 'demo'; OpsTeam = 'demo' }
    Test-Case 'bootstrap-state refuses when two resource groups are tagged as the state' {
        $run.Error -like '*More than one resource group is tagged as the Terraform state*Nothing was changed*' -and (Get-AzChanges).Count -eq 0
    }

    Write-Host 'preflight.ps1: the region and Azure SQL'

    Reset-Fake
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'by default it checks uksouth, where the recorded answer says Available, and passes' {
        $run.Exit -eq 0 -and $run.Output -like '*Region: uksouth*' -and $run.Output -like '*PASS  Region : uksouth (UK South), from location in tenant.local.json*' -and
        $run.Output -like '*PASS  Azure SQL : this subscription may create a server in uksouth (Available)*' -and
        @($global:DeployFake.AzCalls | Where-Object { ($_ -join ' ') -like '*Microsoft.Sql/locations/*/capabilities*' }).Count -eq 1
    }
    Test-Case 'it checks the Content Safety, Document Intelligence and Foundry SKUs the demo profile uses' {
        $run.Output -like '*PASS  Content Safety S0 : offered in uksouth*' -and $run.Output -like '*PASS  Document Intelligence F0 : offered in uksouth*' -and
        $run.Output -like '*PASS  Foundry S0 : offered in uksouth*' -and
        @($global:DeployFake.AzCalls | Where-Object { ($_ -join ' ') -like 'cognitiveservices account list-skus --kind * --location uksouth *' }).Count -eq 3
    }
    Test-Case 'it says what only a deploy can show' { $run.Output -like '*INFO  Cosmos DB and Container Apps : not checked*' -and $run.Output -like '*INFO  AI Search Free capacity : *uksouth*' }

    $refused = @{
        uksouth = 'visible-subscriptions-restricted'; ukwest = 'visible-subscriptions-restricted'
        northeurope = 'visible-provisioning-restricted'; westeurope = 'visible-provisioning-restricted'
        swedencentral = 'available'; germanywestcentral = 'available'; francecentral = 'error'; eastus2 = 'available'
    }
    Reset-Fake -Sql $refused -NoChatModel @('eastus2')
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'Visible, as recorded for uksouth, fails with Azure''s reason' {
        $run.Exit -eq 1 -and
        $run.Output -like "*FAIL  Azure SQL : this subscription may not create a server in uksouth. Azure says Visible: Subscriptions are restricted from provisioning in this region.*'Service and subscription limits'.*"
    }
    Test-Case 'it then names the candidate regions where Azure SQL is Available, and whether both models are offered there' {
        $line = @($run.Output -split "`n" | Where-Object { $_ -like 'INFO  Azure SQL elsewhere : Available to this subscription in:*' }) | Select-Object -First 1
        $line -and $line -like '*swedencentral (both models as Global Standard)*' -and $line -like '*eastus2 (not both models as Global Standard)*' -and
        $line -like '*germanywestcentral (its name is too long for the Cosmos DB account''s)*' -and
        $line -notlike '*ukwest*' -and $line -notlike '*northeurope*' -and $line -notlike '*francecentral*'
    }
    Test-Case 'a candidate whose capabilities can''t be read is named apart, not as open' {
        $run.Output -like '*INFO  Azure SQL elsewhere : could not be read for: francecentral*'
    }
    Test-Case 'it changes nothing and prints no id while it looks' {
        (Get-AzChanges).Count -eq 0 -and (Test-NothingPrinted $run.Text) -and (Test-SubscriptionNamed)
    }

    Reset-Fake -Location 'northeurope' -Sql $refused
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'Visible with the other recorded reason, for northeurope, fails with that reason' {
        $run.Exit -eq 1 -and $run.Output -like '*FAIL  Azure SQL : this subscription may not create a server in northeurope. Azure says Visible: Provisioning is restricted in this region.*'
    }

    Reset-Fake -Sql @{ uksouth = 'error'; swedencentral = 'available' }
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'a capabilities call that fails is a FAIL, never a pass, and the candidates are still checked' {
        $run.Exit -eq 1 -and $run.Output -like '*FAIL  Azure SQL : its capabilities in uksouth could not be read*' -and
        $run.Output -like '*Available to this subscription in: swedencentral (both models as Global Standard)*' -and (Test-NothingPrinted $run.Text)
    }

    Reset-Fake -Sql @{ uksouth = 'other' }
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'any status other than Available fails, even without a reason' {
        $run.Exit -eq 1 -and $run.Output -like '*FAIL  Azure SQL : this subscription may not create a server in uksouth. Azure says Default, with no reason given*' -and
        $run.Output -like "*Available in none of: uksouth, ukwest*Service and subscription limits*"
    }

    Reset-Fake -Location 'swedencentral' -Sql $refused
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'with location swedencentral, Available as recorded, it passes, and checks the providers against Sweden Central' {
        $run.Exit -eq 0 -and $run.Output -like '*PASS  Region : swedencentral (Sweden Central)*' -and
        $run.Output -like '*PASS  Azure SQL : this subscription may create a server in swedencentral (Available)*' -and
        $run.Output -like '*Resource providers in swedencentral*' -and $run.Output -like '*PASS  Microsoft.Sql*' -and
        $run.Output -like '*Models (Global Standard, swedencentral)*' -and
        @($global:DeployFake.AzCalls | Where-Object { ($_ -join ' ') -like 'cognitiveservices model list --location swedencentral *' }).Count -eq 1
    }

    Reset-Fake -Location 'swedencentral' -Sql $refused -ProviderLocations @('UK South', 'UK West')
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'a resource type not offered in the chosen region fails, named by the region''s display name' {
        $run.Exit -eq 1 -and $run.Output -like '*FAIL  Microsoft.App : not offered in Sweden Central: managedEnvironments, containerApps, jobs*'
    }

    Reset-Fake -Location 'westus9'
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'a location that isn''t one of the subscription''s regions fails, and the providers are checked for registration only' {
        $run.Exit -eq 1 -and $run.Output -like "*FAIL  Region : westus9 isn't a region this subscription can use*" -and
        $run.Output -like '*WARN  Microsoft.Sql : registered; whether it is offered in the region is unknown*'
    }

    Reset-Fake -Location 'germanywestcentral' -Sql @{ germanywestcentral = 'available' }
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'a region whose name makes the Cosmos DB account''s name too long fails before anything is planned' {
        $run.Exit -eq 1 -and $run.Output -like '*FAIL  Names : the Cosmos DB account''s name would have 49 characters in germanywestcentral, and Cosmos DB allows 44. Choose a region whose name has 13 characters or fewer*'
    }

    Reset-Fake -SkuRestricted @('ContentSafety') -SkuMissing @('FormRecognizer')
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'a SKU restricted for the subscription, or not offered, in the region fails' {
        $run.Exit -eq 1 -and $run.Output -like '*FAIL  Content Safety S0 : restricted for this subscription in uksouth: NotAvailableForSubscription*' -and
        $run.Output -like '*FAIL  Document Intelligence F0 : not offered in uksouth*' -and $run.Output -like '*PASS  Foundry S0*'
    }

    Reset-Fake -AzFail @('cognitiveservices account list-skus*')
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'SKUs that can''t be read fail, rather than pass' { $run.Exit -eq 1 -and $run.Output -like '*FAIL  Content Safety S0 : the SKUs could not be read*' }

    Reset-Fake -Location 'swedencentral' -Sql $refused -Groups @($ukGroup)
    $run = Invoke-Script 'preflight.ps1'
    Test-Case 'a workload deployed in another region fails the check, and says how to put it right' {
        $run.Exit -eq 1 -and $run.Output -like '*FAIL  The workload is deployed in another region : it is in uksouth, but tenant.local.json names swedencentral. Tear it down with location set to uksouth*'
    }

    Write-Host 'Guard.ps1'

    Test-Case 'Protect-Output hides ids, users, hosts, IP addresses and this workload''s names, and keeps the rest' {
        . (Join-Path $deploy 'Guard.ps1')
        $line = "Created rg-agenticai-demo-uksouth-001 and kvagenticaidemoab12 at https://srch-agenticai-demo-uksouth-001-ab12.search.windows.net for someone@example.org in /subscriptions/$subscription from 51.140.0.1"
        $hidden = $line | Protect-Output
        $hidden -eq 'Created rg-{name} and kv{name} at https://{host}.search.windows.net for {user} in /subscriptions/{id} from {ip}'
    }

    # As Terraform 1.17 shortens an id longer than 80 characters in its progress lines: the first 39 characters, "...",
    # then the last 38 (truncateId in internal/command/views/hook_ui.go).
    function Get-ShortId([string] $Id) { if ($Id.Length -le 80) { $Id } else { $Id.Substring(0, 39) + '...' + $Id.Substring($Id.Length - 38) } }
    # No run of four or more characters of the made-up subscription id may be left, whole or cut.
    function Test-NoIdPart([string] $Text) { -not ($subscription -split '-' | Where-Object { $Text.Contains($_.Substring(0, 4)) }) }
    $server = "/subscriptions/$subscription/resourceGroups/rg-$suffix/providers/Microsoft.Sql/servers/sql-$suffix-$unique"
    $group = "/subscriptions/$subscription/resourceGroups/rg-$suffix"

    Test-Case 'the made-up id is long enough for Terraform to cut it inside the subscription id' {
        (Get-ShortId $server) -match '^/subscriptions/[0-9a-f-]{24}\.\.\.'
    }

    Test-Case 'Protect-Output hides an id that Terraform shortened in a progress line, and keeps the resource and the time' {
        . (Join-Path $deploy 'Guard.ps1')
        $hidden = "module.sql.azurerm_mssql_server.main: Still destroying... [id=$(Get-ShortId $server), 10s elapsed]" | Protect-Output
        $hidden -eq 'module.sql.azurerm_mssql_server.main: Still destroying... [id={id}, 10s elapsed]' -and (Test-NoIdPart $hidden)
    }

    Test-Case 'Protect-Output hides a whole id in the lines that start and finish a change' {
        . (Join-Path $deploy 'Guard.ps1')
        $lines = @(
            "azurerm_resource_group.main: Destroying... [id=$group]",
            "module.sql.azurerm_mssql_server.main: Creation complete after 2m10s [id=$(Get-ShortId $server)]",
            'azurerm_resource_group.main: Destruction complete after 1m26s'
        ) | Protect-Output
        $lines[0] -eq 'azurerm_resource_group.main: Destroying... [id={id}]' -and
        $lines[1] -eq 'module.sql.azurerm_mssql_server.main: Creation complete after 2m10s [id={id}]' -and
        $lines[2] -eq 'azurerm_resource_group.main: Destruction complete after 1m26s'
    }

    Test-Case 'Protect-Output hides the part of a GUID on either side of a "..." outside a Terraform progress line' {
        . (Join-Path $deploy 'Guard.ps1')
        $short = Get-ShortId $server
        $cut = "scope=$($subscription.Substring(0, 24))...$($subscription.Substring(24))/resourceGroups/other"
        $hidden = @("Error: deleting /subscriptions/$($subscription.Substring(0, 24))...osoft.Sql/servers/x", $cut, "at $short") | Protect-Output
        $hidden[0] -eq 'Error: deleting /subscriptions/{id}...osoft.Sql/servers/x' -and
        $hidden[1] -eq 'scope={id}...{id}/resourceGroups/other' -and
        $hidden[2] -like 'at /subscriptions/{id}...*' -and
        -not ($hidden | Where-Object { -not (Test-NoIdPart $_) })
    }

    Test-Case 'the example pin file has both ids, the default region, and holds no real id' {
        $example = Get-Content (Join-Path $repo 'infra/entra/tenant.local.json.example') -Raw | ConvertFrom-Json
        $example.tenantId -eq '00000000-0000-0000-0000-000000000000' -and $example.subscriptionId -eq '00000000-0000-0000-0000-000000000000' -and
        $example.location -eq 'uksouth'
    }

    if (-not (Get-Command git -CommandType Application -ErrorAction SilentlyContinue)) {
        Write-Host 'skip  git ignores the pin file, backend.hcl and saved plans : git is not on PATH'
    }
    else {
        Test-Case 'git ignores the pin file, backend.hcl and saved plans' {
            Push-Location $repo
            try {
                $ignored = @(git check-ignore infra/entra/tenant.local.json infra/terraform/backend.hcl infra/terraform/demo.tfplan infra/policy/demo.destroy.tfplan)
                $ignored.Count -eq 4
            }
            finally { Pop-Location }
        }
    }
}
finally {
    Remove-Item -Recurse -Force $work
    foreach ($name in 'az', 'terraform', 'Get-PlanKey', 'dotnet', 'git', 'New-NotInstalled', 'Invoke-RestMethod', 'Test-RetailPriceRequest', 'Get-RetailPriceAnswer') { Remove-Item "Function:\$name" -ErrorAction SilentlyContinue }
    foreach ($name in 'DeployFake', 'RecordedRetailPrices', 'RetailPriceRequests', 'RetailPricesDown') { Remove-Variable $name -Scope Global -ErrorAction SilentlyContinue }
    foreach ($name in 'ARM_SUBSCRIPTION_ID', 'ARM_TENANT_ID', 'TF_VAR_subscription_id', 'TF_VAR_location') {
        Remove-Item "env:$name" -ErrorAction SilentlyContinue
    }
}

Write-Host ''
if ($script:Failures -gt 0) {
    Write-Host "$script:Failures failed."
    exit 1
}
Write-Host 'All passed.'
# Explicitly, because the scripts under test leave $LASTEXITCODE set, and GitHub's pwsh shell exits with it.
exit 0
