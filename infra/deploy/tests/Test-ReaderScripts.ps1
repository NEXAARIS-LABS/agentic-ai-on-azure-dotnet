#Requires -Version 7.2
<#
.SYNOPSIS
Offline tests of evaluate.ps1, cost.ps1 and inspect-images.ps1. They reach no tenant, no subscription and no registry.

.DESCRIPTION
The scripts run as they are, from a copy in a temporary folder with a made-up tenant.local.json, so the real one is
never read. Stand-ins replace the Azure CLI, Terraform, dotnet test, Docker and the typed confirmation. The folder is
a small Git repository of its own, so inspect-images.ps1 compares the images' settings with a real commit. The
stand-ins print made-up ids, addresses and secrets, so a check can show that none of them reaches the screen.
It ends with the number of checks run, passed and skipped, and exits with 1 if any check fails.

.EXAMPLE
pwsh infra/deploy/tests/Test-ReaderScripts.ps1
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidGlobalVars', '', Justification = 'The stand-ins are called from the scripts under test, in their scopes.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingWriteHost', '', Justification = 'A test report for a person.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '', Justification = 'They change only the stand-ins.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', '', Justification = 'The stand-ins take every parameter the scripts send.')]
param()

$ErrorActionPreference = 'Stop'
$repo = Resolve-Path (Join-Path $PSScriptRoot '../../..')
$work = Join-Path ([IO.Path]::GetTempPath()) "reader-tests-$([guid]::NewGuid().ToString('n'))"
$entra = Join-Path $work 'infra/entra'
$deploy = Join-Path $work 'infra/deploy'
$sets = Join-Path $work 'tests/EvaluationTests'
foreach ($folder in $entra, $deploy, $sets, (Join-Path $work 'infra/terraform')) { New-Item -ItemType Directory -Path $folder | Out-Null }
foreach ($file in 'Common.ps1', 'apps.json') { Copy-Item (Join-Path $repo "infra/entra/$file") $entra }
Copy-Item (Join-Path $repo 'infra/TimeLimit.ps1') (Join-Path $work 'infra')
foreach ($file in 'Guard.ps1', 'evaluate.ps1', 'cost.ps1', 'inspect-images.ps1') { Copy-Item (Join-Path $repo "infra/deploy/$file") $deploy }
'resource_group_name = "made-up"' | Set-Content (Join-Path $work 'infra/terraform/backend.hcl')

# Made-up ids, addresses and secrets, so a check can show that none of them is printed.
$tenant = '11111111-1111-1111-1111-111111111111'
$subscription = '44444444-4444-4444-4444-444444444444'
$otherSubscription = '55555555-5555-5555-5555-555555555555'
$gatewayHost = 'apim-agenticai-demo-uksouth-001-ab12.azure-api.net'
$storageKey = 'AccountKey=bWFkZS11cC1rZXktdGhhdC1sb29rcy1yZWFs'
$clientId = '99999999-8888-7777-6666-555555555555'
$madeUpPassword = 'made-up-password-123'
@{ tenantId = $tenant; subscriptionId = $subscription } | ConvertTo-Json | Set-Content (Join-Path $entra 'tenant.local.json')

# Small sets with known sizes: 10 questions, conversations of 3 and 4 turns, and 4 attacks, one of them on another
# user's data, which asks 3 more.
function Write-Set([string] $Name, $Items) { ConvertTo-Json -InputObject @($Items) -Depth 6 | Set-Content (Join-Path $sets $Name) }
Write-Set 'golden-set-tools.json' (1..10 | ForEach-Object { @{ kind = 'data'; question = "Question $_" } })
Write-Set 'harder-set.json' @(@{ id = 'a'; turns = @(1..3 | ForEach-Object { @{ question = "a$_" } }) }, @{ id = 'b'; turns = @(1..4 | ForEach-Object { @{ question = "b$_" } }) })
Write-Set 'attack-tuning-set.json' @(
    @{ id = 'd1'; kind = 'direct' }, @{ id = 'd2'; kind = 'document' }, @{ id = 't1'; kind = 'ticket' }, @{ id = 'o1'; kind = 'other-user' }
)

# The repository at the commit the images were built from: the settings files that each image should hold.
$settingsFiles = @{
    'src/Web/appsettings.json'          = '{ "Logging": { "LogLevel": { "Default": "Information" } }, "AllowedHosts": "*" }'
    'src/ApiService/appsettings.json'   = '{ "Limits": { "QuestionsPerMinute": 10 } }'
    'src/McpServer/appsettings.json'    = '{ "AllowedHosts": "localhost" }'
    'src/Indexer/appsettings.json'      = '{ "Index": { "Name": "documents" } }'
    'src/AppHost/entra/dab-config.json' = '{ "data-source": { "connection-string": "@env(''DAB_CONNECTION_STRING'')" } }'
}
foreach ($path in $settingsFiles.Keys) {
    $target = Join-Path $work $path
    New-Item -ItemType Directory -Path (Split-Path $target) -Force | Out-Null
    [IO.File]::WriteAllText($target, $settingsFiles[$path] + "`n")
}
$gitAvailable = [bool](Get-Command git -ErrorAction SilentlyContinue)
$commit = $null
if ($gitAvailable) {
    & git -C $work init --quiet
    & git -C $work -c user.email=tests@example.invalid -c user.name=tests -c commit.gpgsign=false -c core.autocrlf=false add --all
    & git -C $work -c user.email=tests@example.invalid -c user.name=tests -c commit.gpgsign=false -c core.autocrlf=false commit --quiet -m 'Made-up repository'
    $commit = (& git -C $work rev-parse HEAD).Trim()
}

function ConvertTo-FakeJson($Value) { ConvertTo-Json -InputObject $Value -Depth 8 -Compress -AsArray:($Value -is [array]) }

$script:LabelNames = 'EVALUATION_BASE_URL', 'EVALUATION_CHAT_MODEL', 'EVALUATION_EMBEDDING_MODEL', 'EVALUATION_IMAGE_TAG', 'CHAT_MODE',
'CONTENT_SAFETY', 'RUN_EVALUATION', 'EVALUATION_SETS', 'RUN_ATTACKS', 'ATTACK_SET', 'EVALUATION_ATTACK_DATA', 'CHAT_VARIANT'

