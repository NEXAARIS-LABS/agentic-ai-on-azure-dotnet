#Requires -Version 7.2
# Shared by the deploy scripts. Nothing here prints a tenant id, a subscription id, a domain, a user name or a resource
# name: everything that reaches the screen goes through Protect-Output first.

. (Join-Path $PSScriptRoot '../entra/Common.ps1')

$script:DeployRoot = $script:Root
$script:Workload = 'agenticai'
$script:Location = 'uksouth'
# The only kind of subscription these scripts deploy to. Visual Studio subscriptions have a spending limit, so a
# mistake stops the services instead of running up a bill.
$script:AllowedSubscriptionName = 'Visual Studio Enterprise*'
# The pound sign is written as an escape, so the file stays plain ASCII.
$script:CostWarning = "COST: API Management Basic v2 costs about `u{00A3}3.76 a day (`u{00A3}0.157 an hour) for as long as it exists, with or without traffic. Tear down after each session."

# Hides what must not appear in a log, a pull request or a doc: GUIDs (tenant, subscription, object and client ids),
# user names, the host names of the deployed services, IP addresses and the names of this workload's resources, which
# carry a suffix made from the subscription id.
function Protect-Output {
    param([Parameter(ValueFromPipeline)] [AllowEmptyString()] [AllowNull()] [object] $Line)
    process {
        if ($null -eq $Line) { return }
        $text = "$Line"
        # Terraform shortens an id longer than 80 characters to its first 39, then "...", then its last 38, in lines such
        # as "Still destroying... [id=...]". A GUID cut there isn't whole, so those ids are hidden whole. The resource's
        # address, at the start of the line, still says which one it was.
        $text = $text -replace '(?<=\bid=)[^,\]\s]+', '{id}'
        $text = $text -replace '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}', '{id}'
        # Whatever follows /subscriptions/ is a subscription id, whole or not.
        $text = $text -replace '(?<=/subscriptions/)[^/\s\]),''".]+', '{id}'
        # Anywhere else, the part of a GUID on either side of a "..." that shortened it.
        $text = $text -replace '(?<=[/=])[0-9a-fA-F][0-9a-fA-F-]*(?=\.\.\.)', '{id}'
        $text = $text -replace '(?<=\.\.\.)[0-9a-fA-F-]*[0-9a-fA-F](?=[/\s,\]]|$)', '{id}'
        $text = $text -replace '[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}', '{user}'
        # The shortest suffix that names the service is kept, so a reader can still tell which service it was.
        $suffixes = @(
            'azurecontainerapps\.io', 'azure-api\.net', 'cognitiveservices\.azure\.com', 'openai\.azure\.com',
            'services\.ai\.azure\.com', 'search\.windows\.net', 'database\.windows\.net', 'documents\.azure\.com',
            'vault\.azure\.net', 'blob\.core\.windows\.net', 'queue\.core\.windows\.net', 'table\.core\.windows\.net',
            'file\.core\.windows\.net', 'dfs\.core\.windows\.net', 'applicationinsights\.azure\.com',
            'monitor\.azure\.com', 'onmicrosoft\.com'
        ) -join '|'
        $text = $text -replace "\b(?:[A-Za-z0-9-]+\.)+?($suffixes)\b", '{host}.$1'
        $text = $text -replace '\b(?:\d{1,3}\.){3}\d{1,3}\b', '{ip}'
        $text = $text -replace "\b([a-z]+-)$($script:Workload)[a-z0-9-]*", '${1}{name}'
        $text = $text -replace "\b(st|kv)$($script:Workload)[a-z0-9]*", '${1}{name}'
        $text
    }
}

# Writes lines to the screen with Protect-Output applied.
function Write-Safe {
    param([Parameter(ValueFromPipeline)] [AllowEmptyString()] [AllowNull()] [object] $Line)
    process { $Line | Protect-Output | ForEach-Object { Write-Host $_ } }
}

function Write-CostWarning {
    Write-Host ''
    Write-Host $script:CostWarning -ForegroundColor Yellow
    Write-Host ''
}

# The tenant and subscription that the deploy scripts may use, from infra/entra/tenant.local.json, which git ignores.
function Get-Pins {
    $file = Join-Path $script:Here 'tenant.local.json'
    if (-not (Test-Path $file)) {
        throw 'Create infra/entra/tenant.local.json from tenant.local.json.example, with the tenant id and the subscription id that these scripts may use. Nothing was changed.'
    }

    $pins = Read-PinFile $file
    $result = @{}
    foreach ($field in 'tenantId', 'subscriptionId') {
        $value = if ($pins.PSObject.Properties[$field]) { "$($pins.$field)" } else { '' }
        $parsed = [guid]::Empty
        if (-not [guid]::TryParse($value, [ref]$parsed) -or $parsed -eq [guid]::Empty) {
            throw "tenant.local.json must hold a $field that is a GUID. Nothing was changed."
        }
        $result[$field] = $parsed.ToString()
    }

    return $result
}

