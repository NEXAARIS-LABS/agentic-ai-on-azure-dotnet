#Requires -Version 7.2
# The Entra ID changes that the app deployed to Azure needs, for setup.ps1 -Azure and teardown.ps1 -Azure. They change
# only the app registrations that setup.ps1 made, and print no id, address or secret. What they add is listed under
# "azure" in apps.json:
# - the web app's sign-in addresses in Azure, as redirect URIs;
# - a federated credential that lets the web app's managed identity sign it in, so it needs no client secret;
# - the app roles of decision 21 for the API's and the MCP server's managed identities, in place of their secrets.

. (Join-Path $PSScriptRoot '../deploy/Guard.ps1')

# Every Entra app registration in the public cloud trusts a managed identity through this audience.
$script:TokenExchangeAudience = 'api://AzureADTokenExchange'
$script:GuidPattern = '^[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}$'

# The app registrations the deployment uses, by key. Stops if one is missing, unless -AllowMissing, which leaves it out.
function Get-AzureApps([switch] $AllowMissing) {
    $ours = @(Get-OurApps)
    $apps = @{}
    foreach ($key in 'web', 'api', 'mcp', 'dab') {
        $name = @($script:Manifest.apps | Where-Object key -eq $key)[0].displayName
        $match = @($ours | Where-Object displayName -eq $name)
        if ($match.Count -eq 1) {
            $apps[$key] = $match[0]
        }
        elseif (-not $AllowMissing) {
            throw "The app registration $name wasn't found, or was found more than once. Run teardown.ps1, then setup.ps1, and deploy again with the new client ids. Nothing was changed."
        }
    }

    return $apps
}

# What the deployment needs from Terraform's state: the web app's address, the managed identities' object ids, and the
# client ids it was deployed with. Read at run time and never written down.
function Get-AzureDeployment {
    Assert-Terraform
    # Reading the state changes nothing in Azure, so the checks for a deploy aren't needed: only the pinned tenant and
    # subscription.
    Assert-AllowedSubscription -Cleanup
    Initialize-Terraform -Part 'workload' -DeployProfile 'demo'
    $outputs = Get-WorkloadOutput
    foreach ($name in 'addresses', 'identity_principal_ids', 'entra_client_ids') {
        if (-not $outputs.PSObject.Properties[$name]) {
            throw 'The workload has not been deployed, or not with this version of the Terraform. Deploy it first: pwsh infra/deploy/deploy.ps1, then -Apply. Nothing was changed.'
        }
    }

    $web = "$($outputs.addresses.value.web)"
    if ($web -notmatch '^https://[a-z0-9.-]+$') {
        throw "The web app's address in the Terraform state isn't an https address. Nothing was changed."
    }

    $principals = @{}
    foreach ($identity in @($script:Manifest.azure.federatedCredential.identity) + @($script:Manifest.azure.assignments.identity)) {
        $property = $outputs.identity_principal_ids.value.PSObject.Properties[$identity]
        $id = if ($property) { "$($property.Value)" } else { '' }
        if ($id -notmatch $script:GuidPattern) {
            throw "The Terraform state has no object id for the $identity managed identity. Nothing was changed."
        }
        $principals[$identity] = $id
    }

    return [pscustomobject]@{
        Web        = $web
        Principals = $principals
        ClientIds  = $outputs.entra_client_ids.value
    }
}

# Stops if the deployment was made with other app registrations' client ids, such as after setup.ps1 ran again: the
# apps would then ask Entra ID for registrations that don't exist, and nothing changed here would help.
function Assert-SameRegistrations([hashtable] $Apps, $ClientIds) {
    foreach ($key in $Apps.Keys) {
        $property = $ClientIds.PSObject.Properties[$key]
        $deployed = if ($property) { "$($property.Value)" } else { '' }
        if (-not [string]::Equals($deployed, "$($Apps[$key].appId)", [StringComparison]::OrdinalIgnoreCase)) {
            throw "The deployment uses another client id for $($Apps[$key].displayName) than the app registration in your tenant has, so setup.ps1 has probably run again since. Set TF_VAR_entra_client_ids from the AppHost's user-secrets and deploy again. Nothing was changed."
        }
    }
}

# The redirect URIs for the web app at its deployed address.
function Get-AzureSignInUris([string] $WebAddress) {
    foreach ($path in $script:Manifest.azure.signInPaths) { "$WebAddress$path" }
}

# Whether a redirect URI is one that setup.ps1 -Azure adds: a sign-in path at a Container Apps address.
function Test-AzureSignInUri([string] $Uri) {
    if ($Uri -notmatch '^https://[a-z0-9.-]+\.azurecontainerapps\.io(/.*)$') { return $false }
    return @($script:Manifest.azure.signInPaths) -contains $Matches[1]
}