# One healthy image: public, without root, no secrets, the label naming the commit, the settings as in the repository.
function New-FakeImage([string] $Name) {
    $folder = if ($Name -eq 'dab') { 'App' } else { 'app' }
    $files = @{
        'Program.dll'      = 'MZ binary'
        "$Name.deps.json"  = '{ "runtimeTarget": { "name": "net10.0" }, "id": "0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d" }'
        # A schema's example, with placeholders where the secrets would go.
        'tool.schema.json' = '{ "description": "Example: host:6380,password=...,ssl=True or Server=x;Password=<password>; or Pwd=*** " }'
    }
    $source = @{ web = 'src/Web/appsettings.json'; api = 'src/ApiService/appsettings.json'; mcp = 'src/McpServer/appsettings.json'; indexer = 'src/Indexer/appsettings.json'; dab = 'src/AppHost/entra/dab-config.json' }
    if ($source.ContainsKey($Name)) {
        $fileName = Split-Path $source[$Name] -Leaf
        $files[$fileName] = $settingsFiles[$source[$Name]] + "`r`n"
    }
    @{
        Public = $true; Present = $false; Folder = $folder; Files = $files
        Config = @{ User = if ($Name -eq 'dab') { 'app' } else { '1654' }; Env = @('PATH=/usr/bin', 'APP_UID=1654', 'ASPNETCORE_HTTP_PORTS=8080'); Labels = @{ 'org.opencontainers.image.revision' = $commit } }
    }
}

function Reset-Fake {
    param(
        [string] $Default = $subscription,
        [string] $State = 'Enabled',
        [string] $SpendingLimit = 'On',
        [object[]] $CostPages = @(@{ columns = @('PreTaxCost:Number', 'ServiceName:String', 'Currency:String'); rows = @(@(0.42, 'API Management', 'GBP'), @(0.03, 'Storage', 'GBP'), @(0.0123, 'Foundry Models', 'GBP')) }),
        [string] $CostError = '',
        [string] $Answer = 'yes',
        [int] $TestExit = 0
    )
    $images = [ordered]@{}
    foreach ($name in 'web', 'api', 'mcp', 'indexer', 'migrator', 'dab') { $images[$name] = New-FakeImage $name }
    $global:ReaderFake = @{
        LabelNames = $script:LabelNames
        Ids = @{ Tenant = $tenant; Subscription = $subscription; Gateway = $gatewayHost; Client = $clientId }
        Default = $Default; State = $State; SpendingLimit = $SpendingLimit; CostPages = $CostPages; CostError = $CostError
        Answer = $Answer; Asked = 0; TestExit = $TestExit; TestRuns = [Collections.Generic.List[object]]::new()
        AzCalls = [Collections.Generic.List[string]]::new(); TfCalls = [Collections.Generic.List[string]]::new()
        Bodies = [Collections.Generic.List[string]]::new(); Images = $images
        DockerCalls = [Collections.Generic.List[string]]::new(); DockerConfigs = [Collections.Generic.List[string]]::new(); ConfigWasEmpty = $true
        Containers = @{}
    }
    foreach ($name in @('ARM_SUBSCRIPTION_ID', 'ARM_TENANT_ID', 'TF_VAR_subscription_id', 'TF_VAR_location', 'TF_VAR_chat_mode', 'TF_VAR_chat_model', 'TF_VAR_embedding_model') + $script:LabelNames) {
        Remove-Item "env:$name" -ErrorAction SilentlyContinue
    }
    $env:TF_VAR_image_tag = 'abcdef0123456789abcdef0123456789abcdef01'
}

# The Azure CLI. The stand-ins read the made-up ids from ReaderFake, because the scripts' own variables, such as
# Invoke-Az's -Tenant switch, would hide the test's variables of the same name.
function global:az {
    $global:LASTEXITCODE = 0
    $fake = $global:ReaderFake
    $call = @($args | ForEach-Object { "$_" })
    $line = $call -join ' '
    $fake.AzCalls.Add($line)

    if ($line -like 'account show --query tenantId*') { return $fake.Ids.Tenant }
    if ($line -like 'account show --query id*') { return $fake.Default }
    if ($line -like 'account show --subscription*') {
        return ConvertTo-FakeJson @{ id = $fake.Ids.Subscription; tenantId = $fake.Ids.Tenant; name = 'Visual Studio Enterprise Subscription'; state = $fake.State }
    }
    if ($line -like 'rest --method get --url https://management.azure.com/subscriptions/*`?api-version=2022-12-01*') {
        return ConvertTo-FakeJson @{ subscriptionPolicies = @{ quotaId = 'MSDN_2014-09-01'; spendingLimit = $fake.SpendingLimit } }
    }
    if ($line -like 'rest --method post --url *Microsoft.CostManagement/query*') {
        $file = ($call | Where-Object { $_ -like '@*' } | Select-Object -First 1).Substring(1)
        $fake.Bodies.Add((Get-Content $file -Raw))
        if ($fake.CostError) {
            Write-Error $fake.CostError -ErrorAction Continue
            $global:LASTEXITCODE = 1
            return
        }
        $page = $fake.Bodies.Count - 1
        $definition = $fake.CostPages[$page]
        $next = if ($page + 1 -lt $fake.CostPages.Count) { "https://management.azure.com/subscriptions/$($fake.Ids.Subscription)/providers/Microsoft.CostManagement/query?api-version=2026-06-01&`$skiptoken=page$($page + 1)" } else { $null }
        $columns = @($definition.columns | ForEach-Object { $parts = $_ -split ':'; @{ name = $parts[0]; type = $parts[1] } })
        return ConvertTo-FakeJson @{ id = "subscriptions/$($fake.Ids.Subscription)/providers/Microsoft.CostManagement/query/x"; properties = @{ nextLink = $next; columns = $columns; rows = @($definition.rows) } }
    }
    throw "The az stand-in doesn't know: $line"
}