# Stops, before anything is changed, unless:
# - tenant.local.json names a tenant and a subscription;
# - the Azure CLI is signed in to that tenant;
# - the CLI's default subscription is that subscription (it is never switched quietly);
# - that subscription belongs to that tenant;
# - and, unless -Cleanup, it is enabled, its offer is a Visual Studio one and its spending limit is on, read from Azure
#   Resource Manager rather than from its name, which anyone can change. If they can't be read, it stops.
# Then it hands the subscription to Terraform explicitly, so nothing falls back to a default.
# -Cleanup is for teardown and the leftovers check: they must still work if the limit has been reached or turned off.
function Assert-AllowedSubscription {
    param([switch] $Cleanup)

    $pins = Get-Pins
    Assert-AllowedTenant | Out-Null

    # The names, the state storage and the model check all assume UK South, the one UK region with the models as
    # Global Standard (decision 27). Another region would also make a redeploy see its own free tiers as taken.
    if ($env:TF_VAR_location -and $env:TF_VAR_location -ne $script:Location) {
        throw "These scripts deploy to UK South only, where the models are offered. Unset TF_VAR_location. Nothing was changed."
    }

    $read = Invoke-AzCli @('account', 'show', '--query', 'id', '--output', 'tsv')
    $default = $read.Lines | Select-Object -First 1
    if ($read.ExitCode -ne 0 -or -not $default) {
        throw "The Azure CLI has no default subscription. Run 'az account set --subscription <the subscriptionId in tenant.local.json>'. Nothing was changed."
    }
    if (-not [string]::Equals("$default".Trim(), $pins.subscriptionId, [StringComparison]::OrdinalIgnoreCase)) {
        throw "The Azure CLI's default subscription isn't the one in tenant.local.json. These scripts don't switch it for you: run 'az account set --subscription <the subscriptionId in tenant.local.json>' and check it, then try again. Nothing was changed."
    }

    # Read-only, so that a script that happens to assign a variable of the same name stops with an error instead of
    # quietly changing which subscription every later call names.
    Set-Variable -Name PinnedSubscription -Value $pins.subscriptionId -Scope Script -Option ReadOnly -Force -WhatIf:$false
    Set-Variable -Name PinnedTenant -Value $pins.tenantId -Scope Script -Option ReadOnly -Force -WhatIf:$false
    $account = Invoke-Az -Arguments @('account', 'show')
    if (-not [string]::Equals("$($account.tenantId)", $pins.tenantId, [StringComparison]::OrdinalIgnoreCase)) {
        throw "The subscription in tenant.local.json doesn't belong to the tenant in tenant.local.json. Nothing was changed."
    }

    if (-not $Cleanup) {
        if ("$($account.state)" -ne 'Enabled') {
            throw "The subscription in tenant.local.json isn't enabled: its state is $($account.state). Nothing was changed."
        }
        if ("$($account.name)" -notlike $script:AllowedSubscriptionName) {
            throw "The subscription in tenant.local.json isn't a Visual Studio Enterprise subscription. These scripts deploy only to one, because its spending limit stops the services instead of running up a bill. Nothing was changed."
        }

        $details = Invoke-ArmGet -Path '' -ApiVersion '2022-12-01' -AllowFailure
        $policies = if ($details -and $details.PSObject.Properties['subscriptionPolicies']) { $details.subscriptionPolicies } else { $null }
        if (-not $policies) {
            throw "The subscription's offer and spending limit couldn't be read, so the deploy can't confirm the limit is on. Nothing was changed."
        }
        if ("$($policies.quotaId)" -notlike 'MSDN_*') {
            throw "The subscription in tenant.local.json isn't on a Visual Studio offer, whatever its name says. Nothing was changed."
        }
        if ("$($policies.spendingLimit)" -ne 'On') {
            throw "The subscription's spending limit isn't on (it is $($policies.spendingLimit)). These scripts deploy only where it is, so a mistake stops the services instead of running up a bill. Nothing was changed."
        }
    }

    # Terraform's azurerm provider and backend read these, and the configuration's subscription_id variable must match.
    $env:ARM_SUBSCRIPTION_ID = $pins.subscriptionId
    $env:ARM_TENANT_ID = $pins.tenantId
    $env:TF_VAR_subscription_id = $pins.subscriptionId
    if ($Cleanup) {
        Write-Host 'The default subscription matches tenant.local.json.'
    }
    else {
        Write-Host 'The default subscription matches tenant.local.json. It is on a Visual Studio offer, with its spending limit on.'
    }
}

