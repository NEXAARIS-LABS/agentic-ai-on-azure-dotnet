#Requires -Version 7.2
<#
.SYNOPSIS
Removes the app registrations that setup.ps1 made, and their user-secrets.

.DESCRIPTION
Makes the same tenant check as setup.ps1, so it changes nothing outside the tenant in tenant.local.json. It deletes
only app registrations that carry the tag in apps.json and whose names start with its prefix. Deleting an app
registration deletes its service principal, secrets and role assignments too. Entra ID keeps deleted app
registrations for 30 days; -Purge removes them at once.

.EXAMPLE
pwsh infra/entra/teardown.ps1

.EXAMPLE
pwsh infra/entra/teardown.ps1 -Purge
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [switch] $Purge
)

. (Join-Path $PSScriptRoot 'Common.ps1')

Assert-AllowedTenant | Out-Null

$apps = @(Get-OurApps)
foreach ($app in $apps) {
    if ($PSCmdlet.ShouldProcess($app.displayName, 'Delete the app registration')) {
        Invoke-Graph -Method DELETE -Path "/applications/$($app.id)" | Out-Null
        if ($Purge) {
            Invoke-Graph -Method DELETE -Path "/directory/deletedItems/$($app.id)" | Out-Null
        }

        Write-Host "Deleted $($app.displayName)."
    }
}

if ($apps.Count -eq 0) {
    Write-Host 'No app registrations from setup.ps1 were found.'
}

if ($PSCmdlet.ShouldProcess("the AppHost's user-secrets", 'Remove the Entra ids and secrets')) {
    foreach ($key in Get-SecretKeys) {
        dotnet user-secrets remove $key --project $AppHost | Out-Null
    }

    Write-Host "Removed the Entra ids and secrets from the AppHost's user-secrets."
}