# The web app registration's web settings, read back and sent whole with new redirect URIs, so a PATCH leaves the
# logout address and the rest as they were. redirectUriSettings is left out: Graph derives it from redirectUris.
function Set-RedirectUris($App, $Current, [string[]] $Uris) {
    $web = [ordered]@{}
    foreach ($property in $Current.PSObject.Properties) {
        if ($property.Name -ne 'redirectUriSettings') { $web[$property.Name] = $property.Value }
    }
    $web['redirectUris'] = @($Uris)
    Invoke-Graph -Method PATCH -Path "/applications/$($App.id)" -Body @{ web = $web } | Out-Null
}

function Get-WebSettings($App) {
    $registration = Invoke-Graph -Method GET -Path "/applications/$($App.id)?`$select=web"
    $web = $registration.PSObject.Properties['web']
    if ($web -and $web.Value) { return $web.Value }
    return [pscustomobject]@{ redirectUris = @() }
}

function Get-RedirectUris($Web) {
    $uris = $Web.PSObject.Properties['redirectUris']
    if ($uris -and $uris.Value) { return @($uris.Value) }
    return @()
}

# The service principal of an app registration, with its app roles.
function Get-ResourcePrincipal($App) {
    return Invoke-Graph -Method GET -Path "/servicePrincipals(appId='$($App.appId)')"
}

function Get-AppRoleId($Principal, [string] $Role, [string] $AppName) {
    $match = @($Principal.appRoles | Where-Object value -eq $Role)
    if ($match.Count -ne 1) {
        throw "$AppName has no app role $Role. Run teardown.ps1, then setup.ps1, and deploy again with the new client ids."
    }
    return "$($match[0].id)"
}

function Add-AzureSignIn {
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(Mandatory)] $Deployment)

    $apps = Get-AzureApps
    Assert-SameRegistrations -Apps $apps -ClientIds $Deployment.ClientIds
    $azure = $script:Manifest.azure

    # The web app's sign-in addresses, added beside the local ones.
    $web = $apps['web']
    $settings = Get-WebSettings $web
    $existing = @(Get-RedirectUris $settings)
    $missing = @(Get-AzureSignInUris $Deployment.Web | Where-Object { $existing -notcontains $_ })
    if ($missing.Count -eq 0) {
        Write-Host "$($web.displayName) already has the deployed sign-in addresses."
    }
    elseif ($PSCmdlet.ShouldProcess($web.displayName, 'Add the deployed sign-in and sign-out addresses as redirect URIs')) {
        Set-RedirectUris -App $web -Current $settings -Uris (@($existing) + $missing)
        Write-Host "Added the deployed sign-in and sign-out addresses to $($web.displayName)."
    }

    # The federated credential. A redeploy gives the managed identity a new object id, so one with the same name but
    # another subject is replaced: its name can't change, and Graph allows only one with each name.
    $credential = $azure.federatedCredential
    $app = $apps[$credential.app]
    $wanted = [ordered]@{
        name        = $credential.name
        issuer      = "https://login.microsoftonline.com/$($script:AllowedTenant)/v2.0"
        subject     = $Deployment.Principals[$credential.identity]
        audiences   = @($script:TokenExchangeAudience)
        description = "Lets the $($credential.identity) app's managed identity in Azure sign in as this app, in place of a client secret."
    }
    $found = @(Get-GraphList "/applications/$($app.id)/federatedIdentityCredentials" | Where-Object name -eq $credential.name)
    $same = $found.Count -eq 1 -and $found[0].issuer -eq $wanted.issuer -and $found[0].subject -eq $wanted.subject -and
    @($found[0].audiences).Count -eq 1 -and @($found[0].audiences)[0] -eq $script:TokenExchangeAudience
    if ($same) {
        Write-Host "$($app.displayName) already trusts the $($credential.identity) managed identity."
    }
    elseif ($PSCmdlet.ShouldProcess($app.displayName, "Add a federated credential for the $($credential.identity) managed identity")) {
        if ($found.Count -gt 0) {
            Invoke-Graph -Method DELETE -Path "/applications/$($app.id)/federatedIdentityCredentials/$($credential.name)" | Out-Null
            Write-Host "Removed the federated credential for an earlier deployment from $($app.displayName)."
        }
        Invoke-Graph -Method POST -Path "/applications/$($app.id)/federatedIdentityCredentials" -Body $wanted | Out-Null
        Write-Host "$($app.displayName) now trusts the $($credential.identity) managed identity, so it signs in without a secret."
    }

    # The app roles that let each service call the next one.
    foreach ($assignment in $azure.assignments) {
        $resourceApp = $apps[$assignment.resource]
        $resource = Get-ResourcePrincipal $resourceApp
        $roleId = Get-AppRoleId -Principal $resource -Role $assignment.role -AppName $resourceApp.displayName
        $principalId = $Deployment.Principals[$assignment.identity]
        $held = @(Get-GraphList "/servicePrincipals/$($resource.id)/appRoleAssignedTo" |
                Where-Object { $_.principalId -eq $principalId -and $_.appRoleId -eq $roleId })
        if ($held.Count -gt 0) {
            Write-Host "The $($assignment.identity) managed identity already has $($assignment.role) on $($resourceApp.displayName)."
        }
        elseif ($PSCmdlet.ShouldProcess($resourceApp.displayName, "Give $($assignment.role) to the $($assignment.identity) managed identity")) {
            Invoke-Graph -Method POST -Path "/servicePrincipals/$($resource.id)/appRoleAssignedTo" -AfterCreate -Body @{
                principalId = $principalId
                resourceId  = $resource.id
                appRoleId   = $roleId
            } | Out-Null
            Write-Host "Gave $($assignment.role) on $($resourceApp.displayName) to the $($assignment.identity) managed identity."
        }
    }
}