# The exact names the Terraform naming module gives this deployment's resources: the same hash of the subscription id
# and the name suffix (infra/terraform/modules/naming). Only resources with these names are ever purged.
function Get-WorkloadNames([string] $DeployProfile = 'demo') {
    if (-not (Test-Path variable:script:PinnedSubscription)) {
        throw 'Assert-AllowedSubscription must run before the names are known.'
    }

    $suffix = "$($script:Workload)-$DeployProfile-$($script:Location)-001"
    $bytes = [Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("$($script:PinnedSubscription.ToLowerInvariant())-$suffix"))
    $unique = [Convert]::ToHexString($bytes).ToLowerInvariant().Substring(0, 4)
    return [pscustomobject]@{
        ResourceGroup        = "rg-$suffix"
        ContentSafety        = "cs-$suffix-$unique"
        DocumentIntelligence = "di-$suffix-$unique"
        Foundry              = "aif-$suffix-$unique"
        ApiManagement        = "apim-$suffix-$unique"
        KeyVault             = "kv$($script:Workload)$DeployProfile$unique"
        Storage              = "st$($script:Workload)$DeployProfile$unique"
        SqlServer            = "sql-$suffix-$unique"
        LogAnalytics         = "log-$suffix"
    }
}

# Runs the Azure CLI against the pinned subscription, always naming it, and returns the parsed JSON. Errors are shown
# with ids and names hidden. Use -Tenant for commands about the directory, which take no subscription.
function Invoke-Az {
    param(
        [Parameter(Mandatory)] [string[]] $Arguments,
        [switch] $Tenant,
        # Return $null instead of stopping when the CLI fails, for a check that something exists.
        [switch] $AllowFailure
    )

    if (-not $Tenant -and -not (Test-Path variable:script:PinnedSubscription)) {
        throw 'Assert-AllowedSubscription must run before the Azure CLI is called.'
    }

    $call = @($Arguments)
    if (-not $Tenant) { $call += @('--subscription', $script:PinnedSubscription) }
    $call += @('--only-show-errors', '--output', 'json')

    $run = Invoke-AzCli $call
    if ($run.ExitCode -ne 0) {
        if ($AllowFailure) { return $null }
        $detail = ($run.Errors -join ' ') | Protect-Output
        throw "The Azure CLI failed: az $($Arguments[0..([Math]::Min(2, $Arguments.Count - 1))] -join ' '): $detail"
    }

    $json = $run.Lines -join "`n"
    if ([string]::IsNullOrWhiteSpace($json)) { return $null }
    # ConvertFrom-Json passes a JSON array on as one object. Returning it from a variable unrolls it, so callers get
    # its items, and wrap the call in @() to count them.
    $parsed = $json | ConvertFrom-Json
    return $parsed
}

# A GET on Azure Resource Manager for the pinned subscription. The path starts after /subscriptions/{id}.
function Invoke-ArmGet {
    param([Parameter(Mandatory)] [AllowEmptyString()] [string] $Path, [Parameter(Mandatory)] [string] $ApiVersion, [switch] $AllowFailure)

    $url = "https://management.azure.com/subscriptions/$script:PinnedSubscription$Path`?api-version=$ApiVersion"
    Invoke-Az -Tenant -AllowFailure:$AllowFailure -Arguments @('rest', '--method', 'get', '--url', $url)
}

function Assert-Terraform {
    if (-not (Get-Command terraform -ErrorAction SilentlyContinue)) {
        throw 'Terraform 1.17 is needed: winget install Hashicorp.Terraform. Nothing was changed.'
    }
}

# Runs Terraform in one of the two configurations and shows its output with ids and names hidden. The flags that
# every run needs go straight after the command, because Terraform stops reading flags at the first other argument.
function Invoke-Terraform {
    param(
        [Parameter(Mandatory)] [ValidateSet('workload', 'policy')] [string] $Part,
        [Parameter(Mandatory)] [string] $Command,
        [string[]] $Arguments = @()
    )

    $folder = Get-TerraformFolder $Part
    $call = @("-chdir=$folder", $Command, '-no-color')
    if ($Command -in 'init', 'plan', 'apply') { $call += '-input=false' }
    $call += $Arguments

    Use-Utf8Output { & terraform @call 2>&1 | ForEach-Object { "$_" } | Write-Safe }
    if ($LASTEXITCODE -ne 0) {
        throw "terraform $Command failed in the $Part configuration. Its output above says why."
    }
}

