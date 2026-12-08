#Requires -Version 7.2
<#
.SYNOPSIS
Checks, without changing anything, that the subscription named in infra/entra/tenant.local.json can take the demo
profile, and prints PASS, WARN, FAIL or INFO for each check.

.DESCRIPTION
It reads only. It checks:
- the tools, and the same tenant and subscription guard as deploy.ps1, which also checks that the subscription is a
  Visual Studio one (its offer) with its spending limit on;
- that you are an Owner of it, which creating role assignments and the policy definition needs;
- that each resource provider is registered and offers its resource type in UK South;
- that the subscription's one free Cosmos DB account, free AI Search service and Document Intelligence F0 account
  aren't already used elsewhere, and that a free SQL database is still available;
- that the chat and embedding models are offered as Global Standard in UK South, with enough quota left;
- that nothing from an earlier session is still deployed or soft-deleted under a name the deploy needs.

Some things only a deploy can show, such as whether AI Search has free capacity in the region at that moment.

Ids, domains, user names and resource names are hidden in everything it prints. Exits with 1 if any check fails.

.EXAMPLE
pwsh infra/deploy/preflight.ps1
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingPositionalParameters', '', Justification = 'Each Write-Check reads as a row: outcome, check, detail.')]
[CmdletBinding()]
param(
    # The models and the quota, in thousands of tokens a minute, that the demo profile deploys. They match
    # infra/terraform/profiles/demo.tfvars.
    [string] $ChatModel = 'gpt-5.4-nano',
    [int] $ChatCapacity = 100,
    [string] $EmbeddingModel = 'text-embedding-3-small',
    [int] $EmbeddingCapacity = 50
)

. (Join-Path $PSScriptRoot 'Guard.ps1')

$script:Failures = 0
function Write-Check([ValidateSet('PASS', 'WARN', 'FAIL', 'INFO')] [string] $Outcome, [string] $Name, [string] $Detail = '') {
    $colour = @{ PASS = 'Green'; WARN = 'Yellow'; FAIL = 'Red'; INFO = 'Gray' }[$Outcome]
    if ($Outcome -eq 'FAIL') { $script:Failures++ }
    $line = if ($Detail) { "$Name : $Detail" } else { $Name }
    Write-Host ("{0,-5} {1}" -f $Outcome, ($line | Protect-Output)) -ForegroundColor $colour
}

function Test-InWorkload($Resource) {
    "$($Resource.id)" -match "/resourceGroups/rg-$($script:Workload)-[a-z]+-$($script:Location)-\d{3}/"
}

Write-Host 'Tools'
$terraform = Get-Command terraform -ErrorAction SilentlyContinue
if (-not $terraform) {
    Write-Check FAIL 'Terraform' 'not found: winget install Hashicorp.Terraform'
}
else {
    $version = ((& terraform version -json 2>$null) | Out-String | ConvertFrom-Json).terraform_version
    $parsed = $null
    if ([version]::TryParse("$version", [ref]$parsed) -and $parsed.Major -eq 1 -and $parsed.Minor -ge 17) { Write-Check PASS 'Terraform' $version }
    else { Write-Check FAIL 'Terraform' "$version found; 1.17 or later 1.x is needed" }
}

Write-Host ''
Write-Host 'Tenant and subscription'
try {
    Assert-AllowedSubscription
    Write-Check PASS 'The tenant and the default subscription match tenant.local.json, and it is a Visual Studio subscription with its spending limit on'
}
catch {
    Write-Check FAIL 'Tenant and subscription' $_.Exception.Message
    Write-Host ''
    Write-Host 'The other checks need the right subscription, so they were skipped.'
    exit 1
}

$me = Invoke-Az -Tenant -AllowFailure -Arguments @('ad', 'signed-in-user', 'show')
if ($me) {
    $roles = @(Invoke-Az -AllowFailure -Arguments @('role', 'assignment', 'list', '--assignee', $me.id, '--scope', "/subscriptions/$script:PinnedSubscription", '--include-inherited', '--include-groups') |
            ForEach-Object { "$($_.roleDefinitionName)" } | Sort-Object -Unique)
    if ($roles -contains 'Owner') { Write-Check PASS 'You are an Owner of the subscription' }
    else { Write-Check FAIL 'Your role' "Owner is needed, to create role assignments and the policy definition. Found: $(if ($roles) { $roles -join ', ' } else { 'none' })" }
}
else {
    Write-Check WARN 'Your role' 'could not be read'
}