# Removes what Add-AzureSignIn added, and nothing else, without Terraform: it works whether or not the deployment
# still exists. The local redirect URIs, the client secrets and the local role assignments stay.
function Remove-AzureSignIn {
    [CmdletBinding(SupportsShouldProcess)]
    param()

    $apps = Get-AzureApps -AllowMissing
    $azure = $script:Manifest.azure

    if ($apps.ContainsKey('web')) {
        $web = $apps['web']
        $settings = Get-WebSettings $web
        $existing = @(Get-RedirectUris $settings)
        $kept = @($existing | Where-Object { -not (Test-AzureSignInUri $_) })
        if ($kept.Count -eq $existing.Count) {
            Write-Host "$($web.displayName) has no deployed sign-in addresses."
        }
        elseif ($PSCmdlet.ShouldProcess($web.displayName, 'Remove the deployed sign-in and sign-out addresses')) {
            Set-RedirectUris -App $web -Current $settings -Uris $kept
            Write-Host "Removed the deployed sign-in and sign-out addresses from $($web.displayName)."
        }
    }

    $credential = $azure.federatedCredential
    if ($apps.ContainsKey($credential.app)) {
        $app = $apps[$credential.app]
        $found = @(Get-GraphList "/applications/$($app.id)/federatedIdentityCredentials" | Where-Object name -eq $credential.name)
        if ($found.Count -eq 0) {
            Write-Host "$($app.displayName) has no federated credential for Azure."
        }
        elseif ($PSCmdlet.ShouldProcess($app.displayName, "Remove the federated credential for the $($credential.identity) managed identity")) {
            Invoke-Graph -Method DELETE -Path "/applications/$($app.id)/federatedIdentityCredentials/$($credential.name)" | Out-Null
            Write-Host "Removed the federated credential from $($app.displayName)."
        }
    }

    # Only assignments of the listed roles to this workload's managed identities, known by their names. The roles held
    # by the local app registrations and the test clients stay.
    foreach ($assignment in $azure.assignments) {
        if (-not $apps.ContainsKey($assignment.resource)) { continue }
        $resourceApp = $apps[$assignment.resource]
        $resource = Get-ResourcePrincipal $resourceApp
        $roleId = Get-AppRoleId -Principal $resource -Role $assignment.role -AppName $resourceApp.displayName
        $deployed = @(Get-GraphList "/servicePrincipals/$($resource.id)/appRoleAssignedTo" | Where-Object {
                $_.appRoleId -eq $roleId -and $_.principalType -eq 'ServicePrincipal' -and
                "$($_.principalDisplayName)".StartsWith($azure.identityPrefix, [StringComparison]::Ordinal)
            })
        if ($deployed.Count -eq 0) {
            Write-Host "No managed identity has $($assignment.role) on $($resourceApp.displayName)."
            continue
        }

        foreach ($held in $deployed) {
            if ($PSCmdlet.ShouldProcess($resourceApp.displayName, "Remove $($assignment.role) from a managed identity")) {
                Invoke-Graph -Method DELETE -Path "/servicePrincipals/$($resource.id)/appRoleAssignedTo/$($held.id)" | Out-Null
                Write-Host "Removed $($assignment.role) on $($resourceApp.displayName) from a managed identity."
            }
        }
    }

    if ($apps.Count -eq 0) {
        Write-Host 'No app registrations from setup.ps1 were found.'
    }
}
