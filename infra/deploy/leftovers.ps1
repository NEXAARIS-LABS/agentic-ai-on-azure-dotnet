#Requires -Version 7.2
<#
.SYNOPSIS
Checks by tag, after teardown.ps1, that nothing of the workload is left in the subscription named in
infra/entra/tenant.local.json, including soft-deleted resources, and says what each costs.

.DESCRIPTION
Makes the same tenant and subscription checks as deploy.ps1, then lists:
- resource groups and resources tagged app=agenticai (the Terraform state storage, tagged env=state, is listed
  apart: it is kept on purpose, and bootstrap-state.ps1 -Remove deletes it);
- the policy definition and any assignment that the policy configuration makes at subscription level;
- soft-deleted AI services accounts, API Management services, Key Vaults, Log Analytics workspaces, storage
  accounts and SQL servers whose names belong to this workload.

It changes nothing unless -Purge is given. -Purge purges the soft-deleted AI services accounts and API Management
services, the two kinds that can be purged and that would block the names on the next deploy. A Key Vault can't be
purged: purge protection keeps it for its retention period.

Names are hidden in everything it prints. Exits with 1 while anything is left that should not be: a workload
resource, a subscription-level policy object or a soft-deleted resource that can be purged.

.EXAMPLE
pwsh infra/deploy/leftovers.ps1

.EXAMPLE
pwsh infra/deploy/leftovers.ps1 -Purge
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    # Purge the soft-deleted resources that can be purged.
    [switch] $Purge
)

. (Join-Path $PSScriptRoot 'Guard.ps1')

Assert-AllowedSubscription

$script:Left = 0
function Write-Item([ValidateSet('LEFT', 'KEPT', 'NOTE')] [string] $Outcome, [string] $Text) {
    $colour = @{ LEFT = 'Red'; KEPT = 'Gray'; NOTE = 'Yellow' }[$Outcome]
    if ($Outcome -eq 'LEFT') { $script:Left++ }
    Write-Host ("{0,-5} {1}" -f $Outcome, ($Text | Protect-Output)) -ForegroundColor $colour
}

function Test-Ours($Item) { "$($Item.name)" -like "*$script:Workload*" }

Write-Host ''
Write-Host 'Resource groups and resources tagged app=agenticai'
$groups = @(Invoke-Az -Arguments @('group', 'list', '--tag', "app=$script:Workload"))
$resources = @(Invoke-Az -Arguments @('resource', 'list', '--tag', "app=$script:Workload"))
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
$definitions = @(Invoke-Az -AllowFailure -Arguments @('policy', 'set-definition', 'list') | Where-Object { "$($_.name)" -like "$script:Workload-*" })
$assignments = @(Invoke-Az -AllowFailure -Arguments @('policy', 'assignment', 'list') | Where-Object { "$($_.name)" -like "$script:Workload-*" })
foreach ($definition in $definitions) { Write-Item LEFT "policy set definition $($definition.name). It costs nothing, but teardown.ps1 should have removed it" }
foreach ($assignment in $assignments) { Write-Item LEFT "policy assignment $($assignment.name)" }
if ($definitions.Count + $assignments.Count -eq 0) { Write-Host 'None.' }

Write-Host ''
Write-Host 'Soft-deleted resources'
$found = 0

foreach ($account in @(Invoke-Az -AllowFailure -Arguments @('cognitiveservices', 'account', 'list-deleted') | Where-Object { Test-Ours $_ })) {
    $found++
    # The id names the resource group and location the account was deleted from: .../locations/{l}/resourceGroups/{g}/deletedAccounts/{n}
    if ("$($account.id)" -match '/locations/([^/]+)/resourceGroups/([^/]+)/deletedAccounts/([^/]+)$' -and $Purge -and
        $PSCmdlet.ShouldProcess(("the soft-deleted AI services account $($account.name)" | Protect-Output), 'Purge')) {
        Invoke-Az -Arguments @('cognitiveservices', 'account', 'purge', '--location', $Matches[1], '--resource-group', $Matches[2], '--name', $Matches[3]) | Out-Null
        Write-Item NOTE "purged the AI services account $($account.name)"
        continue
    }
    Write-Item LEFT "AI services account $($account.name), soft-deleted for 48 hours. It holds the name, and provisioned deployments on it would be billed until it is purged (this workload's are pay-per-token). Purge it with -Purge"
}

