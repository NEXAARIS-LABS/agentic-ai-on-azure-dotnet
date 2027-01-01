#Requires -Version 7.2
<#
.SYNOPSIS
Plans, then applies, the demo profile in the one subscription named in infra/entra/tenant.local.json.

.DESCRIPTION
COST: API Management Basic v2 costs about GBP 3.76 a day (GBP 0.157 an hour) in UK South for as long as it exists, with
or without traffic, and more in some regions. The cost warning gives the price in the region in tenant.local.json, read
from Azure's public price list. Tear down after each session with teardown.ps1.

Every resource goes to the region named as location in tenant.local.json, uksouth if it names none. It stops if the
workload is already deployed in another region.

Without -Apply it makes a plan, saves it and shows it, changes nothing, and ends with "Plan finished". With -Apply it
applies exactly that saved plan, and nothing else, after checking that it was made for the pinned subscription. Only
an apply starts and ends with the cost warning, and ends with "Deploy finished" and the teardown commands.

Before Terraform runs, it stops if the Azure CLI's tenant or default subscription differs from tenant.local.json, if
the file has no subscriptionId, or if the subscription isn't a Visual Studio Enterprise one. It never switches the
default subscription. It gives Terraform the subscription explicitly (ARM_SUBSCRIPTION_ID and the subscription_id
variable). Ids, domains, user names and resource names are hidden in everything it prints.

Deploy the workload first, then its policy, which is assigned to the workload's resource group.

The secure profile is validated in CI but not deployed: it needs a virtual network and private endpoints, which
this repository documents but doesn't run.

.EXAMPLE
pwsh infra/deploy/deploy.ps1

.EXAMPLE
pwsh infra/deploy/deploy.ps1 -Apply

.EXAMPLE
pwsh infra/deploy/deploy.ps1 -Part policy -Apply
#>
[CmdletBinding()]
param(
    # The workload, or the policy assigned to its resource group.
    [ValidateSet('workload', 'policy')]
    [string] $Part = 'workload',

    [ValidateSet('demo', 'secure')]
    [Alias('Profile')]
    [string] $DeployProfile = 'demo',

    # Apply the plan saved by the last run without -Apply.
    [switch] $Apply
)

. (Join-Path $PSScriptRoot 'Guard.ps1')

# Only an apply creates anything, so only an apply starts with the cost.
if ($Apply) { Write-CostWarning }

if ($DeployProfile -eq 'secure') {
    throw 'The secure profile is validate-only: it needs a virtual network and private endpoints that this repository documents but does not deploy. Nothing was changed.'
}

Assert-Terraform
Assert-AllowedSubscription
Assert-DeployedRegion

# Checked before anything is planned or created: Azure would refuse the second free resource part-way through an apply.
if ($Part -eq 'workload') {
    $conflicts = @(Get-FreeTierConflicts)
    if ($conflicts.Count -gt 0) {
        throw "This subscription already uses a free tier that the demo profile needs, and each allows only one per subscription. Delete that resource or deploy elsewhere.`n- $($conflicts -join "`n- ")`nNothing was changed."
    }
}

$planFile = "$DeployProfile.tfplan"
$planPath = Join-Path (Get-TerraformFolder $Part) $planFile

if ($Part -eq 'policy') {
    # The policy is assigned to the workload's resource group, so the workload must exist.
    Initialize-Terraform -Part 'workload' -DeployProfile $DeployProfile
    $outputs = Get-WorkloadOutput
    if (-not $outputs.PSObject.Properties['resource_group_name']) {
        throw 'The workload has not been deployed yet. Deploy it first: pwsh infra/deploy/deploy.ps1, then -Apply. Nothing was changed.'
    }
    $resourceGroup = "$($outputs.resource_group_name.value)"
}

Initialize-Terraform -Part $Part -DeployProfile $DeployProfile

if (-not $Apply) {
    $arguments = @("-out=$planFile")
    if ($Part -eq 'workload') { $arguments += "-var-file=profiles/$DeployProfile.tfvars" }
    else { $arguments += @('-var', "resource_group_name=$resourceGroup") }
    Invoke-Terraform -Part $Part -Command 'plan' -Arguments $arguments

    $plan = Get-PlanJson -Part $Part -PlanFile $planFile
    Assert-PlanForPinnedSubscription $plan
    $summary = Get-PlanSummary $plan
    Write-Host ''
    Write-Host "Saved the plan: $($summary.create) to create, $($summary.update) to change, $($summary.replace) to replace, $($summary.delete) to delete. Nothing has been changed yet."
    $applyCommand = if ($Part -eq 'policy') { 'pwsh infra/deploy/deploy.ps1 -Part policy -Apply' } else { 'pwsh infra/deploy/deploy.ps1 -Apply' }
    Write-Host "Read the plan above. To apply exactly this plan: $applyCommand"
    if ($Part -eq 'workload') {
        $hourly = Get-ApiManagementHourlyPrice
        if ($null -ne $hourly) {
            Write-Host ([string]::Format([Globalization.CultureInfo]::InvariantCulture, "Applying it creates API Management, which costs about $([char]0xA3){0:0.000} an hour in {1} until the teardown.", $hourly, $script:Location))
        }
        else {
            Write-Host 'Applying it creates API Management, which is billed by the hour until the teardown. Its price could not be read from Azure''s price list just now.'
        }
    }
}
else {
    if (-not (Test-Path $planPath)) {
        throw 'There is no saved plan to apply. Run this script without -Apply first, and read the plan. Nothing was changed.'
    }

    $plan = Get-PlanJson -Part $Part -PlanFile $planFile
    Assert-PlanForPinnedSubscription $plan
    if ($plan.PSObject.Properties['errored'] -and $plan.errored) {
        throw 'The saved plan is incomplete, because planning failed. Make a new plan. Nothing was changed.'
    }

    try {
        Invoke-Terraform -Part $Part -Command 'apply' -Arguments @($planFile)
    }
    catch {
        # Some resources may exist now and be costing money, so the way out comes before the error.
        Write-Host 'The apply stopped part-way. What it created is in the Terraform state, and may be costing money.'
        Write-SessionEnd stopped
        throw
    }
    finally {
        # Terraform refuses to apply a saved plan twice, whether or not it succeeded, so the file is of no further use.
        Remove-Item $planPath -Force -ErrorAction SilentlyContinue
    }

    Write-Host ''
    if ($Part -eq 'workload') {
        Write-Host 'Applied. Next, the policy: pwsh infra/deploy/deploy.ps1 -Part policy, then -Part policy -Apply.'
    }
    else {
        Write-Host 'Applied.'
    }
}

Write-SessionEnd $(if ($Apply) { 'finished' } else { 'planned' })
