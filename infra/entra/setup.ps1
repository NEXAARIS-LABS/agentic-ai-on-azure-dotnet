#Requires -Version 7.2
<#
.SYNOPSIS
Creates the app registrations for signing in with Entra ID, in your own tenant only.

.DESCRIPTION
Run it yourself, signed in to the Azure CLI. It stops unless the CLI's tenant is the one in tenant.local.json, which git
ignores. It creates the six app registrations in apps.json, their service principals, a client secret for each that
needs one (valid for 30 days), and the role assignments: the API may call the MCP server, the MCP server may read
through Data API builder, each test client has one chat role, and you have the documents and data role.

It writes the tenant id, the client ids and the secrets to the AppHost's user-secrets, never to a file in the repo,
and prints none of them. It creates no Azure resources. teardown.ps1 removes everything it made.

.EXAMPLE
pwsh infra/entra/setup.ps1
#>
[CmdletBinding(SupportsShouldProcess)]
param()

. (Join-Path $PSScriptRoot 'Common.ps1')

$tenant = Assert-AllowedTenant

if (@(Get-OurApps).Count -gt 0) {
    throw 'App registrations from an earlier run exist. Run teardown.ps1 first. Nothing was changed.'
}

if (-not $PSCmdlet.ShouldProcess('your tenant', 'Create six app registrations, their service principals, secrets and role assignments')) {
    return
}

$created = @{}
$secrets = @{}
$until = (Get-Date).ToUniversalTime().AddDays($Manifest.secretDays).ToString('o')

function New-AppRegistration($app) {
    $registration = Invoke-Graph -Method POST -Path '/applications' -Body @{
        displayName    = $app.displayName
        description    = $app.description
        signInAudience = 'AzureADMyOrg'
        tags           = @($Manifest.tag)
    }

    # Role and scope ids are generated here, so the manifest holds none.
    $roles = @(foreach ($role in @($app.PSObject.Properties['roles']?.Value | Where-Object { $_ })) {
            @{
                id                 = [guid]::NewGuid().ToString()
                value              = $role.value
                displayName        = $role.displayName
                description        = $role.description
                allowedMemberTypes = @($role.allowedMemberTypes)
                isEnabled          = $true
            }
        })
    $scopes = @(foreach ($scope in @($app.PSObject.Properties['scopes']?.Value | Where-Object { $_ })) {
            @{
                id                      = [guid]::NewGuid().ToString()
                value                   = $scope.value
                type                    = 'User'
                isEnabled               = $true
                adminConsentDisplayName = $scope.adminConsentDisplayName
                adminConsentDescription = $scope.adminConsentDescription
                userConsentDisplayName  = $scope.userConsentDisplayName
                userConsentDescription  = $scope.userConsentDescription
            }
        })

    # Version 2 access tokens, whose audience is the client id, as the services check it.
    $patch = @{ api = @{ requestedAccessTokenVersion = 2; oauth2PermissionScopes = $scopes }; appRoles = $roles }
    if ($app.PSObject.Properties['identifierUri']?.Value) { $patch.identifierUris = @("api://$($registration.appId)") }
    if ($app.PSObject.Properties['redirectUris']) {
        $patch.web = @{ redirectUris = @($app.redirectUris); logoutUrl = $app.logoutUrl }
    }

    if ($app.PSObject.Properties['delegated']) {
        $patch.requiredResourceAccess = @(foreach ($grant in $app.delegated) {
                $resource = $created[$grant.app]
                @{
                    resourceAppId  = $resource.AppId
                    resourceAccess = @(@{ id = $resource.Scopes[$grant.scope]; type = 'Scope' })
                }
            })
    }

    Invoke-Graph -Method PATCH -Path "/applications/$($registration.id)" -Body $patch -AfterCreate | Out-Null
    $principal = Invoke-Graph -Method POST -Path '/servicePrincipals' -AfterCreate -Body @{ appId = $registration.appId; tags = @($Manifest.tag) }

    $secret = $null
    if ($app.secret) {
        $password = Invoke-Graph -Method POST -Path "/applications/$($registration.id)/addPassword" -AfterCreate -Body @{
            passwordCredential = @{ displayName = 'local development'; endDateTime = $until }
        }
        $secret = $password.secretText
    }

    $roleIds = @{}
    foreach ($role in $roles) { $roleIds[$role.value] = $role.id }
    $scopeIds = @{}
    foreach ($scope in $scopes) { $scopeIds[$scope.value] = $scope.id }
    Write-Host "Created $($app.displayName)."
    return [pscustomobject]@{
        AppId       = $registration.appId
        PrincipalId = $principal.id
        Roles       = $roleIds
        Scopes      = $scopeIds
        Secret      = $secret
    }
}

try {
    # The resource apps first, so that the web app can ask for the API's scope.
    foreach ($app in $Manifest.apps) {
        $created[$app.key] = New-AppRegistration $app
    }

    $me = az ad signed-in-user show --query id --output tsv 2>$null
    foreach ($assignment in $Manifest.assignments) {
        $resource = $created[$assignment.resource]
        $principalId = if ($assignment.principal -eq 'signed-in-user') { $me } else { $created[$assignment.principal].PrincipalId }
        if (-not $principalId) {
            Write-Warning "Skipped giving $($assignment.role) to $($assignment.principal): the signed-in user wasn't found."
            continue
        }

        Invoke-Graph -Method POST -Path "/servicePrincipals/$($resource.PrincipalId)/appRoleAssignedTo" -AfterCreate -Body @{
            principalId = $principalId
            resourceId  = $resource.PrincipalId
            appRoleId   = $resource.Roles[$assignment.role]
        } | Out-Null
        Write-Host "Gave $($assignment.role) on $($assignment.resource) to $($assignment.principal)."
    }

    $secrets['Parameters:entra-tenant-id'] = $tenant
    foreach ($service in 'web', 'api', 'mcp', 'dab') {
        $secrets["Parameters:entra-$service-client-id"] = $created[$service].AppId
    }

    foreach ($service in 'web', 'api', 'mcp') {
        $secrets["Parameters:entra-$service-client-secret"] = $created[$service].Secret
    }

    $secrets['EntraTests:DocumentsAndData:ClientId'] = $created['test-documents-and-data'].AppId
    $secrets['EntraTests:DocumentsAndData:ClientSecret'] = $created['test-documents-and-data'].Secret
    $secrets['EntraTests:DocumentsOnly:ClientId'] = $created['test-documents-only'].AppId
    $secrets['EntraTests:DocumentsOnly:ClientSecret'] = $created['test-documents-only'].Secret
    Set-AppHostSecrets $secrets
}
catch {
    Write-Warning "Setup stopped part way: $($_.Exception.Message) Run teardown.ps1 to remove what was made."
    throw
}

Write-Host ''
Write-Host "Done. The ids and secrets are in the AppHost's user-secrets. The secrets expire in $($Manifest.secretDays) days; run teardown.ps1 then setup.ps1 to renew them."
Write-Host 'Role changes can take a few minutes to reach new tokens.'
Write-Host 'To sign in with Entra ID: dotnet run --project src/AppHost -- --Auth:Mode=Entra, then open https://localhost:5301.'
