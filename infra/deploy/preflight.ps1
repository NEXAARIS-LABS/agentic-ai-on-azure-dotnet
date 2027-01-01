#Requires -Version 7.2
<#
.SYNOPSIS
Checks, without changing anything, that the subscription named in infra/entra/tenant.local.json can take the demo
profile, and prints PASS, WARN, FAIL or INFO for each check.

.DESCRIPTION
It reads only. It checks:
- the tools the session needs, each with the version found and the version needed: Terraform, the Azure CLI, the
  .NET SDK and Git. Not Docker, which the session doesn't need;
- the same tenant and subscription guard as deploy.ps1, which also checks that the subscription is a
  Visual Studio one (its offer) with its spending limit on;
- that you are an Owner of it, which creating role assignments and the policy definition needs;
- that the region named as location in tenant.local.json (uksouth if it names none) is one the subscription can use,
  and that Azure SQL lets this subscription create a server there: Microsoft.Sql/locations/<region>/capabilities must
  say Available. Otherwise it prints Azure's reason and names the regions from a short list where it is Available,
  and whether both models are offered there as Global Standard;
- that each resource provider is registered and offers its resource type in that region;
- that the region offers the Content Safety, Document Intelligence and Foundry SKUs the demo profile uses;
- that the subscription's one free Cosmos DB account, free AI Search service and Document Intelligence F0 account
  aren't already used elsewhere, and that a free SQL database is still available;
- that the chat and embedding models are offered as Global Standard in that region, with enough quota left;
- that nothing from an earlier session is still deployed, in that region or another, or soft-deleted under a name the
  deploy needs.

Some things only a deploy can show, such as whether AI Search has free capacity in the region at that moment, or
whether Cosmos DB and Container Apps have room for this subscription there.

Each tool check may take -TimeoutSeconds, and each Azure CLI call -AzureTimeoutSeconds. A tool that doesn't answer
in time is stopped and its check fails with the likely cause and what to do. An Azure CLI call that doesn't answer
stops the checks that are left, because each would wait as long again.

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
    [int] $EmbeddingCapacity = 50,

    # How long each tool may take to print its version, which it does from the computer alone.
    [ValidateRange(1, 300)] [int] $TimeoutSeconds = 10,

    # How long each Azure CLI call may take. They go over the network, and some, such as listing role assignments with
    # the groups, take several seconds when nothing is wrong.
    [ValidateRange(1, 600)] [int] $AzureTimeoutSeconds = 30
)

. (Join-Path $PSScriptRoot 'Guard.ps1')
$script:AzTimeoutSeconds = $AzureTimeoutSeconds
$late = "didn't answer within $TimeoutSeconds seconds"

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

# Regions tried when Azure SQL refuses the one in tenant.local.json: Europe first, then a few elsewhere. The check reads
# each one; nothing here says that a server can be created there, or that the models are offered.
$script:CandidateRegions = @(
    'uksouth', 'ukwest', 'northeurope', 'westeurope', 'swedencentral', 'francecentral', 'germanywestcentral',
    'switzerlandnorth', 'norwayeast', 'polandcentral', 'italynorth', 'spaincentral', 'eastus2', 'westus3',
    'canadacentral', 'centralindia', 'australiaeast', 'japaneast'
)

# The SKUs the demo profile deploys, as infra/terraform/profiles/demo.tfvars and the foundry module set them.
$script:AccountSkus = @(
    @{ Name = 'Content Safety'; Kind = 'ContentSafety'; Sku = 'S0' },
    @{ Name = 'Document Intelligence'; Kind = 'FormRecognizer'; Sku = 'F0' },
    @{ Name = 'Foundry'; Kind = 'AIServices'; Sku = 'S0' }
)

# Whether this subscription may create an Azure SQL server in a region, from the capabilities API: Status is Available,
# Visible or another value Azure gives, with its reason, or $null if the answer couldn't be read.
function Get-SqlCapability([string] $Region) {
    $answer = Invoke-ArmGet -Path "/providers/Microsoft.Sql/locations/$Region/capabilities" -ApiVersion '2023-08-01' -AllowFailure
    if (-not $answer -or -not $answer.PSObject.Properties['status']) { return [pscustomobject]@{ Status = $null; Reason = '' } }
    $reason = if ($answer.PSObject.Properties['reason'] -and $answer.reason) { "$($answer.reason)".Trim() } else { '' }
    return [pscustomobject]@{ Status = "$($answer.status)"; Reason = $reason }
}

