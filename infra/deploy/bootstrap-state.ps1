#Requires -Version 7.2
<#
.SYNOPSIS
Creates the storage for Terraform's state, in the one subscription named in infra/entra/tenant.local.json, and writes
infra/terraform/backend.hcl, which git ignores.

.DESCRIPTION
Makes the same checks as deploy.ps1 first. Then it creates, unless they already exist:
- a resource group for the state, tagged like the workload with env=state, in the region in tenant.local.json. One
  that already exists is found by its tags and kept, in whatever region it was made;
- a storage account with no keys (shared key access off), no public blob access, TLS 1.2, locally redundant, with
  blob versioning and 7 days of soft delete so that a bad write to the state can be undone;
- the Storage Blob Data Contributor role on it for you, so Terraform can sign in with Entra ID;
- a container named tfstate.

It costs pennies a month. It is kept when the workload is torn down, so the next session starts from the same state;
-Remove deletes it, and refuses while the workload's resource group still exists.

Names are hidden in everything it prints. backend.hcl holds the names but no ids, and git ignores it.

.EXAMPLE
pwsh infra/deploy/bootstrap-state.ps1 -WhatIf

.EXAMPLE
pwsh infra/deploy/bootstrap-state.ps1

.EXAMPLE
pwsh infra/deploy/bootstrap-state.ps1 -Remove
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    # Values of the costcenter and opsteam tags. The workload takes the same values from these variables.
    [string] $CostCenter = $env:TF_VAR_cost_center,
    [string] $OpsTeam = $env:TF_VAR_ops_team,

    # Delete the state storage instead.
    [switch] $Remove
)

. (Join-Path $PSScriptRoot 'Guard.ps1')

# Removing the state must work even if the spending limit has been reached or turned off. Creating it must not.
Assert-AllowedSubscription -Cleanup:$Remove

# The account name must be unique across Azure, so it ends with a hash of the subscription id: the id can't be read
# back from it.
$hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("$script:PinnedSubscription-state"))).ToLowerInvariant()
$account = "st$($script:Workload)state$($hash.Substring(0, 6))"
$container = 'tfstate'
$backend = Join-Path $script:DeployRoot 'infra/terraform/backend.hcl'

# The state storage is found by its tags, in whatever region it was made, because its account name has no region in
# it: a second one, made in another region, would clash with it. A new one goes to the region in tenant.local.json.
$tagged = @(Invoke-Az -Arguments @('group', 'list', '--tag', "app=$script:Workload"))
$stateGroups = @($tagged | Where-Object { (Get-Tag $_ 'env') -eq 'state' })
if ($stateGroups.Count -gt 1) {
    throw 'More than one resource group is tagged as the Terraform state (app=agenticai, env=state). Keep one, then try again. Nothing was changed.'
}
if ($stateGroups.Count -eq 1) {
    $resourceGroup = "$($stateGroups[0].name)"
    $stateLocation = if ($stateGroups[0].PSObject.Properties['location'] -and "$($stateGroups[0].location)") { "$($stateGroups[0].location)" } else { $script:Location }
    if ($stateLocation -ne $script:Location) {
        Write-Host "The Terraform state stays where it was made, in $stateLocation. The workload goes to $($script:Location). To keep the state in the same region, remove it with -Remove while nothing is deployed, then run this again."
    }
}
else {
    $resourceGroup = "rg-$script:Workload-state-$script:Location-001"
    $stateLocation = $script:Location
}

if ($Remove) {
    $workloadGroups = @($tagged | Where-Object { (Get-Tag $_ 'env') -ne 'state' })
    if ($workloadGroups.Count -gt 0) {
        throw 'The workload is still deployed. Tear it down first with teardown.ps1, because its state is kept here. Nothing was changed.'
    }

    $exists = Invoke-Az -Arguments @('group', 'exists', '--name', $resourceGroup)
    if (-not $exists) {
        Write-Host 'There is no state storage to remove.'
        return
    }

    if ($PSCmdlet.ShouldProcess('the Terraform state resource group', 'Delete')) {
        Invoke-Az -Arguments @('group', 'delete', '--name', $resourceGroup, '--yes') | Out-Null
        if (Test-Path $backend) { Remove-Item $backend -Force }
        Write-Host 'Deleted the Terraform state resource group and backend.hcl. A deleted storage account can be recovered for 14 days.'
    }
    return
}

