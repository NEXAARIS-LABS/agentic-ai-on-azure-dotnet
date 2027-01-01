#Requires -Version 7.2
<#
.SYNOPSIS
Checks by tag, after teardown.ps1, that nothing of the workload is left in the subscription named in
infra/entra/tenant.local.json, including soft-deleted resources, and says what each costs.

.DESCRIPTION
Checks the tenant and the subscription as deploy.ps1 does, but not the spending limit, so it still works once the limit
has been reached. Then it lists:
- resource groups and resources tagged app=agenticai (the Terraform state storage, tagged env=state, is listed
  apart: it is kept on purpose, and bootstrap-state.ps1 -Remove deletes it);
- the policy definition and any assignment that the policy configuration makes at subscription level;
- soft-deleted AI services accounts, API Management services, Key Vaults, Log Analytics workspaces, storage
  accounts and SQL servers with the exact names this deployment's resources have. The names come from the same hash
  of the subscription id that the Terraform naming module uses. Others with similar names are mentioned and left
  alone.

It changes nothing unless -Purge is given. -Purge purges this deployment's soft-deleted AI services accounts and API
Management service, the two kinds that can be purged and that would block the names on the next deploy. A Key Vault
can't be purged: purge protection keeps it for its retention period.

Names are hidden in everything it prints. Exits with 1 while anything is left that should not be, or if any list
couldn't be read, because then the check is incomplete.

.EXAMPLE
pwsh infra/deploy/leftovers.ps1

.EXAMPLE
pwsh infra/deploy/leftovers.ps1 -Purge
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateSet('demo', 'secure')]
    [Alias('Profile')]
    [string] $DeployProfile = 'demo',

    # Purge this deployment's soft-deleted resources that can be purged.
    [switch] $Purge
)

. (Join-Path $PSScriptRoot 'Guard.ps1')

Assert-AllowedSubscription -Cleanup
Assert-DeployedRegion
$names = Get-WorkloadNames $DeployProfile

$script:Left = 0
$script:Incomplete = 0
$script:Purged = [Collections.Generic.List[string]]::new()
function Write-Item([ValidateSet('LEFT', 'KEPT', 'NOTE', 'FAIL')] [string] $Outcome, [string] $Text) {
    $colour = @{ LEFT = 'Red'; KEPT = 'Gray'; NOTE = 'Yellow'; FAIL = 'Red' }[$Outcome]
    if ($Outcome -eq 'LEFT') { $script:Left++ }
    if ($Outcome -eq 'FAIL') { $script:Incomplete++ }
    Write-Host ("{0,-5} {1}" -f $Outcome, ($Text | Protect-Output)) -ForegroundColor $colour
}

# A list from Azure, or nothing and a FAIL line if it couldn't be read: an unread list is never taken as empty.
function Get-Inventory([string] $What, [scriptblock] $Read) {
    try {
        $items = @(& $Read)
        return $items
    }
    catch {
        Write-Item FAIL "couldn't check $What : $($_.Exception.Message)"
        return @()
    }
}

# Soft-deleted items whose names look like this workload's but aren't this deployment's are left alone.
function Write-Other([object[]] $Items, [string] $What) {
    $others = @($Items | Where-Object { "$($_.name)" -like "*$script:Workload*" })
    if ($others.Count -gt 0) {
        Write-Item NOTE "$($others.Count) other soft-deleted $What with similar names, not this deployment's: left alone"
    }
}

Write-Host ''
Write-Host 'Resource groups and resources tagged app=agenticai'
$groups = @(Get-Inventory 'resource groups' { Invoke-Az -Arguments @('group', 'list', '--tag', "app=$script:Workload") })
$resources = @(Get-Inventory 'resources' { Invoke-Az -Arguments @('resource', 'list', '--tag', "app=$script:Workload") })
foreach ($group in $groups) {
    if ((Get-Tag $group 'env') -eq 'state') { Write-Item KEPT "resource group $($group.name): the Terraform state, kept on purpose. bootstrap-state.ps1 -Remove deletes it" }
    else { Write-Item LEFT "resource group $($group.name)" }
}
foreach ($resource in $resources) {
    if ((Get-Tag $resource 'env') -eq 'state') { Write-Item KEPT "$($resource.type) $($resource.name): the Terraform state, a few KB of storage, pennies a month" }
    else { Write-Item LEFT "$($resource.type) $($resource.name)" }
}
if ($groups.Count + $resources.Count -eq 0) { Write-Host 'None.' }

Write-Host ''
Write-Host 'Policy objects at subscription level'
$definitions = @(Get-Inventory 'policy set definitions' { Invoke-Az -Arguments @('policy', 'set-definition', 'list') } | Where-Object { "$($_.name)" -like "$script:Workload-*" })
$assignments = @(Get-Inventory 'policy assignments' { Invoke-Az -Arguments @('policy', 'assignment', 'list') } | Where-Object { "$($_.name)" -like "$script:Workload-*" })
foreach ($definition in $definitions) { Write-Item LEFT "policy set definition $($definition.name). It costs nothing, but teardown.ps1 should have removed it" }
foreach ($assignment in $assignments) { Write-Item LEFT "policy assignment $($assignment.name)" }
if ($definitions.Count + $assignments.Count -eq 0) { Write-Host 'None.' }

Write-Host ''
Write-Host 'Soft-deleted resources with this deployment''s names'
$found = 0