# The length of the demo profile's Cosmos DB account name in a region, the longest name with the region in it, as the
# naming module builds it. Cosmos DB allows 44 characters, and the module's check refuses a longer one at plan time.
$script:CosmosNameLimit = 44
function Get-CosmosNameLength([string] $Region) { "cosmos-$($script:Workload)-demo-$Region-001-0000".Length }

# Whether both models are offered as Global Standard in a region, or $null if the list couldn't be read.
function Test-ModelsOffered([string] $Region) {
    $offered = Invoke-Az -AllowFailure -Arguments @('cognitiveservices', 'model', 'list', '--location', $Region)
    if ($null -eq $offered) { return $null }
    foreach ($name in $ChatModel, $EmbeddingModel) {
        $found = @($offered | Where-Object { "$($_.model.name)" -eq $name -and @($_.model.skus | Where-Object { "$($_.name)" -eq 'GlobalStandard' }).Count -gt 0 })
        if ($found.Count -eq 0) { return $false }
    }
    return $true
}

# What a tool prints, within the time limit: Found = $false if it isn't installed, Late = $true if it didn't answer in
# time and was stopped.
function Invoke-Tool([string] $Tool, [string[]] $Arguments) {
    $run = Invoke-WithTimeLimit $Tool $Arguments -Seconds $TimeoutSeconds
    [pscustomobject]@{ Found = $run.Found; Late = $run.TimedOut; Lines = @($run.Lines) }
}

# PASS or FAIL for one tool, with the version found and the version needed. $Stuck says what to do if it didn't answer.
function Write-ToolCheck([string] $Name, $Run, [version] $Found, [version] $Needed, [string] $Fix, [string] $Stuck) {
    if ($Run.Late) { Write-Check FAIL $Name $Stuck; return }
    if (-not $Run.Found) { Write-Check FAIL $Name "not found; $Needed or later is needed. $Fix"; return }
    if ($null -eq $Found) { Write-Check FAIL $Name "its version could not be read; $Needed or later is needed"; return }
    if ($Found -ge $Needed) { Write-Check PASS $Name "$Found ($Needed or later needed)" }
    else { Write-Check FAIL $Name "$Found found; $Needed or later is needed. $Fix" }
}

function ConvertTo-Version([string] $Text) {
    $parsed = $null
    if ([version]::TryParse($Text, [ref]$parsed)) { return $parsed }
    return $null
}

Write-Host 'Tools'
$terraform = Get-Command terraform -ErrorAction SilentlyContinue
if (-not $terraform) {
    Write-Check FAIL 'Terraform' 'not found; 1.17 or later 1.x is needed. winget install Hashicorp.Terraform'
}
else {
    $run = Invoke-WithTimeLimit terraform @('version', '-json') -Seconds $TimeoutSeconds
    $version = if (-not $run.TimedOut) { try { (($run.Lines -join "`n") | ConvertFrom-Json).terraform_version } catch { $null } }
    $parsed = $null
    if ($run.TimedOut) {
        # terraform version also asks the internet whether a newer Terraform exists.
        Write-Check FAIL 'Terraform' "terraform version $late. It also asks the internet whether there is a newer Terraform, so a slow or blocked network can hold it: set CHECKPOINT_DISABLE=1 and run this again, and reinstall Terraform if it still hangs"
    }
    elseif ([version]::TryParse("$version", [ref]$parsed) -and $parsed.Major -eq 1 -and $parsed.Minor -ge 17) { Write-Check PASS 'Terraform' "$version (1.17 or later 1.x needed)" }
    else { Write-Check FAIL 'Terraform' "$version found; 1.17 or later 1.x is needed" }
}

# The version the Entra ID scripts were run with against a real tenant. Nothing older has been tried.
$az = Invoke-Tool az @('version', '--output', 'json')
$azVersion = if ($az.Found) { try { ConvertTo-Version (($az.Lines -join "`n") | ConvertFrom-Json).'azure-cli' } catch { $null } }
Write-ToolCheck 'Azure CLI' $az $azVersion ([version]'2.85.0') 'Update it with az upgrade, or install it: https://learn.microsoft.com/cli/azure/install-azure-cli' "az version $late. A first run after an update can hold it: run az version in a terminal to see what it waits for, and reinstall the Azure CLI if it hangs there too"