# Terraform writes UTF-8, such as the line it draws under a heading. PowerShell reads a program's output in the
# console's encoding, which on Windows is often an older code page that turns those characters into others, so the
# output is read as UTF-8 while the block runs, and the console's encoding is put back afterwards.
function Use-Utf8Output([scriptblock] $Block) {
    $previous = [Console]::OutputEncoding
    $changed = $false
    try {
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
        $changed = $true
    }
    catch {
        Write-Verbose "The console's encoding can't be changed here, so it stays $($previous.WebName)."
    }
    try { . $Block }
    finally {
        if ($changed) { [Console]::OutputEncoding = $previous }
    }
}

function Get-TerraformFolder([string] $Part) {
    $name = if ($Part -eq 'policy') { 'policy' } else { 'terraform' }
    return (Join-Path $script:DeployRoot "infra/$name")
}

# The saved plan, as JSON, without printing it.
function Get-PlanJson([string] $Part, [string] $PlanFile) {
    $folder = Get-TerraformFolder $Part
    $json = Use-Utf8Output { & terraform "-chdir=$folder" show -json $PlanFile 2>$null }
    if ($LASTEXITCODE -ne 0 -or -not $json) {
        throw "Terraform couldn't read the saved plan $PlanFile. Make a new one."
    }
    return ($json | Out-String | ConvertFrom-Json)
}