foreach ($gateway in @(Invoke-Az -AllowFailure -Arguments @('apim', 'deletedservice', 'list') | Where-Object { Test-Ours $_ })) {
    $found++
    if ($Purge -and $PSCmdlet.ShouldProcess(("the soft-deleted API Management service $($gateway.name)" | Protect-Output), 'Purge')) {
        Invoke-Az -Arguments @('apim', 'deletedservice', 'purge', '--service-name', $gateway.name, '--location', $gateway.location) | Out-Null
        Write-Item NOTE "purged the API Management service $($gateway.name)"
        continue
    }
    Write-Item LEFT "API Management service $($gateway.name), soft-deleted for 48 hours. It holds the name, and Microsoft's documentation doesn't say whether it is billed meanwhile. Purge it with -Purge"
}

foreach ($vault in @(Invoke-Az -AllowFailure -Arguments @('keyvault', 'list-deleted', '--resource-type', 'vault') | Where-Object { Test-Ours $_ })) {
    $found++
    $until = if ($vault.PSObject.Properties['properties'] -and $vault.properties.scheduledPurgeDate) { ([datetime]$vault.properties.scheduledPurgeDate).ToString('d MMMM yyyy') } else { 'the end of its retention period' }
    Write-Item KEPT "Key Vault $($vault.name), soft-deleted until $until. It can't be purged, because purge protection is on. Nothing can be done to a deleted vault, so it isn't charged. The next deploy recovers it"
}

foreach ($workspace in @(Invoke-Az -AllowFailure -Arguments @('monitor', 'log-analytics', 'workspace', 'list-deleted-workspaces') | Where-Object { Test-Ours $_ })) {
    $found++
    Write-Item NOTE "Log Analytics workspace $($workspace.name), soft-deleted for 14 days. Terraform deletes it permanently on destroy, so this means that setting was off. It can only be removed early by recovering it and deleting it with --force"
}

$storage = Invoke-ArmGet -Path '/providers/Microsoft.Storage/deletedAccounts' -ApiVersion '2023-05-01' -AllowFailure
if ($null -eq $storage) { Write-Item NOTE 'deleted storage accounts could not be checked' }
$deletedStorage = if ($storage) { @($storage.value) } else { @() }
foreach ($account in @($deletedStorage | Where-Object { Test-Ours $_ })) {
    $found++
    Write-Item KEPT "storage account $($account.name), deleted and recoverable for 14 days. It can't be purged, and Azure deletes it after that"
}

$servers = Invoke-ArmGet -Path '/providers/Microsoft.Sql/deletedServers' -ApiVersion '2021-11-01' -AllowFailure
if ($null -eq $servers) { Write-Item NOTE 'deleted SQL servers could not be checked' }
$deletedServers = if ($servers) { @($servers.value) } else { @() }
foreach ($server in @($deletedServers | Where-Object { Test-Ours $_ })) {
    $found++
    Write-Item KEPT "SQL server $($server.name), deleted and recoverable for 7 days. It can't be purged, and Azure deletes it after that"
}

if ($found -eq 0) { Write-Host 'None.' }

Write-Host ''
if ($script:Left -gt 0) {
    Write-Host "$script:Left items are left that should not be. Run teardown.ps1 again, or -Purge for the soft-deleted ones."
    exit 1
}
Write-Host 'Nothing of the workload is left, apart from anything listed as KEPT above.'
exit 0