if (-not $CostCenter -or -not $OpsTeam) {
    throw 'Give -CostCenter and -OpsTeam, or set TF_VAR_cost_center and TF_VAR_ops_team, for the mandatory tags. Nothing was changed.'
}

$tags = @("app=$script:Workload", 'env=state', 'criticality=low', "costcenter=$CostCenter", "opsteam=$OpsTeam")

if (-not (Invoke-Az -Arguments @('group', 'exists', '--name', $resourceGroup))) {
    if ($PSCmdlet.ShouldProcess('a resource group for the Terraform state', 'Create')) {
        Invoke-Az -Arguments (@('group', 'create', '--name', $resourceGroup, '--location', $stateLocation, '--tags') + $tags) | Out-Null
        Write-Host 'Created the resource group for the Terraform state.'
    }
}
else {
    Write-Host 'The resource group for the Terraform state already exists.'
}

$existing = Invoke-Az -AllowFailure -Arguments @('storage', 'account', 'show', '--name', $account, '--resource-group', $resourceGroup)
if (-not $existing) {
    if ($PSCmdlet.ShouldProcess('a storage account for the Terraform state, with no keys and no public access', 'Create')) {
        $existing = Invoke-Az -Arguments (@(
                'storage', 'account', 'create', '--name', $account, '--resource-group', $resourceGroup,
                '--location', $stateLocation, '--sku', 'Standard_LRS', '--kind', 'StorageV2', '--https-only', 'true',
                '--min-tls-version', 'TLS1_2', '--allow-blob-public-access', 'false', '--allow-shared-key-access', 'false',
                '--tags') + $tags)
        Write-Host 'Created the storage account for the Terraform state, with shared keys and public blob access off.'
    }
}
else {
    Write-Host 'The storage account for the Terraform state already exists.'
    if ($existing.allowSharedKeyAccess -ne $false -or $existing.allowBlobPublicAccess -ne $false) {
        throw 'The state storage account allows shared keys or public blob access. Turn both off before using it. Nothing more was changed.'
    }
}

if ($existing) {
    # Every run sets these, so a run that stopped part-way is repaired by the next.
    if ($PSCmdlet.ShouldProcess('the state storage account', 'Turn on blob versioning and 7 days of soft delete')) {
        Invoke-Az -Arguments @(
            'storage', 'account', 'blob-service-properties', 'update', '--account-name', $account,
            '--resource-group', $resourceGroup, '--enable-versioning', 'true', '--enable-delete-retention', 'true',
            '--delete-retention-days', '7') | Out-Null
        Write-Host 'Blob versioning and 7 days of soft delete are on for the state.'
    }

    $me = Invoke-Az -Tenant -Arguments @('ad', 'signed-in-user', 'show')
    $assigned = @(Invoke-Az -Arguments @('role', 'assignment', 'list', '--assignee', $me.id, '--scope', $existing.id, '--role', 'Storage Blob Data Contributor'))
    if ($assigned.Count -eq 0 -and $PSCmdlet.ShouldProcess('you, on the state storage account', 'Grant Storage Blob Data Contributor')) {
        Invoke-Az -Arguments @(
            'role', 'assignment', 'create', '--assignee-object-id', $me.id, '--assignee-principal-type', 'User',
            '--role', 'Storage Blob Data Contributor', '--scope', $existing.id) | Out-Null
        Write-Host 'Gave you Storage Blob Data Contributor on the state storage account.'
    }

    # A new role can take a few minutes to reach the storage service.
    if ($PSCmdlet.ShouldProcess('a container named tfstate', 'Create')) {
        for ($attempt = 1; ; $attempt++) {
            $made = Invoke-Az -AllowFailure -Arguments @('storage', 'container', 'create', '--name', $container, '--account-name', $account, '--auth-mode', 'login')
            if ($made) { break }
            if ($attempt -ge 10) { throw 'The tfstate container could not be created. The new role may not have reached the storage service yet: try again in a few minutes.' }
            Start-Sleep -Seconds 15
        }
        Write-Host 'The tfstate container is ready.'
    }

    if ($PSCmdlet.ShouldProcess('infra/terraform/backend.hcl', 'Write')) {
        @(
            '# Written by infra/deploy/bootstrap-state.ps1. Git ignores this file. The key is set by deploy.ps1.'
            "resource_group_name  = `"$resourceGroup`""
            "storage_account_name = `"$account`""
            "container_name       = `"$container`""
            'use_azuread_auth     = true'
        ) | Set-Content $backend
        Write-Host 'Wrote infra/terraform/backend.hcl.'
    }
}