# global.json names the SDK, and its rollForward allows a later SDK of the same major and minor version, not a newer
# major one. dotnet user-secrets needs it: the variables (runbook step 6) and verify.ps1 read the AppHost's secrets.
$wanted = [version]((Get-Content (Join-Path $script:DeployRoot 'global.json') -Raw | ConvertFrom-Json).sdk.version)
$dotnet = Invoke-Tool dotnet @('--list-sdks')
$sdks = @($dotnet.Lines | ForEach-Object { ($_ -split ' ')[0] } | Where-Object { $_ -match '^\d+\.\d+\.\d+$' } | ForEach-Object { [version]$_ } | Sort-Object -Descending)
$usable = @($sdks | Where-Object { $_.Major -eq $wanted.Major -and $_.Minor -eq $wanted.Minor -and $_ -ge $wanted })
$sdkNeeded = "$wanted or a later $($wanted.Major).$($wanted.Minor) SDK is needed, as global.json asks"
if ($dotnet.Late) { Write-Check FAIL '.NET SDK' "dotnet --list-sdks $late. A first-run step or a broken install can hold it: run it in a terminal to see what it waits for, and reinstall the .NET $($wanted.Major) SDK if it hangs there too" }
elseif (-not $dotnet.Found) { Write-Check FAIL '.NET SDK' "not found; $sdkNeeded. Install the .NET $($wanted.Major) SDK" }
elseif ($usable.Count -gt 0) { Write-Check PASS '.NET SDK' "$($usable[0]) ($($sdkNeeded -replace ' is needed', ' needed'))" }
elseif ($sdks.Count -eq 0) { Write-Check FAIL '.NET SDK' "no SDK found; $sdkNeeded. Install the .NET $($wanted.Major) SDK" }
else { Write-Check FAIL '.NET SDK' "$($sdks -join ', ') found; $sdkNeeded. Install the .NET $($wanted.Major) SDK" }

# The session uses Git only for git pull and git check-ignore, which every Git 2 has.
$git = Invoke-Tool git @('--version')
$gitVersion = if (($git.Lines -join ' ') -match 'git version (\d+\.\d+(?:\.\d+)?)') { ConvertTo-Version $Matches[1] }
Write-ToolCheck 'Git' $git $gitVersion ([version]'2.0') 'Install or update it: https://git-scm.com/downloads' "git --version $late. Run it in a terminal to see what it waits for, and reinstall Git if it hangs there too"

Write-Check INFO 'Docker' 'not checked: the session doesn''t need it. Terraform and these scripts run without it, and GitHub Actions builds the images'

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

