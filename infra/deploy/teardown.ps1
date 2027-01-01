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

When Azure creates Application Insights it also adds an action group named "Application Insights Smart Detection" to
the resource group. Terraform didn't create it, so it isn't in the state or the plan, and the provider won't delete a
resource group that still holds anything. So -Apply deletes that one action group first, by its exact name, in the
workload's resource group only, and then destroys the workload. Without -Apply it only says whether the action group is
there. It prints the name only, never an id.

If a destroy stops part-way, the saved plan has already been deleted: run this script again without -Apply for a fresh
plan, then with -Apply.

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
Assert-DeployedRegion

$planFile = "$DeployProfile.destroy.tfplan"

# The action group Azure adds with Application Insights. Only an action group with exactly this name, in the workload's
# resource group, is ever deleted.
$smartDetection = 'Application Insights Smart Detection'

# Whether the workload's resource group holds that action group: $true, $false, or $null if the list can't be read.
function Test-SmartDetectionGroup([string] $ResourceGroup) {
    try {
        $groups = @(Invoke-Az -Arguments @('monitor', 'action-group', 'list', '--resource-group', $ResourceGroup))
    }
    catch {
        return $null
    }
    return @($groups | Where-Object { "$($_.name)" -ceq $smartDetection }).Count -gt 0
}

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
        if ($part -eq 'workload') {
            $found = Test-SmartDetectionGroup $resourceGroup
            if ($found) {
                Write-Host "The resource group also holds the action group `"$smartDetection`", which Azure adds with Application Insights. It isn't in the plan. -Apply deletes it, by that name, before the destroy."
            }
            elseif ($null -eq $found) {
                Write-Host "The resource group's action groups couldn't be listed, so whether it holds `"$smartDetection`" isn't known. -Apply tries again."
            }
        }
        $planned++
        continue
    }

    if (-not (Test-Path $planPath)) {
        if ((Get-StateCount $part) -eq 0) { continue }
        throw "There is no saved destroy plan for the $part configuration. Run this script without -Apply first, and read the plan. Nothing more was changed."
    }

    $plan = Get-PlanJson -Part $part -PlanFile $planFile
    Assert-PlanForPinnedSubscription $plan

    # A failure here doesn't stop the destroy: it still removes everything else, API Management included, and only the
    # resource group is left if the action group is still in it.
    if ($part -eq 'workload') {
        $found = Test-SmartDetectionGroup $resourceGroup
        if ($found) {
            try {
                Invoke-Az -Arguments @('monitor', 'action-group', 'delete', '--resource-group', $resourceGroup, '--name', $smartDetection) | Out-Null
                Write-Host "Deleted the action group `"$smartDetection`", which Azure adds with Application Insights."
            }
            catch {
                Write-Safe "The action group `"$smartDetection`" couldn't be deleted: $($_.Exception.Message) The destroy goes on, but may stop at the resource group."
            }
        }
        elseif ($null -eq $found) {
            Write-Host "The resource group's action groups couldn't be listed, so `"$smartDetection`" may still be in it. The destroy goes on, but may stop at the resource group."
        }
    }

    try {
        Invoke-Terraform -Part $part -Command 'apply' -Arguments @($planFile)
    }
    catch {
        Write-CostWarning
        Write-Host "Destroying the $part configuration stopped part-way. What is left may be costing money."
        Write-Host 'The saved plan has been deleted, so a fresh one is needed. Make it, read it, apply it, then check what is left:'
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