Write-Host ''
Write-Host 'Resource providers in UK South'
$needed = [ordered]@{
    'Microsoft.App'                 = @('managedEnvironments', 'containerApps', 'jobs')
    'Microsoft.ApiManagement'       = @('service')
    'Microsoft.CognitiveServices'   = @('accounts')
    'Microsoft.Search'              = @('searchServices')
    'Microsoft.DocumentDB'          = @('databaseAccounts')
    'Microsoft.Sql'                 = @('servers')
    'Microsoft.KeyVault'            = @('vaults')
    'Microsoft.Storage'             = @('storageAccounts')
    'Microsoft.OperationalInsights' = @('workspaces')
    'Microsoft.Insights'            = @('components')
    'Microsoft.ManagedIdentity'     = @('userAssignedIdentities')
    'Microsoft.Consumption'         = @()
    'Microsoft.PolicyInsights'      = @()
}
foreach ($namespace in $needed.Keys) {
    $provider = Invoke-Az -AllowFailure -Arguments @('provider', 'show', '--namespace', $namespace)
    if (-not $provider) { Write-Check FAIL $namespace 'could not be read'; continue }
    if ("$($provider.registrationState)" -ne 'Registered') {
        Write-Check FAIL $namespace "not registered. Register it: az provider register --namespace $namespace"
        continue
    }

    $missing = @($needed[$namespace] | Where-Object {
            $type = $_
            $entry = @($provider.resourceTypes | Where-Object resourceType -eq $type) | Select-Object -First 1
            -not $entry -or @($entry.locations) -notcontains 'UK South'
        })
    if ($missing.Count -gt 0) { Write-Check FAIL $namespace "not offered in UK South: $($missing -join ', ')" }
    else { Write-Check PASS $namespace }
}

Write-Host ''
Write-Host 'Free tiers (one of each per subscription)'
$cosmos = @(Invoke-Az -Arguments @('cosmosdb', 'list') | Where-Object { $_.enableFreeTier -and -not (Test-InWorkload $_) })
if ($cosmos.Count -gt 0) { Write-Check FAIL 'Cosmos DB free tier' 'another account already has it. Set cosmos_free_tier = false (it then costs money) or delete that account' }
else { Write-Check PASS 'Cosmos DB free tier is available' }

$search = @(Invoke-Az -Arguments @('resource', 'list', '--resource-type', 'Microsoft.Search/searchServices') |
        Where-Object { $_.PSObject.Properties['sku'] -and $_.sku -and "$($_.sku.name)" -eq 'free' -and -not (Test-InWorkload $_) })
if ($search.Count -gt 0) { Write-Check FAIL 'AI Search Free' 'another service already uses it' }
else { Write-Check PASS 'AI Search Free is available' }

$accounts = @(Invoke-Az -Arguments @('cognitiveservices', 'account', 'list'))
$documentIntelligence = @($accounts | Where-Object { "$($_.kind)" -eq 'FormRecognizer' -and "$($_.sku.name)" -eq 'F0' -and -not (Test-InWorkload $_) })
if ($documentIntelligence.Count -gt 0) { Write-Check FAIL 'Document Intelligence F0' 'another account already uses it' }
else { Write-Check PASS 'Document Intelligence F0 is available' }

$databases = @(Invoke-Az -Arguments @('resource', 'list', '--resource-type', 'Microsoft.Sql/servers/databases'))
$free = 0
foreach ($database in $databases) {
    if (Test-InWorkload $database) { continue }
    $detail = Invoke-Az -AllowFailure -Arguments @('sql', 'db', 'show', '--ids', $database.id)
    if ($detail -and $detail.PSObject.Properties['useFreeLimit'] -and $detail.useFreeLimit) { $free++ }
}
if ($free -ge 10) { Write-Check FAIL 'Azure SQL free offer' 'all 10 free databases are in use' }
else { Write-Check PASS 'Azure SQL free offer' "$free of 10 free databases in use elsewhere" }
Write-Check INFO 'AI Search Free capacity' 'only a deploy can show whether UK South has free capacity at that moment'