# From here on, an Azure CLI call that doesn't answer in time stops the checks: each one left would wait as long again.
trap [TimeoutException] {
    Write-Check FAIL 'Azure CLI' $_.Exception.Message
    Write-Host ''
    Write-Host 'The other Azure checks were skipped, because each would wait as long again.'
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
Write-Host "Region: $($script:Location)"
# The regions the subscription can use, with the names the resource providers give them, such as "UK South".
$regions = Invoke-ArmGet -Path '/locations' -ApiVersion '2022-12-01' -AllowFailure
$region = if ($regions -and $regions.PSObject.Properties['value']) { @($regions.value | Where-Object { "$($_.name)" -eq $script:Location }) | Select-Object -First 1 } else { $null }
$displayName = $null
if (-not $regions) {
    Write-Check FAIL 'Region' "the subscription's regions could not be read, so whether $($script:Location) is one of them is unknown"
}
elseif (-not $region) {
    Write-Check FAIL 'Region' "$($script:Location) isn't a region this subscription can use. Set location in tenant.local.json to one that is: az account list-locations --query `"[].name`" --output tsv"
}
else {
    $displayName = "$($region.displayName)"
    Write-Check PASS 'Region' "$($script:Location) ($displayName), from location in tenant.local.json"
}
$cosmosLength = Get-CosmosNameLength $script:Location
if ($cosmosLength -gt $script:CosmosNameLimit) {
    $longest = $script:CosmosNameLimit - ($cosmosLength - $script:Location.Length)
    Write-Check FAIL 'Names' "the Cosmos DB account's name would have $cosmosLength characters in $($script:Location), and Cosmos DB allows $($script:CosmosNameLimit). Choose a region whose name has $longest characters or fewer"
}

# Azure SQL can refuse to create a server in a region for some subscriptions, and says so only when asked, or when an
# apply reaches the server. Only Available passes.
$sql = Get-SqlCapability $script:Location
if ($sql.Status -eq 'Available') {
    Write-Check PASS 'Azure SQL' "this subscription may create a server in $($script:Location) (Available)"
}
else {
    $detail = if ($null -eq $sql.Status) { "its capabilities in $($script:Location) could not be read, so whether this subscription may create a server there is unknown" }
    elseif ($sql.Reason) { "this subscription may not create a server in $($script:Location). Azure says $($sql.Status): $($sql.Reason)" }
    else { "this subscription may not create a server in $($script:Location). Azure says $($sql.Status), with no reason given" }
    Write-Check FAIL 'Azure SQL' $detail

    $open = [Collections.Generic.List[string]]::new()
    $unread = [Collections.Generic.List[string]]::new()
    foreach ($candidate in @($script:CandidateRegions | Where-Object { $_ -ne $script:Location })) {
        $capability = Get-SqlCapability $candidate
        if ($capability.Status -eq 'Available') {
            $note = if ((Get-CosmosNameLength $candidate) -gt $script:CosmosNameLimit) { 'its name is too long for the Cosmos DB account''s' }
            else {
                $models = Test-ModelsOffered $candidate
                if ($models -eq $true) { 'both models as Global Standard' } elseif ($models -eq $false) { 'not both models as Global Standard' } else { 'models not read' }
            }
            $open.Add("$candidate ($note)")
        }
        elseif ($null -eq $capability.Status) { $unread.Add($candidate) }
    }
    if ($open.Count -gt 0) {
        Write-Check INFO 'Azure SQL elsewhere' "Available to this subscription in: $($open -join ', '). Set location in tenant.local.json to one with both models"
    }
    else {
        Write-Check INFO 'Azure SQL elsewhere' "Available in none of: $($script:CandidateRegions -join ', '). Ask for an exception with a support request of the type 'Service and subscription limits'"
    }
    if ($unread.Count -gt 0) {
        Write-Check INFO 'Azure SQL elsewhere' "could not be read for: $($unread -join ', ')"
    }
}

Write-Host ''
Write-Host "Resource providers in $($script:Location)"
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

    # The providers list a type's regions by their display names. Without one, only the registration is checked.
    if (-not $displayName) {
        Write-Check WARN $namespace 'registered; whether it is offered in the region is unknown, because the region could not be found'
        continue
    }
    $missing = @($needed[$namespace] | Where-Object {
            $type = $_
            $entry = @($provider.resourceTypes | Where-Object resourceType -eq $type) | Select-Object -First 1
            -not $entry -or @($entry.locations) -notcontains $displayName
        })
    if ($missing.Count -gt 0) { Write-Check FAIL $namespace "not offered in $displayName`: $($missing -join ', ')" }
    else { Write-Check PASS $namespace }
}

Write-Host ''
Write-Host "AI services SKUs in $($script:Location)"
foreach ($want in $script:AccountSkus) {
    $skus = Invoke-Az -AllowFailure -Arguments @('cognitiveservices', 'account', 'list-skus', '--kind', $want.Kind, '--location', $script:Location)
    if ($null -eq $skus) { Write-Check FAIL "$($want.Name) $($want.Sku)" "the SKUs could not be read, or none are offered in $($script:Location)"; continue }
    $sku = @($skus | Where-Object { "$($_.name)" -eq $want.Sku -and "$($_.kind)" -eq $want.Kind }) | Select-Object -First 1
    if (-not $sku) { Write-Check FAIL "$($want.Name) $($want.Sku)" "not offered in $($script:Location)"; continue }
    $restrictions = @(if ($sku.PSObject.Properties['restrictions']) { @($sku.restrictions) | Where-Object { $_ } })
    if ($restrictions.Count -gt 0) {
        $codes = @($restrictions | ForEach-Object { "$($_.reasonCode)" } | Where-Object { $_ } | Sort-Object -Unique) -join ', '
        Write-Check FAIL "$($want.Name) $($want.Sku)" "restricted for this subscription in $($script:Location)$(if ($codes) { ": $codes" })"
    }
    else { Write-Check PASS "$($want.Name) $($want.Sku)" "offered in $($script:Location)" }
}

Write-Host ''
Write-Host 'Free tiers (one of each per subscription)'
# The same check deploy.ps1 makes before it plans anything.
$conflicts = @(Get-FreeTierConflicts)
foreach ($tier in 'Cosmos DB free tier', 'AI Search Free', 'Document Intelligence F0') {
    $conflict = $conflicts | Where-Object { $_.StartsWith("$($tier):") } | Select-Object -First 1
    if ($conflict) { Write-Check FAIL $tier $conflict.Substring($tier.Length + 2) }
    else { Write-Check PASS "$tier is available" }
}

$databases = @(Invoke-Az -Arguments @('resource', 'list', '--resource-type', 'Microsoft.Sql/servers/databases'))
$free = 0
foreach ($database in $databases) {
    if (Test-InWorkload $database) { continue }
    $detail = Invoke-Az -AllowFailure -Arguments @('sql', 'db', 'show', '--ids', $database.id)
    if ($detail -and $detail.PSObject.Properties['useFreeLimit'] -and $detail.useFreeLimit) { $free++ }
}
if ($free -ge 10) { Write-Check FAIL 'Azure SQL free offer' 'all 10 free databases are in use' }
else { Write-Check PASS 'Azure SQL free offer' "$free of 10 free databases in use elsewhere" }
Write-Check INFO 'AI Search Free capacity' "only a deploy can show whether $($script:Location) has free capacity at that moment"
Write-Check INFO 'Cosmos DB and Container Apps' "not checked: only a deploy can show whether $($script:Location) has room for this subscription"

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
$elsewhere = @($groups | Where-Object { $_.PSObject.Properties['location'] -and "$($_.location)" -and "$($_.location)" -ne $script:Location } | ForEach-Object { "$($_.location)" } | Sort-Object -Unique)
if ($elsewhere.Count -gt 0) { Write-Check FAIL 'The workload is deployed in another region' "it is in $($elsewhere -join ', '), but tenant.local.json names $($script:Location). Tear it down with location set to $($elsewhere -join ', '), then change it" }
elseif ($groups.Count -gt 0) { Write-Check WARN 'The workload is already deployed' "$(Get-CostWarning) Tear it down if this is not the session you meant to continue" }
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
catch [TimeoutException] { throw }
catch { Write-Check FAIL 'Soft-deleted AI services accounts' "could not be read: $($_.Exception.Message)" }

try {
    $deletedGateways = @(Invoke-Az -Arguments @('apim', 'deletedservice', 'list'))
    if (@($deletedGateways | Where-Object { "$($_.name)" -eq $names.ApiManagement }).Count -gt 0) { Write-Check FAIL 'Soft-deleted API Management' 'it holds the name the deploy needs. Purge it: pwsh infra/deploy/leftovers.ps1 -Purge' }
    else { Write-Check PASS 'No soft-deleted API Management service holds the name the deploy needs' }
}
catch [TimeoutException] { throw }
catch { Write-Check FAIL 'Soft-deleted API Management' "could not be read: $($_.Exception.Message)" }

try {
    $deletedVaults = @(Invoke-Az -Arguments @('keyvault', 'list-deleted', '--resource-type', 'vault'))
    if (@($deletedVaults | Where-Object { "$($_.name)" -eq $names.KeyVault }).Count -gt 0) { Write-Check INFO 'Soft-deleted Key Vault' 'purge protection keeps it for its retention period; Terraform recovers it on deploy' }
    else { Write-Check PASS 'No soft-deleted Key Vault holds the name the deploy needs' }
}
catch [TimeoutException] { throw }
catch { Write-Check FAIL 'Soft-deleted Key Vault' "could not be read: $($_.Exception.Message)" }

Write-Host ''
if ($script:Failures -gt 0) {
    Write-Host "$script:Failures checks failed. Fix them before deploying."
    exit 1
}
Write-Host 'Ready to deploy. Next: pwsh infra/deploy/bootstrap-state.ps1, then pwsh infra/deploy/deploy.ps1'
exit 0
