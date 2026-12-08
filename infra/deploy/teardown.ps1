#Requires -Version 7.2
<#
.SYNOPSIS
Plans, then applies, the destruction of everything deploy.ps1 made: the policy first, then the workload.

.DESCRIPTION
Makes the same checks as deploy.ps1 before Terraform runs: the Azure CLI's tenant and default subscription must match
infra/entra/tenant.local.json, which must name both, and the subscription must be a Visual Studio Enterprise one.

Without -Apply it makes a destroy plan for each configuration that still holds resources, saves it and shows it, and
changes nothing. With -Apply it applies exactly those saved plans, after checking that each was made for the pinned
subscription.

It leaves the Terraform state storage from bootstrap-state.ps1, which costs pennies a month; bootstrap-state.ps1
-Remove deletes it. Run leftovers.ps1 afterwards to check by tag that nothing else is left, including soft-deleted
resources.

.EXAMPLE
pwsh infra/deploy/teardown.ps1

.EXAMPLE
pwsh infra/deploy/teardown.ps1 -Apply
#>
[CmdletBinding()]
param(
    [ValidateSet('demo', 'secure')]
    [Alias('Profile')]
    [string] $DeployProfile = 'demo',

    # Apply the destroy plans saved by the last run without -Apply.
    [switch] $Apply
)

. (Join-Path $PSScriptRoot 'Guard.ps1')

Assert-Terraform
# Teardown must work even if the spending limit has been reached or turned off, so it checks only the pins.
Assert-AllowedSubscription -Cleanup

$planFile = "$DeployProfile.destroy.tfplan"

# The workload is read first, because the policy needs the name of its resource group.
Initialize-Terraform -Part 'workload' -DeployProfile $DeployProfile
$resourceGroup = Get-WorkloadResourceGroup $DeployProfile
Initialize-Terraform -Part 'policy' -DeployProfile $DeployProfile

$planned = 0
foreach ($part in 'policy', 'workload') {
    $planPath = Join-Path (Get-TerraformFolder $part) $planFile

    if (-not $Apply) {
        if ((Get-StateCount $part) -eq 0) {
            Write-Host "The $part configuration holds nothing, so there is nothing to destroy in it."
            continue
        }

        $arguments = @('-destroy', "-out=$planFile")
        if ($part -eq 'workload') { $arguments += "-var-file=profiles/$DeployProfile.tfvars" }
        else { $arguments += @('-var', "resource_group_name=$resourceGroup") }
        Invoke-Terraform -Part $part -Command 'plan' -Arguments $arguments

        $plan = Get-PlanJson -Part $part -PlanFile $planFile
        Assert-PlanForPinnedSubscription $plan
        $summary = Get-PlanSummary $plan
        Write-Host "Saved the $part destroy plan: $($summary.delete) to delete. Nothing has been changed yet."
        $planned++
        continue
    }

    if (-not (Test-Path $planPath)) {
        if ((Get-StateCount $part) -eq 0) { continue }
        throw "There is no saved destroy plan for the $part configuration. Run this script without -Apply first, and read the plan. Nothing more was changed."
    }

    $plan = Get-PlanJson -Part $part -PlanFile $planFile
    Assert-PlanForPinnedSubscription $plan
    try {
        Invoke-Terraform -Part $part -Command 'apply' -Arguments @($planFile)
    }
    catch {
        Write-CostWarning
        Write-Host "Destroying the $part configuration stopped part-way. What is left may be costing money. Make a new destroy plan and apply it:"
        Write-Host '  pwsh infra/deploy/teardown.ps1'
        Write-Host '  pwsh infra/deploy/teardown.ps1 -Apply'
        Write-Host '  pwsh infra/deploy/leftovers.ps1'
        throw
    }
    finally {
        Remove-Item $planPath -Force -ErrorAction SilentlyContinue
    }
    $planned++
    Write-Host "Destroyed the $part configuration."
}

Write-Host ''
if (-not $Apply) {
    if ($planned -gt 0) {
        Write-Host 'Read the plans above. To destroy exactly what they show: pwsh infra/deploy/teardown.ps1 -Apply'
    }
    else {
        Write-Host 'Nothing is deployed.'
    }
}
Write-Host 'Then check that nothing is left: pwsh infra/deploy/leftovers.ps1'