Write-Host ''
Write-Host "Models (Global Standard, $script:Location)"
$models = @(Invoke-Az -Arguments @('cognitiveservices', 'model', 'list', '--location', $script:Location))
$usages = @(Invoke-Az -AllowFailure -Arguments @('cognitiveservices', 'usage', 'list', '--location', $script:Location))
foreach ($want in @(@{ Name = $ChatModel; Capacity = $ChatCapacity }, @{ Name = $EmbeddingModel; Capacity = $EmbeddingCapacity })) {
    $offered = @($models | Where-Object {
            "$($_.model.name)" -eq $want.Name -and @($_.model.skus | Where-Object { "$($_.name)" -eq 'GlobalStandard' }).Count -gt 0
        })
    if ($offered.Count -eq 0) {
        Write-Check FAIL $want.Name "not offered as Global Standard in $script:Location"
        continue
    }
    $versions = @($offered | ForEach-Object { "$($_.model.version)" } | Sort-Object -Unique) -join ', '
    Write-Check PASS $want.Name "offered as Global Standard (versions: $versions)"

    $usage = @($usages | Where-Object { "$($_.name.value)" -eq "OpenAI.GlobalStandard.$($want.Name)" }) | Select-Object -First 1
    if (-not $usage) {
        Write-Check WARN "$($want.Name) quota" 'not found; check it in the Foundry portal'
    }
    elseif (($usage.limit - $usage.currentValue) -ge $want.Capacity) {
        Write-Check PASS "$($want.Name) quota" "$($usage.limit - $usage.currentValue) thousand tokens a minute free; $($want.Capacity) needed"
    }
    else {
        Write-Check FAIL "$($want.Name) quota" "$($usage.limit - $usage.currentValue) thousand tokens a minute free; $($want.Capacity) needed"
    }
}

Write-Host ''
Write-Host 'Left from an earlier session'
$groups = @(Invoke-Az -Arguments @('group', 'list', '--tag', "app=$script:Workload") | Where-Object { (Get-Tag $_ 'env') -ne 'state' })
if ($groups.Count -gt 0) { Write-Check WARN 'The workload is already deployed' "$($script:CostWarning) Tear it down if this is not the session you meant to continue" }
else { Write-Check PASS 'Nothing of the workload is deployed' }

# Only this deployment's exact names block the deploy. The names come from the same hash of the subscription id that
# the Terraform naming module uses. A list that can't be read fails the check rather than passing it.
$names = Get-WorkloadNames 'demo'
$deletedAccountId = '/resourceGroups/([^/]+)/deletedAccounts/([^/]+)$'
$accountNames = @($names.ContentSafety, $names.DocumentIntelligence, $names.Foundry)
try {
    $deletedAccounts = @(Invoke-Az -Arguments @('cognitiveservices', 'account', 'list-deleted'))
    $blocking = @($deletedAccounts | Where-Object { "$($_.id)" -match $deletedAccountId -and $accountNames -contains $Matches[2] -and $Matches[1] -eq $names.ResourceGroup })
    if ($blocking.Count -gt 0) { Write-Check FAIL 'Soft-deleted AI services accounts' "$($blocking.Count) hold names the deploy needs. Purge them: pwsh infra/deploy/leftovers.ps1 -Purge" }
    else { Write-Check PASS 'No soft-deleted AI services account holds a name the deploy needs' }
}
catch { Write-Check FAIL 'Soft-deleted AI services accounts' "could not be read: $($_.Exception.Message)" }

try {
    $deletedGateways = @(Invoke-Az -Arguments @('apim', 'deletedservice', 'list'))
    if (@($deletedGateways | Where-Object { "$($_.name)" -eq $names.ApiManagement }).Count -gt 0) { Write-Check FAIL 'Soft-deleted API Management' 'it holds the name the deploy needs. Purge it: pwsh infra/deploy/leftovers.ps1 -Purge' }
    else { Write-Check PASS 'No soft-deleted API Management service holds the name the deploy needs' }
}
catch { Write-Check FAIL 'Soft-deleted API Management' "could not be read: $($_.Exception.Message)" }

try {
    $deletedVaults = @(Invoke-Az -Arguments @('keyvault', 'list-deleted', '--resource-type', 'vault'))
    if (@($deletedVaults | Where-Object { "$($_.name)" -eq $names.KeyVault }).Count -gt 0) { Write-Check INFO 'Soft-deleted Key Vault' 'purge protection keeps it for its retention period; Terraform recovers it on deploy' }
    else { Write-Check PASS 'No soft-deleted Key Vault holds the name the deploy needs' }
}
catch { Write-Check FAIL 'Soft-deleted Key Vault' "could not be read: $($_.Exception.Message)" }

Write-Host ''
if ($script:Failures -gt 0) {
    Write-Host "$script:Failures checks failed. Fix them before deploying."
    exit 1
}
Write-Host 'Ready to deploy. Next: pwsh infra/deploy/bootstrap-state.ps1, then pwsh infra/deploy/deploy.ps1'
exit 0