# The id names the location and resource group an account was deleted from: .../locations/{l}/resourceGroups/{g}/deletedAccounts/{n}
$deletedAccountId = '/locations/([^/]+)/resourceGroups/([^/]+)/deletedAccounts/([^/]+)$'
$accountNames = @($names.ContentSafety, $names.DocumentIntelligence, $names.Foundry)
$deletedAccounts = @(Get-Inventory 'soft-deleted AI services accounts' { Invoke-Az -Arguments @('cognitiveservices', 'account', 'list-deleted') })
$ourAccounts = @($deletedAccounts | Where-Object {
        "$($_.id)" -match $deletedAccountId -and $accountNames -contains $Matches[3] -and $Matches[2] -eq $names.ResourceGroup
    })
Write-Other @($deletedAccounts | Where-Object { $ourAccounts -notcontains $_ }) 'AI services accounts'
foreach ($account in $ourAccounts) {
    $found++
    $null = "$($account.id)" -match $deletedAccountId
    if ($Purge -and $PSCmdlet.ShouldProcess(("the soft-deleted AI services account $($account.name)" | Protect-Output), 'Purge')) {
        Invoke-Az -Arguments @('cognitiveservices', 'account', 'purge', '--location', $Matches[1], '--resource-group', $Matches[2], '--name', $Matches[3]) | Out-Null
        Write-Item NOTE "purged the AI services account $($account.name)"
        $script:Purged.Add("AI services account $($account.name)")
        continue
    }
    Write-Item LEFT "AI services account $($account.name), soft-deleted for 48 hours. Cost: nothing for this workload, whose deployments are pay-per-token; provisioned deployments would be billed until it is purged. It holds the name the next deploy needs. Purge it with -Purge"
}

$deletedGateways = @(Get-Inventory 'soft-deleted API Management services' { Invoke-Az -Arguments @('apim', 'deletedservice', 'list') })
Write-Other @($deletedGateways | Where-Object { "$($_.name)" -ne $names.ApiManagement }) 'API Management services'
foreach ($gateway in @($deletedGateways | Where-Object { "$($_.name)" -eq $names.ApiManagement })) {
    $found++
    if ($Purge -and $PSCmdlet.ShouldProcess(("the soft-deleted API Management service $($gateway.name)" | Protect-Output), 'Purge')) {
        Invoke-Az -Arguments @('apim', 'deletedservice', 'purge', '--service-name', $gateway.name, '--location', $gateway.location) | Out-Null
        Write-Item NOTE "purged the API Management service $($gateway.name)"
        $script:Purged.Add("API Management service $($gateway.name)")
        continue
    }
    Write-Item LEFT "API Management service $($gateway.name), soft-deleted for 48 hours. Cost: not stated; Microsoft's documentation doesn't say whether a deleted service is billed, so treat it as possibly billed. It holds the name. Purge it with -Purge"
}

$deletedVaults = @(Get-Inventory 'soft-deleted Key Vaults' { Invoke-Az -Arguments @('keyvault', 'list-deleted', '--resource-type', 'vault') })
foreach ($vault in @($deletedVaults | Where-Object { "$($_.name)" -eq $names.KeyVault })) {
    $found++
    $until = if ($vault.PSObject.Properties['properties'] -and $vault.properties.scheduledPurgeDate) { ([datetime]$vault.properties.scheduledPurgeDate).ToString('d MMMM yyyy') } else { 'the end of its retention period' }
    Write-Item KEPT "Key Vault $($vault.name), soft-deleted until $until. Cost: nothing, because nothing can be done to a deleted vault. It can't be purged, because purge protection is on. The next deploy recovers it"
}

$deletedWorkspaces = @(Get-Inventory 'soft-deleted Log Analytics workspaces' { Invoke-Az -Arguments @('monitor', 'log-analytics', 'workspace', 'list-deleted-workspaces') })
foreach ($workspace in @($deletedWorkspaces | Where-Object { "$($_.name)" -eq $names.LogAnalytics })) {
    $found++
    Write-Item NOTE "Log Analytics workspace $($workspace.name), soft-deleted for 14 days. Cost: not stated; it takes no new data while deleted. Terraform deletes it permanently on destroy, so this means that setting was off. It can only be removed early by recovering it and deleting it with --force"
}

$deletedStorage = @(Get-Inventory 'deleted storage accounts' { (Invoke-ArmGet -Path '/providers/Microsoft.Storage/deletedAccounts' -ApiVersion '2023-05-01').value })
foreach ($account in @($deletedStorage | Where-Object { "$($_.name)" -eq $names.Storage -or "$($_.name)" -like "st$($script:Workload)state*" })) {
    $found++
    Write-Item KEPT "storage account $($account.name), deleted and recoverable for 14 days. Cost: no charge is stated for a deleted account. It can't be purged, and Azure deletes it after that"
}

$deletedServers = @(Get-Inventory 'deleted SQL servers' { (Invoke-ArmGet -Path '/providers/Microsoft.Sql/deletedServers' -ApiVersion '2021-11-01').value })
foreach ($server in @($deletedServers | Where-Object { "$($_.name)" -eq $names.SqlServer })) {
    $found++
    Write-Item KEPT "SQL server $($server.name), deleted and recoverable for 7 days. Cost: no charge is stated for a deleted server. It can't be purged, and Azure deletes it after that"
}

if ($found -eq 0) { Write-Host 'None.' }

Write-Host ''
if ($script:Purged.Count -gt 0) {
    Write-Host "Purged by this run: $(($script:Purged | Protect-Output) -join '; ')."
}
else {
    Write-Host 'Purged by this run: nothing.'
}

Write-Host ''
if ($script:Incomplete -gt 0) {
    Write-Host "$script:Incomplete lists couldn't be read, so this check is incomplete. Fix the cause shown above and run it again."
    exit 1
}
if ($script:Left -gt 0) {
    Write-Host "$script:Left items are left that should not be. Run teardown.ps1 again, or -Purge for the soft-deleted ones."
    exit 1
}
Write-Host 'Nothing of the workload is left, apart from anything listed as KEPT above.'
exit 0