# A saved plan is applied only if it was made for the pinned subscription.
function Assert-PlanForPinnedSubscription($Plan) {
    $variables = $Plan.PSObject.Properties['variables']
    $planned = if ($variables -and $variables.Value.PSObject.Properties['subscription_id']) { "$($variables.Value.subscription_id.value)" } else { '' }
    if (-not [string]::Equals($planned, $script:PinnedSubscription, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'The saved plan was made for another subscription, or without one. Make a new plan. Nothing was changed.'
    }
}

# Counts the planned changes, as Terraform's own summary line does, from the plan's JSON.
function Get-PlanSummary($Plan) {
    $counts = [ordered]@{ create = 0; update = 0; replace = 0; delete = 0 }
    $changes = if ($Plan.PSObject.Properties['resource_changes']) { @($Plan.resource_changes) } else { @() }
    foreach ($change in $changes) {
        $actions = @($change.change.actions)
        if ($actions -contains 'create' -and $actions -contains 'delete') { $counts.replace++ }
        elseif ($actions -contains 'create') { $counts.create++ }
        elseif ($actions -contains 'update') { $counts.update++ }
        elseif ($actions -contains 'delete') { $counts.delete++ }
    }
    return [pscustomobject]$counts
}

# Initialises a configuration against the state storage that bootstrap-state.ps1 made. The policy configuration keeps
# its state in the same container under its own key.
function Initialize-Terraform([string] $Part, [string] $DeployProfile) {
    $backend = Join-Path $script:DeployRoot 'infra/terraform/backend.hcl'
    if (-not (Test-Path $backend)) {
        throw 'infra/terraform/backend.hcl is missing. Run infra/deploy/bootstrap-state.ps1 first. Nothing was changed.'
    }

    $arguments = @('-reconfigure', "-backend-config=$backend")
    if ($Part -eq 'policy') { $arguments += "-backend-config=key=$($script:Workload)-$DeployProfile-policy.tfstate" }
    else { $arguments += "-backend-config=key=$($script:Workload)-$DeployProfile.tfstate" }
    Invoke-Terraform -Part $Part -Command 'init' -Arguments $arguments
}

# The workload configuration's outputs, read from its state without printing them. Empty when nothing is deployed.
function Get-WorkloadOutput {
    $folder = Get-TerraformFolder 'workload'
    $json = & terraform "-chdir=$folder" output -json 2>$null
    if ($LASTEXITCODE -ne 0) {
        throw "Terraform couldn't read the workload's state, so it can't tell what is deployed. Check the sign-in and the state storage, then try again."
    }
    if (-not $json) { return [pscustomobject]@{} }
    return ($json | Out-String | ConvertFrom-Json)
}

# How many resources a configuration's state holds.
function Get-StateCount([string] $Part) {
    $folder = Get-TerraformFolder $Part
    $lines = @(& terraform "-chdir=$folder" state list 2>$null)
    if ($LASTEXITCODE -ne 0) {
        throw "Terraform couldn't read the $Part configuration's state, so it can't tell what is deployed. Check the sign-in and the state storage, then try again."
    }
    return @($lines | Where-Object { "$_".Trim() }).Count
}

# The workload's resource group, which the policy configuration is assigned to: from the workload's state, or, when
# that is empty, the name the naming module gives it.
function Get-WorkloadResourceGroup([string] $DeployProfile) {
    $outputs = Get-WorkloadOutput
    $output = $outputs.PSObject.Properties['resource_group_name']
    if ($output -and $output.Value.value) { return "$($output.Value.value)" }
    return "rg-$($script:Workload)-$DeployProfile-$($script:Location)-001"
}

function Write-TeardownCommands {
    Write-Host 'When you have finished, tear everything down:'
    Write-Host '  pwsh infra/entra/teardown.ps1 -Azure    # removes the Entra changes for the deployed app'
    Write-Host '  pwsh infra/deploy/teardown.ps1          # makes and shows the destroy plan'
    Write-Host '  pwsh infra/deploy/teardown.ps1 -Apply   # destroys exactly that plan'
    Write-Host '  pwsh infra/deploy/leftovers.ps1         # checks by tag that nothing is left'
}

# What a deploy prints when it ends, whether it finished or stopped part-way: the time, so the hours API Management has
# been billed can be counted, the cost warning and the exact commands to tear down. A plan only ends with the time,
# because it deploys nothing.
function Write-SessionEnd([ValidateSet('finished', 'stopped', 'planned')] [string] $Outcome) {
    $now = [DateTimeOffset]::Now
    Write-Host ''
    if ($Outcome -eq 'planned') {
        Write-Host ("Plan finished at {0:HH:mm} on {0:d MMMM yyyy} (UTC{0:zzz}). Nothing was deployed." -f $now)
        return
    }
    Write-Host ("Deploy {0} at {1:HH:mm} on {1:d MMMM yyyy} (UTC{1:zzz})." -f $Outcome, $now)
    Write-CostWarning
    Write-TeardownCommands
}

# The free tiers this profile uses allow one of each per subscription. Returns a line for each that another resource,
# outside this deployment's resource group, already has; nothing if all three are free. Each line says how to check.
function Get-FreeTierConflicts {
    $ours = (Get-WorkloadNames 'demo').ResourceGroup
    function Test-Elsewhere($Resource) { "$($Resource.id)" -notmatch "/resourceGroups/$([regex]::Escape($ours))/" }

    $conflicts = [Collections.Generic.List[string]]::new()
    if (@(Invoke-Az -Arguments @('cosmosdb', 'list') | Where-Object { $_.enableFreeTier -and (Test-Elsewhere $_) }).Count -gt 0) {
        $conflicts.Add('Cosmos DB free tier: another account in this subscription already has it. Check: az cosmosdb list --query "[?enableFreeTier].{name:name, group:resourceGroup}" --output table')
    }

    $search = @(Invoke-Az -Arguments @('resource', 'list', '--resource-type', 'Microsoft.Search/searchServices') |
            Where-Object { $_.PSObject.Properties['sku'] -and $_.sku -and "$($_.sku.name)" -eq 'free' -and (Test-Elsewhere $_) })
    if ($search.Count -gt 0) {
        $conflicts.Add('AI Search Free: another service in this subscription already uses it. Check: az resource list --resource-type Microsoft.Search/searchServices --query "[?sku.name==''free''].{name:name, group:resourceGroup}" --output table')
    }

    $extractors = @(Invoke-Az -Arguments @('cognitiveservices', 'account', 'list') |
            Where-Object { "$($_.kind)" -eq 'FormRecognizer' -and $_.PSObject.Properties['sku'] -and "$($_.sku.name)" -eq 'F0' -and (Test-Elsewhere $_) })
    if ($extractors.Count -gt 0) {
        $conflicts.Add('Document Intelligence F0: another account in this subscription already uses it. Check: az cognitiveservices account list --query "[?kind==''FormRecognizer'' && sku.name==''F0''].{name:name, group:resourceGroup}" --output table')
    }

    return $conflicts.ToArray()
}

# A tag's value, or $null, from a resource as the Azure CLI gives it. Strict mode stops at a missing property.
function Get-Tag($Resource, [string] $Name) {
    if (-not $Resource -or -not $Resource.PSObject.Properties['tags'] -or -not $Resource.tags) { return $null }
    $tag = $Resource.tags.PSObject.Properties[$Name]
    if ($tag) { return "$($tag.Value)" }
    return $null
}