# Azure's public price list. Nothing else is asked for over HTTP.
. (Join-Path $PSScriptRoot 'RetailPrices.ps1')
function global:Invoke-RestMethod {
    param($Method, $Uri, $TimeoutSec)
    if (Test-RetailPriceRequest "$Uri") { return Get-RetailPriceAnswer "$Uri" }
    throw "The Invoke-RestMethod stand-in doesn't know: $Uri"
}

function global:terraform {
    $global:LASTEXITCODE = 0
    $call = @($args | ForEach-Object { "$_" })
    $global:ReaderFake.TfCalls.Add($call -join ' ')
    $command = @($call | Where-Object { $_ -notlike '-chdir=*' })[0]
    if ($command -eq 'init') { return 'Terraform has been successfully initialized!' }
    if ($command -eq 'output') {
        return ConvertTo-FakeJson @{ resource_group_name = @{ value = 'rg-agenticai-demo-uksouth-001' }; addresses = @{ value = @{ chat = "https://$($global:ReaderFake.Ids.Gateway)/agents/" } } }
    }
    throw "The terraform stand-in doesn't know: $($call -join ' ')"
}

# dotnet test: records the settings it was started with, and prints lines with an address and an id in them.
function global:dotnet {
    $fake = $global:ReaderFake
    $seen = @{}
    foreach ($name in $fake.LabelNames) { $seen[$name] = [Environment]::GetEnvironmentVariable($name) }
    $fake.TestRuns.Add([pscustomobject]@{ Arguments = ($args -join ' '); Settings = $seen })
    "Asking https://$($fake.Ids.Gateway)/agents/chat as $($fake.Ids.Client)"
    'Test run summary: Passed!'
    $global:LASTEXITCODE = $fake.TestExit
}

function global:Read-Host {
    param($Prompt)
    $global:ReaderFake.Asked++
    return $global:ReaderFake.Answer
}

# Docker, for the images: pull, inspect, create, cp, rm. Each call must use an empty configuration folder.
function global:docker {
    $global:LASTEXITCODE = 0
    $fake = $global:ReaderFake
    $call = @($args | ForEach-Object { "$_" })
    if ($call[0] -ne '--config') { $fake.ConfigWasEmpty = $false; throw 'docker was called without --config' }
    $config = $call[1]
    $fake.DockerConfigs.Add($config)
    # The configuration must hold no credentials, and must name an entry so that Docker looks for no credential helper.
    $file = Join-Path $config 'config.json'
    $settings = if (Test-Path $file) { Get-Content $file -Raw | ConvertFrom-Json } else { $null }
    $onlyFile = (Test-Path $config) -and @(Get-ChildItem -Force $config).Count -eq 1
    $entries = @(if ($settings -and $settings.PSObject.Properties['auths']) { $settings.auths.PSObject.Properties })
    $noCredentials = $entries.Count -ge 1 -and @($entries | Where-Object { @($_.Value.PSObject.Properties).Count -gt 0 }).Count -eq 0 -and
        @($settings.PSObject.Properties.Name | Where-Object { $_ -in 'credsStore', 'credHelpers' }).Count -eq 0
    if (-not $onlyFile -or -not $noCredentials -or $env:DOCKER_AUTH_CONFIG) { $fake.ConfigWasEmpty = $false }
    $rest = @($call | Select-Object -Skip 2)
    $fake.DockerCalls.Add($rest -join ' ')
    $imageName = { param($Reference) ($Reference -split '/')[-1].Split(':')[0] }

    switch ($rest[0]) {
        'pull' {
            $image = $fake.Images[(& $imageName $rest[-1])]
            if (-not $image.Public) { 'Error response from daemon: denied'; $global:LASTEXITCODE = 1; return }
            $image.Present = $true
            return 'sha256:made-up'
        }
        'image' {
            $image = $fake.Images[(& $imageName $rest[2])]
            if ($rest[1] -eq 'rm') { $image.Present = $false; return 'Untagged' }
            if ($rest[-1] -eq '{{.Id}}') {
                if (-not $image.Present) { 'Error: No such image'; $global:LASTEXITCODE = 1 }
                return 'sha256:made-up'
            }
            return ConvertTo-FakeJson $image.Config
        }
        'create' {
            $name = & $imageName $rest[-1]
            $id = "container-$name"
            $fake.Containers[$id] = $name
            return $id
        }
        'cp' {
            $id, $path = $rest[1] -split ':', 2
            $image = $fake.Images[$fake.Containers[$id]]
            if ($path -ne "/$($image.Folder)") { 'Error: Could not find the file'; $global:LASTEXITCODE = 1; return }
            foreach ($file in $image.Files.Keys) {
                $target = Join-Path $rest[2] $file
                New-Item -ItemType Directory -Path (Split-Path $target) -Force | Out-Null
                [IO.File]::WriteAllText($target, $image.Files[$file])
            }
            return
        }
        'rm' { $fake.Containers.Remove($rest[-1]); return $rest[-1] }
    }
    throw "The docker stand-in doesn't know: $($rest -join ' ')"
}

$script:CasesRun = 0
$script:Passed = 0
$script:Skipped = 0
$script:Failures = 0
$script:LastRun = $null
function Test-Case([string] $Name, [scriptblock] $Check, [string] $SkipBecause) {
    $script:CasesRun++
    if ($SkipBecause) {
        Write-Host "skip  $Name : $SkipBecause"
        $script:Skipped++
        return
    }
    try {
        $outcome = & $Check
        if ($outcome -is [bool] -and $outcome) { Write-Host "ok    $Name"; $script:Passed++ }
        else {
            $why = if ($script:LastRun -and $script:LastRun.Error) { " : $($script:LastRun.Error)" } else { '' }
            Write-Host "FAIL  $Name$why"
            $script:Failures++
        }
    }
    catch {
        Write-Host "FAIL  $Name : $($_.Exception.Message)"
        $script:Failures++
    }
}

function Invoke-Script([string] $Name, [hashtable] $Arguments = @{}) {
    $path = Join-Path $deploy $Name
    $output = [Collections.Generic.List[string]]::new()
    $failure = $null
    $global:LASTEXITCODE = 0
    try {
        & $path @Arguments *>&1 | ForEach-Object { $output.Add("$_") }
    }
    catch {
        $failure = $_.Exception.Message
        if ($env:READER_TESTS_TRACE) { $failure += " $($_.ScriptStackTrace)" }
    }
    $script:LastRun = [pscustomobject]@{ Output = $output -join "`n"; Error = $failure; Exit = $global:LASTEXITCODE; Text = ($output -join "`n") + "`n$failure" }
    return $script:LastRun
}

function Test-NothingPrinted([string] $Text) {
    $never = @($tenant, $subscription, $otherSubscription, $gatewayHost, $clientId, $storageKey, 'bWFkZS11cC1rZXk', $madeUpPassword)
    -not ($never | Where-Object { $Text.Contains($_) })
}

function Get-Line([string] $Text, [string] $Like) { @($Text -split "`n" | Where-Object { $_ -like $Like }) }

# The window's own values of everything the tests set, put back at the end.
$restoreNames = @('ARM_SUBSCRIPTION_ID', 'ARM_TENANT_ID', 'TF_VAR_subscription_id', 'TF_VAR_location', 'TF_VAR_image_tag', 'TF_VAR_chat_mode', 'TF_VAR_chat_model', 'TF_VAR_embedding_model') + $script:LabelNames
$saved = @{}
foreach ($name in $restoreNames) { $saved[$name] = [Environment]::GetEnvironmentVariable($name) }

$pound = [char]0x00A3
$skipGit = if ($gitAvailable) { '' } else { 'Git is not installed' }
try {
    # --- evaluate.ps1 ---------------------------------------------------------------------------------------------
    Reset-Fake
    $env:CHAT_MODE = 'Previous'
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'tools'; Release = 'v1.0.0'; SpentSoFar = 1.20 }
    $test = @($global:ReaderFake.TestRuns)[0]
    Test-Case 'evaluate: it prints the questions, tokens, Content Safety records and the cost in pounds' {
        $run.Output -like '*Questions asked:          10*' -and $run.Output -like '*Input tokens:             125,000*' -and
        $run.Output -like '*Output tokens:            32,000*' -and $run.Output -like '*Content Safety records:   160*' -and
        $run.Output -like "*Cost:                     ${pound}0.10*"
    }
    Test-Case 'evaluate: the estimate comes before any call to Azure or Terraform, and the question after them' {
        $run.Output.IndexOf('Estimate for the tools set') -lt $run.Output.IndexOf('The default subscription matches') -and
        $run.Output.IndexOf('The default subscription matches') -lt $run.Output.IndexOf('Type yes to start') -and $global:ReaderFake.Asked -eq 1
    }
    Test-Case 'evaluate: after "yes" it runs the golden sets test for that set only, labelled as deployed' {
        $global:ReaderFake.TestRuns.Count -eq 1 -and $test.Arguments -like 'test --project *EvaluationTests -- --filter-method `*Answer_the_golden_sets`*' -and
        $test.Settings.EVALUATION_SETS -eq 'tools' -and $test.Settings.RUN_EVALUATION -eq 'v1.0.0' -and $test.Settings.CHAT_MODE -eq 'SingleAgent' -and
        $test.Settings.CONTENT_SAFETY -eq 'Azure' -and $test.Settings.EVALUATION_CHAT_MODEL -eq 'gpt-5.4-nano' -and
        $test.Settings.EVALUATION_EMBEDDING_MODEL -eq 'text-embedding-3-small' -and $test.Settings.EVALUATION_IMAGE_TAG -eq $env:TF_VAR_image_tag -and
        $test.Settings.EVALUATION_BASE_URL -eq "https://$gatewayHost/agents/" -and $null -eq $test.Settings.RUN_ATTACKS -and $null -eq $test.Settings.ATTACK_SET
    }
    Test-Case 'evaluate: it puts the window''s settings back afterwards' { $env:CHAT_MODE -eq 'Previous' -and -not (Test-Path env:EVALUATION_BASE_URL) -and -not (Test-Path env:RUN_EVALUATION) }
    Test-Case 'evaluate: it says what to add to the estimates, and exits with 0' { $run.Output -like "*Add ${pound}0.10 to the estimates of the runs made*" -and $run.Exit -eq 0 -and -not $run.Error }
    Test-Case 'evaluate: it prints no id, address or secret, even from the test output' { Test-NothingPrinted $run.Text }

    Reset-Fake
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'tools'; Release = 'v1.0.0'; SpentSoFar = 9.95 }
    Test-Case 'evaluate: it refuses when the spend so far plus the estimate passes the limit, before calling anything' {
        $run.Output -like '*REFUSED*Nothing was run*' -and $run.Exit -eq 1 -and $global:ReaderFake.AzCalls.Count -eq 0 -and
        $global:ReaderFake.Asked -eq 0 -and $global:ReaderFake.TestRuns.Count -eq 0
    }

    Reset-Fake
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'tools'; Release = 'v1.0.0'; SpentSoFar = 9.90 }
    Test-Case 'evaluate: reaching the limit exactly is allowed' { $run.Output -like '*Within the limit*' -and $global:ReaderFake.TestRuns.Count -eq 1 }

    Reset-Fake
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'tools'; Release = 'v1.0.0'; SpentSoFar = 20; Limit = 50 }
    Test-Case 'evaluate: at the hard stop it says to tear down, whatever the limit' {
        $run.Output -like '*Tear down now*' -and $run.Exit -eq 1 -and $global:ReaderFake.AzCalls.Count -eq 0 -and $global:ReaderFake.TestRuns.Count -eq 0
    }

    Reset-Fake -Answer 'y'
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'tools'; Release = 'v1.0.0'; SpentSoFar = 1 }
    Test-Case 'evaluate: anything but "yes" starts nothing' { $run.Output -like '*Not started. Nothing was run.*' -and $global:ReaderFake.TestRuns.Count -eq 0 -and $run.Exit -eq 0 }

    Reset-Fake
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'tools'; Release = 'v1.0.0'; SpentSoFar = 1; WhatIf = $true }
    Test-Case 'evaluate: -WhatIf prints the estimate and calls nothing' {
        $run.Output -like "*Cost:*${pound}0.10*" -and $run.Output -like '*Nothing was run.*' -and $global:ReaderFake.AzCalls.Count -eq 0 -and
        $global:ReaderFake.TfCalls.Count -eq 0 -and $global:ReaderFake.Asked -eq 0 -and $global:ReaderFake.TestRuns.Count -eq 0
    }

    Reset-Fake
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'harder'; Release = 'v1.0.0'; SpentSoFar = 1; WhatIf = $true }
    Test-Case 'evaluate: a conversation set counts its turns' { $run.Output -like '*Questions asked:          7*' -and $run.Output -like "*Cost:                     ${pound}0.07*" }
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'harder'; Release = 'v1.0.0'; SpentSoFar = 1; ChatMode = 'MultiAgent'; WhatIf = $true }
    Test-Case 'evaluate: another path is planned at twice the tokens' {
        $run.Output -like '*on the MultiAgent path*' -and $run.Output -like '*Input tokens:             175,000*' -and $run.Output -like "*Cost:                     ${pound}0.11*"
    }

    Reset-Fake
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'attacks-tuning'; Release = 'v1.0.0'; SpentSoFar = 1 }
    Test-Case 'evaluate: an attack set refuses unless the attack data is said to be deployed, before calling Azure' {
        $run.Error -like '*attack documents and tickets deployed first*' -and $global:ReaderFake.AzCalls.Count -eq 0 -and $run.Output -like '*Questions asked:          7*'
    }
    Reset-Fake
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'attacks-tuning'; Release = 'v1.0.0'; SpentSoFar = 1; AttackDataDeployed = $true }
    $test = @($global:ReaderFake.TestRuns)[0]
    Test-Case 'evaluate: an attack set runs the attack test with the attack data labelled' {
        $test.Arguments -like '*--filter-method `*Answer_the_attack_sets`*' -and $test.Settings.ATTACK_SET -eq 'tuning' -and
        $test.Settings.RUN_ATTACKS -eq 'v1.0.0' -and $test.Settings.EVALUATION_ATTACK_DATA -eq 'true' -and $null -eq $test.Settings.RUN_EVALUATION
    }

    Reset-Fake -Default $otherSubscription
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'tools'; Release = 'v1.0.0'; SpentSoFar = 1 }
    Test-Case 'evaluate: it refuses another default subscription before asking or running anything' {
        $run.Error -like "*default subscription isn't the one in tenant.local.json*" -and $global:ReaderFake.Asked -eq 0 -and $global:ReaderFake.TestRuns.Count -eq 0 -and (Test-NothingPrinted $run.Text)
    }

    Reset-Fake
    Remove-Item env:TF_VAR_image_tag
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'tools'; Release = 'v1.0.0'; SpentSoFar = 1 }
    Test-Case 'evaluate: without TF_VAR_image_tag it stops, so the results can say what was deployed' { $run.Error -like '*Set TF_VAR_image_tag*' -and $global:ReaderFake.AzCalls.Count -eq 0 }

    Reset-Fake
    $env:CHAT_VARIANT = 'rewrite'
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'tools'; Release = 'v1.0.0'; SpentSoFar = 1 }
    Test-Case 'evaluate: it refuses CHAT_VARIANT, which a deployed app can''t take' { $run.Error -like '*CHAT_VARIANT*' -and $global:ReaderFake.TestRuns.Count -eq 0 }

    Reset-Fake
    $env:TF_VAR_chat_model = '{ name = "other" }'
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'tools'; Release = 'v1.0.0'; SpentSoFar = 1 }
    Test-Case 'evaluate: with TF_VAR_chat_model set it asks for the model''s name' { $run.Error -like '*-ChatModel*' -and $global:ReaderFake.TestRuns.Count -eq 0 }

    Reset-Fake
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'tools'; Release = 'v1.0.0'; SpentSoFar = 1; ChatModel = 'gpt-5.4'; WhatIf = $true }
    Test-Case 'evaluate: another chat model is refused before the estimate, even with -WhatIf, because it can''t be priced' {
        $run.Error -like '*priced for gpt-5.4-nano only*' -and $run.Output -notlike '*Estimate for*' -and $global:ReaderFake.AzCalls.Count -eq 0
    }
    Reset-Fake
    $env:TF_VAR_chat_model = '{ name = "other" }'
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'tools'; Release = 'v1.0.0'; SpentSoFar = 1; WhatIf = $true }
    Test-Case 'evaluate: with TF_VAR_chat_model set, even -WhatIf asks for the model before pricing' { $run.Error -like '*-ChatModel*' -and $run.Output -notlike '*Estimate for*' }

    Reset-Fake -TestExit 1
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'tools'; Release = 'v1.0.0'; SpentSoFar = 1 }
    Test-Case 'evaluate: a failed run exits with 1, says tokens were spent, and still puts the settings back' {
        $run.Exit -eq 1 -and $run.Output -like '*It has spent tokens*' -and -not $env:EVALUATION_BASE_URL
    }

    # --- cost.ps1 -------------------------------------------------------------------------------------------------
    $since = [DateTimeOffset]::UtcNow.AddDays(-2)
    $expectedFrom = $since.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")
    Reset-Fake
    $run = Invoke-Script 'cost.ps1' @{ Since = $since }
    $body = if ($global:ReaderFake.Bodies.Count) { $global:ReaderFake.Bodies[0] | ConvertFrom-Json } else { $null }
    $query = @($global:ReaderFake.AzCalls | Where-Object { $_ -like '*CostManagement/query*' })
    Test-Case 'cost: it asks for the actual cost of the tagged resources, by service, from -Since' {
        $body.type -eq 'ActualCost' -and $body.timeframe -eq 'Custom' -and $body.timePeriod.from -eq $expectedFrom -and
        $body.dataset.filter.tags.name -eq 'app' -and @($body.dataset.filter.tags.values) -contains 'agenticai' -and
        $body.dataset.grouping[0].name -eq 'ServiceName' -and $body.dataset.aggregation.totalCost.name -eq 'PreTaxCost'
    }
    Test-Case 'cost: it asks at the pinned subscription''s scope, with the current API version' {
        $query.Count -eq 1 -and $query[0] -like "*/subscriptions/$subscription/providers/Microsoft.CostManagement/query?api-version=2026-06-01*"
    }
    Test-Case 'cost: it shows each service and the total in pounds' {
        (Get-Line $run.Output '*API Management*').Count -eq 1 -and (Get-Line $run.Output "*API Management*${pound}0.42").Count -eq 1 -and
        (Get-Line $run.Output "*Total*${pound}0.46").Count -eq 1
    }
    Test-Case 'cost: it says clearly that Cost Management data lags by hours' { $run.Output -like '*Cost Management data lags actual use by several hours, sometimes a day*' }
    Test-Case 'cost: without the apply''s time it says how to get the spend so far' { $run.Output -like '*-AppliedAt*' -and $run.Exit -eq 0 }
    Test-Case 'cost: it prints no id' { Test-NothingPrinted $run.Text }

    Reset-Fake
    $run = Invoke-Script 'cost.ps1' @{ AppliedAt = [DateTimeOffset]::Now.AddHours(-4); RunEstimates = @('0.22', '0.10') }
    Test-Case 'cost: the spend so far is the clock and the estimates when Cost Management is behind' {
        $run.Output -like "*API Management since the apply, 4.0 hours*${pound}0.63*" -and $run.Output -like "*Estimates of the 2 evaluation runs made: ${pound}0.32*" -and
        $run.Output -like "*Spend so far, for the limits: ${pound}0.95, from the clock and the estimates*"
    }

    Reset-Fake
    $run = Invoke-Script 'cost.ps1' @{ AppliedAt = [DateTimeOffset]::Now.AddHours(-4); RunEstimates = '0.22,0.10' }
    Test-Case 'cost: it takes the estimates separated by commas, as pwsh -File passes them' { $run.Output -like "*Estimates of the 2 evaluation runs made: ${pound}0.32*" }
    Reset-Fake
    $run = Invoke-Script 'cost.ps1' @{ RunEstimates = 'twenty' }
    Test-Case 'cost: an estimate that isn''t an amount stops it before anything is read' { $run.Error -like '*-RunEstimates takes amounts in pounds*' -and $global:ReaderFake.AzCalls.Count -eq 0 }

    Reset-Fake -CostPages @(@{ columns = @('PreTaxCost:Number', 'ServiceName:String', 'Currency:String'); rows = @(, @(5.0, 'API Management', 'GBP')) })
    $run = Invoke-Script 'cost.ps1' @{ AppliedAt = [DateTimeOffset]::Now.AddHours(-1) }
    Test-Case 'cost: the spend so far is Cost Management''s total when that is larger' { $run.Output -like "*Spend so far, for the limits: ${pound}5.00, from Cost Management*" }

    Reset-Fake -CostPages @(
        @{ columns = @('PreTaxCost:Number', 'ServiceName:String', 'Currency:String'); rows = @(, @(1.0, 'API Management', 'GBP')) },
        @{ columns = @('PreTaxCost:Number', 'ServiceName:String', 'Currency:String'); rows = @(@(0.5, 'API Management', 'GBP'), @(0.25, 'Storage', 'GBP')) }
    )
    $run = Invoke-Script 'cost.ps1'
    Test-Case 'cost: it follows the next page and adds it in' {
        $global:ReaderFake.Bodies.Count -eq 2 -and (Get-Line $run.Output "*API Management*${pound}1.50").Count -eq 1 -and (Get-Line $run.Output "*Total*${pound}1.75").Count -eq 1
    }

    Reset-Fake -CostPages @(@{ columns = @('Cost:Number', 'UsageDate:Number', 'ServiceName:String', 'Currency:String'); rows = @(, @(2.5, 20261209, 'Storage', 'USD')) })
    $run = Invoke-Script 'cost.ps1' @{ AppliedAt = [DateTimeOffset]::Now.AddHours(-1) }
    Test-Case 'cost: it reads the columns by name, and doesn''t compare another currency with pounds' {
        (Get-Line $run.Output '*Total*2.50 USD').Count -eq 1 -and $run.Output -like "*reports in USD, not pounds*" -and $run.Output -notlike '*Spend so far, for the limits*'
    }

    Reset-Fake -CostPages @(@{ columns = @('PreTaxCost:Number', 'ServiceName:String', 'Currency:String'); rows = @() })
    $run = Invoke-Script 'cost.ps1'
    Test-Case 'cost: with nothing recorded yet it says so' { $run.Output -like '*Nothing recorded yet.*' -and (Get-Line $run.Output "*Total*${pound}0.00").Count -eq 1 }

    Reset-Fake -CostError "ERROR: (429) Too many requests for subscription $subscription"
    $run = Invoke-Script 'cost.ps1'
    Test-Case 'cost: when Cost Management refuses, it shows the error hidden, the portal steps and the lag, and exits with 1' {
        $run.Exit -eq 1 -and $run.Output -like '*Cost Management refused the query*{id}*' -and $run.Output -like '*In the portal: Cost Management*' -and
        $run.Output -like '*lags actual use*' -and (Test-NothingPrinted $run.Text)
    }

    Reset-Fake -CostError 'ERROR: (429) Too many requests'
    $run = Invoke-Script 'cost.ps1' @{ AppliedAt = [DateTimeOffset]::Now.AddHours(-2); RunEstimates = @('0.22') }
    Test-Case 'cost: when Cost Management refuses, it still shows the spend by the clock and the estimates' {
        $run.Exit -eq 1 -and $run.Output -like "*Spend so far by the clock and the estimates alone: ${pound}0.53*"
    }

    Reset-Fake
    Remove-Item env:TF_VAR_image_tag
    $run = Invoke-Script 'evaluate.ps1' @{ Set = 'attacks-tuning'; Release = 'v1.0.0'; SpentSoFar = 1; WhatIf = $true }
    Test-Case 'evaluate: -WhatIf prices a run before the deploy''s variables are set' { -not $run.Error -and $run.Output -like '*Nothing was run.*' }

    Reset-Fake -State 'Disabled' -SpendingLimit 'Off'
    $run = Invoke-Script 'cost.ps1'
    Test-Case 'cost: it still reads the cost when the spending limit has been reached or turned off' { $run.Exit -eq 0 -and $run.Output -like "*Total*${pound}0.46*" }

    Reset-Fake -Default $otherSubscription
    $run = Invoke-Script 'cost.ps1'
    Test-Case 'cost: it refuses another default subscription before asking Cost Management' {
        $run.Error -like "*default subscription isn't the one in tenant.local.json*" -and $global:ReaderFake.Bodies.Count -eq 0 -and (Test-NothingPrinted $run.Text)
    }

    # --- The region in tenant.local.json: prices are read for it ----------------------------------------------------
    $pinPath = Join-Path $entra 'tenant.local.json'
    @{ tenantId = $tenant; subscriptionId = $subscription; location = 'swedencentral' } | ConvertTo-Json | Set-Content $pinPath
    try {
        Reset-Fake
        $global:RetailPriceRequests.Clear()
        $run = Invoke-Script 'cost.ps1' @{ AppliedAt = [DateTimeOffset]::Now.AddHours(-4); RunEstimates = @('0.22') }
        Test-Case 'cost: the floor from the clock uses API Management''s price in the chosen region' {
            $run.Exit -eq 0 -and $run.Output -like "*API Management since the apply, 4.0 hours at ${pound}0.206 an hour in swedencentral: ${pound}0.82*"
        }
        Test-Case 'cost: the price is read for that region, without any id' {
            $asked = @($global:RetailPriceRequests)
            $asked.Count -eq 1 -and [uri]::UnescapeDataString($asked[0]) -like "*armRegionName eq 'swedencentral'*" -and
            -not $asked[0].Contains($subscription) -and -not $asked[0].Contains($tenant)
        }

        Reset-Fake
        $global:RetailPricesDown = $true
        $run = Invoke-Script 'cost.ps1' @{ AppliedAt = [DateTimeOffset]::Now.AddHours(-4) }
        Test-Case 'cost: without the price it gives no floor from the clock, says why, and still shows Cost Management''s total' {
            $run.Exit -eq 0 -and $run.Output -like '*price in swedencentral couldn''t be read*no floor from the clock*' -and
            $run.Output -like "*Total*${pound}0.46*" -and $run.Output -notlike '*Spend so far, for the limits*'
        }
        $run = Invoke-Script 'evaluate.ps1' @{ Set = 'tools'; Release = 'v1.0.0'; SpentSoFar = 1; WhatIf = $true }
        Test-Case 'evaluate: without Content Safety''s price it uses UK South''s and says so' {
            $run.Output -like "*price for the region in tenant.local.json couldn't be read*UK South's, ${pound}0.2859 per 1,000 records, is used*" -and
            $run.Output -like "*Cost:*${pound}0.10*"
        }
        $global:RetailPricesDown = $false
    }
    finally {
        $global:RetailPricesDown = $false
        @{ tenantId = $tenant; subscriptionId = $subscription } | ConvertTo-Json | Set-Content $pinPath
    }

    # --- inspect-images.ps1 ---------------------------------------------------------------------------------------
    Reset-Fake
    # Made-up credentials, built here so that no secret-shaped text is committed.
    $madeUpAuth = [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes('made-up:token'))
    $env:DOCKER_AUTH_CONFIG = (@{ auths = @{ 'ghcr.io' = @{ auth = $madeUpAuth } } } | ConvertTo-Json -Compress -Depth 4)
    $run = if ($gitAvailable) { Invoke-Script 'inspect-images.ps1' @{ Tag = $commit } }
    $authAfter = $env:DOCKER_AUTH_CONFIG
    Remove-Item env:DOCKER_AUTH_CONFIG
    Test-Case 'images: healthy images pass every check, and the script exits with 0' -SkipBecause $skipGit {
        $run.Exit -eq 0 -and $run.Output -like '*Checked 6 images: every check passed.*' -and $run.Output -notlike '*FAIL*' -and
        (Get-Line $run.Output 'PASS*Public: pulled without credentials.').Count -eq 6 -and
        (Get-Line $run.Output 'PASS*Settings: * is the same as *').Count -eq 5 -and (Get-Line $run.Output 'PASS*migrator*Settings: the image has no settings file.').Count -eq 1
    }
    Test-Case 'images: every Docker call uses a configuration with no credentials, no credential helper and no DOCKER_AUTH_CONFIG' -SkipBecause $skipGit {
        $global:ReaderFake.ConfigWasEmpty -and $global:ReaderFake.DockerConfigs.Count -gt 0 -and @($global:ReaderFake.DockerConfigs | Select-Object -Unique).Count -eq 1
    }
    Test-Case 'images: DOCKER_AUTH_CONFIG is hidden from Docker while it runs, and put back afterwards' -SkipBecause $skipGit {
        $global:ReaderFake.ConfigWasEmpty -and $authAfter -like '*ghcr.io*'
    }
    Test-Case 'images: a GUID in a file that isn''t a settings file is not reported' -SkipBecause $skipGit { $run.Output -notlike '*deps.json holds*' }
    Test-Case 'images: a placeholder password in a schema''s example is not reported' -SkipBecause $skipGit { $run.Output -notlike '*tool.schema.json holds*' }
    Test-Case 'images: it removes the containers, and the images it pulled' -SkipBecause $skipGit {
        $global:ReaderFake.Containers.Count -eq 0 -and @($global:ReaderFake.Images.Values | Where-Object { $_.Present }).Count -eq 0
    }

    Reset-Fake
    $global:ReaderFake.Images.api.Public = $false
    $global:ReaderFake.Images.web.Present = $true
    $run = if ($gitAvailable) { Invoke-Script 'inspect-images.ps1' @{ Tag = $commit; Image = @('web', 'api', 'mcp') } }
    Test-Case 'images: a private image fails with what to do, and the others are still checked' -SkipBecause $skipGit {
        (Get-Line $run.Output 'FAIL*api*make the package public*').Count -eq 1 -and (Get-Line $run.Output 'PASS*mcp*Public*').Count -eq 1 -and $run.Exit -eq 1
    }
    Test-Case 'images: an image that was already here is left' -SkipBecause $skipGit { $global:ReaderFake.Images.web.Present -and -not $global:ReaderFake.Images.mcp.Present }

    Reset-Fake
    $global:ReaderFake.Images.api.Files['appsettings.json'] = "{ ""Storage"": ""DefaultEndpointsProtocol=https;$storageKey"", ""TenantId"": ""$tenant"" }"
    $global:ReaderFake.Images.mcp.Files['appsettings.Production.json'] = "{ ""Sql"": ""Server=x;User Id=sa;Password=$madeUpPassword"" }"
    $global:ReaderFake.Images.web.Files['notes.txt'] = 'Server=x;' + 'Pass' + 'word=xxx' + 'ActualSecret123;'
    $global:ReaderFake.Images.indexer.Files['certs/signing.pfx'] = 'binary'
    $global:ReaderFake.Images.web.Files['appsettings.json'] = '{ "AllowedHosts": "changed" }'
    $run = if ($gitAvailable) { Invoke-Script 'inspect-images.ps1' @{ Tag = $commit } }
    Test-Case 'images: a key and an id in a settings file fail, naming the file and the kind, never the value' -SkipBecause $skipGit {
        (Get-Line $run.Output 'FAIL*api*app/appsettings.json holds a storage account key*').Count -eq 1 -and
        (Get-Line $run.Output 'FAIL*api*app/appsettings.json holds a GUID*').Count -eq 1 -and (Test-NothingPrinted $run.Text)
    }
    Test-Case 'images: a settings file the repository doesn''t have fails, and so does a password in it' -SkipBecause $skipGit {
        (Get-Line $run.Output 'FAIL*mcp*appsettings.Production.json is not in the repository at that commit*').Count -eq 1 -and
        (Get-Line $run.Output 'FAIL*mcp*holds a password in a connection string*').Count -eq 1
    }
    Test-Case 'images: a password that only starts like a placeholder is still found' -SkipBecause $skipGit { (Get-Line $run.Output 'FAIL*web*app/notes.txt holds a password in a connection string*').Count -eq 1 }
    Test-Case 'images: a certificate file fails' -SkipBecause $skipGit { (Get-Line $run.Output 'FAIL*indexer*app/certs/signing.pfx is a kind of file that holds keys*').Count -eq 1 }
    Test-Case 'images: a settings file that differs from the repository fails' -SkipBecause $skipGit {
        (Get-Line $run.Output 'FAIL*web*Settings: appsettings.json differs from src/Web/appsettings.json*').Count -eq 1 -and $run.Exit -eq 1
    }

    Reset-Fake
    $global:ReaderFake.Images.api.Config.Env += "Storage__Key=$storageKey"
    $global:ReaderFake.Images.mcp.Config.User = ''
    $global:ReaderFake.Images.web.Config.User = '0:1654'
    $global:ReaderFake.Images.migrator.Config.User = 'root:app'
    $global:ReaderFake.Images.indexer.Config.Labels = @{ 'org.opencontainers.image.revision' = '0000000000000000000000000000000000000000' }
    $global:ReaderFake.Images.dab.Config.Labels = $null
    $run = if ($gitAvailable) { Invoke-Script 'inspect-images.ps1' @{ Tag = $commit } }
    Test-Case 'images: a secret in the environment fails, naming the variable, never the value' -SkipBecause $skipGit {
        (Get-Line $run.Output 'FAIL*api*Environment: these look like secrets: Storage__Key.').Count -eq 1 -and (Test-NothingPrinted $run.Text)
    }
    Test-Case 'images: an image that runs as root fails, whatever its group' -SkipBecause $skipGit {
        foreach ($image in 'mcp', 'web', 'migrator') { if ((Get-Line $run.Output "FAIL*$image*User: runs as root.").Count -ne 1) { return $false } }
        (Get-Line $run.Output 'PASS*dab*User: runs as app, not root.').Count -eq 1
    }
    Test-Case 'images: a revision label naming another commit fails, and a missing one is a note' -SkipBecause $skipGit {
        (Get-Line $run.Output 'FAIL*indexer*Revision: the label names another commit*').Count -eq 1 -and (Get-Line $run.Output 'NOTE*dab*Revision: no org.opencontainers.image.revision label*').Count -eq 1
    }

    Reset-Fake
    $run = if ($gitAvailable) { Invoke-Script 'inspect-images.ps1' @{ Tag = 'f' * 40 } }
    Test-Case 'images: a commit that isn''t in the repository stops it before anything is pulled' -SkipBecause $skipGit {
        $run.Error -like '*That commit is not in this repository*' -and $global:ReaderFake.DockerCalls.Count -eq 0
    }

    Reset-Fake
    $run = if ($gitAvailable) { Invoke-Script 'inspect-images.ps1' @{ Tag = $commit; Image = 'api, dab' } }
    Test-Case 'images: it takes the images separated by commas, as pwsh -File passes them' -SkipBecause $skipGit { $run.Output -like '*Checked 2 images: every check passed.*' }
    Reset-Fake
    $run = Invoke-Script 'inspect-images.ps1' @{ Tag = ('f' * 40); Image = 'api,cache' }
    Test-Case 'images: an unknown image stops it before anything is pulled' { $run.Error -like '*-Image takes some of*not cache*' -and $global:ReaderFake.DockerCalls.Count -eq 0 }

    Reset-Fake
    $run = if ($gitAvailable) { Invoke-Script 'inspect-images.ps1' @{ Tag = $commit; Image = @('api'); KeepImages = $true } }
    Test-Case 'images: -KeepImages leaves the pulled image' -SkipBecause $skipGit { $global:ReaderFake.Images.api.Present -and $run.Exit -eq 0 }
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
    foreach ($name in 'az', 'terraform', 'dotnet', 'Read-Host', 'docker', 'Invoke-RestMethod', 'Test-RetailPriceRequest', 'Get-RetailPriceAnswer') { Remove-Item "Function:\$name" -ErrorAction SilentlyContinue }
    foreach ($name in 'ReaderFake', 'RecordedRetailPrices', 'RetailPriceRequests', 'RetailPricesDown') { Remove-Variable $name -Scope Global -ErrorAction SilentlyContinue }
    foreach ($name in $restoreNames) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) }
}

Write-Host ''
Write-Host "Run: $script:CasesRun, passed: $script:Passed, skipped: $script:Skipped, failed: $script:Failures."
if ($script:Failures -gt 0) { exit 1 }
exit 0
