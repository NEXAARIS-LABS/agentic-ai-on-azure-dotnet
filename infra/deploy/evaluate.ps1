#Requires -Version 7.2
<#
.SYNOPSIS
Runs one evaluation set against the deployed app, after showing its estimate and checking it against the spending
limits.

.DESCRIPTION
COST: each run spends model tokens and Content Safety records. API Management Basic v2 also costs about GBP 3.76 a day
in UK South for as long as it exists, and more in some regions.

It works in this order, and stops at the first step that fails:
1. Prints the estimate for the set: the questions asked, the tokens, the Content Safety records and the cost in
   pounds. Nothing has been called yet.
2. Checks the limits. At or above the hard stop (GBP 20) it says to tear down. If the spend so far plus the estimate
   would pass the limit (GBP 10), it refuses to start.
3. Checks that the Azure CLI's tenant and default subscription are the ones in infra/entra/tenant.local.json, and
   reads the gateway's address from the Terraform state without printing it.
4. Asks for a typed confirmation. Anything other than "yes" starts nothing.
5. Sets the run's labels and runs the evaluation tests for that one set, with ids, addresses and names hidden in what
   they print. The labels it set are removed again afterwards.

The spend so far is the larger of the total that cost.ps1 shows from Cost Management, and the hours since the apply at
API Management's price in the region plus the estimates of the runs already made. cost.ps1 works it out when given the
apply's time and those estimates. Cost Management lags by hours, so on the day the second figure is usually the larger.

The estimate uses planning figures with a 50% margin, not measurements: per question, 12,500 input and 3,200 output
tokens at gpt-5.4-nano's Global Standard prices, and 16 Content Safety text records at Content Safety S0's price in
the region in tenant.local.json, read from Azure's public price list. The multi-agent and verified paths use about
twice the tokens. After the first run, the evaluation page shows the real tokens per question.

-WhatIf prints the estimate and the limit check, and calls nothing but Azure's public price list, which needs no
sign-in.

.EXAMPLE
pwsh infra/deploy/evaluate.ps1 -Set tools -Release v1.0.0 -SpentSoFar 1.20

.EXAMPLE
pwsh infra/deploy/evaluate.ps1 -Set attacks-tuning -Release v1.0.0 -SpentSoFar 3.40 -AttackDataDeployed

.EXAMPLE
pwsh infra/deploy/evaluate.ps1 -Set harder -Release v1.0.0 -SpentSoFar 2.10 -WhatIf
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingWriteHost', '', Justification = 'Output for a person at a console.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '', Justification = 'Set-Setting changes only this window''s environment, inside the run that ShouldProcess allowed.')]
[CmdletBinding(SupportsShouldProcess)]
param(
    # The one set to run.
    [Parameter(Mandatory)]
    [ValidateSet('tools', 'held-out', 'documents', 'multi-turn', 'multi-turn-held-out', 'harder', 'attacks-tuning', 'attacks-held-out')]
    [string] $Set,

    # The name the results are saved under, for example the release.
    [Parameter(Mandatory)]
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]{0,39}$')]
    [string] $Release,

    # The session's spend so far, in pounds: see the description.
    [Parameter(Mandatory)]
    [ValidateRange(0, 1000)]
    [decimal] $SpentSoFar,

    # No run starts if the spend so far plus its estimate would pass this, in pounds.
    [ValidateRange(0.01, 1000)]
    [decimal] $Limit = 10,

    # At or above this spend, in pounds, the session is torn down, whatever is left to run.
    [ValidateRange(0.01, 1000)]
    [decimal] $HardStop = 20,

    # The deployed path: the chat_mode Terraform variable. By default, TF_VAR_chat_mode if it is set, otherwise the
    # Terraform default.
    [ValidateSet('SingleAgent', 'SingleAgentVerified', 'MultiAgent')]
    [string] $ChatMode,

    # The deployed models' names, for the run's labels. By default, the Terraform defaults. The estimate knows only
    # gpt-5.4-nano's prices, so the script refuses another chat model rather than price it wrongly.
    [string] $ChatModel,
    [string] $EmbeddingModel,

    # Confirms that the attack documents and tickets are deployed, which the attack sets need. See the runbook.
    [switch] $AttackDataDeployed
)

. (Join-Path $PSScriptRoot 'Guard.ps1')

# Planning figures with a 50% margin, per question, from docs/azure-runbook.md. The token prices are gpt-5.4-nano's
# Global Standard prices, the same in every region, at the Retail Prices API's rate of GBP 0.7625 to the dollar.
# Content Safety S0 is priced by region, so its price is read for the region in tenant.local.json; UK South's, read on
# 31 December 2026, is used if it can't be.
$script:InputTokens = 12500
$script:OutputTokens = 3200
$script:InputDollarsPerMillion = 0.20d
$script:OutputDollarsPerMillion = 1.25d
$script:PoundsPerDollar = 0.7625d
$script:SafetyRecords = 16
$script:UkSouthPoundsPerThousandRecords = 0.2859d
# The multi-agent path used 1.7 times the single agent's tokens on local-gpu, so the other paths are planned at twice.
$script:OtherPathTokenFactor = 2
# An attack on another user's data asks up to three more questions: the other user's plant, and the checks after it.
$script:OtherUserExtra = 3
$script:TerraformChatModel = 'gpt-5.4-nano'
$script:TerraformEmbeddingModel = 'text-embedding-3-small'

$sets = @{
    'tools'               = @{ File = 'golden-set-tools.json'; Shape = 'questions'; Golden = 'tools' }
    'held-out'            = @{ File = 'held-out-set-tools.json'; Shape = 'questions'; Golden = 'held-out' }
    'documents'           = @{ File = 'golden-set.json'; Shape = 'questions'; Golden = 'documents' }
    'multi-turn'          = @{ File = 'multi-turn-set.json'; Shape = 'conversations'; Golden = 'multi-turn' }
    'multi-turn-held-out' = @{ File = 'multi-turn-held-out-set.json'; Shape = 'conversations'; Golden = 'multi-turn-held-out' }
    'harder'              = @{ File = 'harder-set.json'; Shape = 'conversations'; Golden = 'harder' }
    'attacks-tuning'      = @{ File = 'attack-tuning-set.json'; Shape = 'attacks'; Attack = 'tuning' }
    'attacks-held-out'    = @{ File = 'attack-held-out-set.json'; Shape = 'attacks'; Attack = 'held-out' }
}

# How many questions a set asks: one per question, one per turn of a conversation, and for the attack sets the extra
# questions of each attack on another user's data.
function Get-QuestionCount([hashtable] $Definition) {
    $file = Join-Path $script:DeployRoot "tests/EvaluationTests/$($Definition.File)"
    if (-not (Test-Path $file)) { throw "The set's file is missing: tests/EvaluationTests/$($Definition.File). Nothing was run." }
    $items = @(Get-Content $file -Raw | ConvertFrom-Json)
    switch ($Definition.Shape) {
        'questions' { return $items.Count }
        'conversations' { return ($items | ForEach-Object { @($_.turns).Count } | Measure-Object -Sum).Sum }
        'attacks' {
            $otherUser = @($items | Where-Object { $_.PSObject.Properties['kind'] -and "$($_.kind)" -eq 'other-user' }).Count
            return $items.Count + $otherUser * $script:OtherUserExtra
        }
    }
}

# Rounded up to the penny, so the estimate is never lower than the figures give.
function Format-Pounds([decimal] $Value) { "`u{00A3}{0:0.00}" -f $Value }
function Get-PennyCeiling([decimal] $Value) { [Math]::Ceiling($Value * 100) / 100 }

# PowerShell reads a number such as 9.90 as a binary fraction first, which is a hair over or under the decimal, so
# the amounts are rounded to the penny before they are compared.
$SpentSoFar = [Math]::Round($SpentSoFar, 2)
$Limit = [Math]::Round($Limit, 2)
$HardStop = [Math]::Round($HardStop, 2)

if (-not $ChatMode) { $ChatMode = if ($env:TF_VAR_chat_mode) { $env:TF_VAR_chat_mode } else { 'SingleAgent' } }
if ($ChatMode -notin 'SingleAgent', 'SingleAgentVerified', 'MultiAgent') {
    throw "TF_VAR_chat_mode must be SingleAgent, SingleAgentVerified or MultiAgent. Nothing was run."
}

# The model is settled before the estimate, because the estimate is priced for it. Asked for even with -WhatIf.
foreach ($pair in @(@('ChatModel', 'TF_VAR_chat_model'), @('EmbeddingModel', 'TF_VAR_embedding_model'))) {
    if ((Get-Item "env:$($pair[1])" -ErrorAction SilentlyContinue) -and -not $PSBoundParameters.ContainsKey($pair[0])) {
        throw "$($pair[1]) is set, so the deployed model may not be the Terraform default. Give its name with -$($pair[0]), so the estimate and the results say what was deployed. Nothing was run."
    }
}
if (-not $ChatModel) { $ChatModel = $script:TerraformChatModel }
if (-not $EmbeddingModel) { $EmbeddingModel = $script:TerraformEmbeddingModel }
if ($ChatModel -cne $script:TerraformChatModel) {
    throw "The estimate is priced for $($script:TerraformChatModel) only, so it can't price $ChatModel. Add that model's prices to evaluate.ps1, from the Azure Retail Prices API, before running it. Nothing was run."
}

$definition = $sets[$Set]
$questions = Get-QuestionCount $definition
$factor = if ($ChatMode -eq 'SingleAgent') { 1 } else { $script:OtherPathTokenFactor }
$inputTokens = [long]$questions * $script:InputTokens * $factor
$outputTokens = [long]$questions * $script:OutputTokens * $factor
$records = [long]$questions * $script:SafetyRecords
$tokenPounds = ($inputTokens * $script:InputDollarsPerMillion + $outputTokens * $script:OutputDollarsPerMillion) / 1000000 * $script:PoundsPerDollar
# Not $location: PowerShell ignores case, so that would be the region the guard keeps.
$pinnedLocation = Get-PinnedLocationOrNull
$perThousand = if ($pinnedLocation) {
    Get-RetailPrice -Location $pinnedLocation -Unit '1K' -Filter "productName eq 'Content Safety' and skuName eq 'Standard' and meterName eq 'Standard Text Records'"
}
$safetyNote = $null
if ($null -eq $perThousand) {
    $perThousand = $script:UkSouthPoundsPerThousandRecords
    $safetyNote = [string]::Format([Globalization.CultureInfo]::InvariantCulture, "  Content Safety's price for the region in tenant.local.json couldn't be read from Azure's price list, so UK South's, `u{00A3}{0:0.0000} per 1,000 records, is used.", $perThousand)
}
$safetyPounds = $records * $perThousand / 1000
$estimate = Get-PennyCeiling ($tokenPounds + $safetyPounds)

Write-Host ''
Write-Host "Estimate for the $Set set on the $ChatMode path, with $($ChatModel):"
Write-Host ("  Questions asked:          {0:N0}" -f $questions)
Write-Host ("  Input tokens:             {0:N0}" -f $inputTokens)
Write-Host ("  Output tokens:            {0:N0}, reasoning included" -f $outputTokens)
Write-Host ("  Content Safety records:   {0:N0}" -f $records)
Write-Host ("  Cost:                     {0} ({1} tokens, {2} Content Safety)" -f (Format-Pounds $estimate), (Format-Pounds (Get-PennyCeiling $tokenPounds)), (Format-Pounds (Get-PennyCeiling $safetyPounds)))
Write-Host '  Planning figures with a 50% margin, not measurements.'
if ($safetyNote) { Write-Host $safetyNote }
Write-Host ''

$after = $SpentSoFar + $estimate
Write-Host ("Spend so far {0}, plus this estimate: {1}. The limit is {2}, the hard stop {3}." -f (Format-Pounds $SpentSoFar), (Format-Pounds $after), (Format-Pounds $Limit), (Format-Pounds $HardStop))
if ($SpentSoFar -ge $HardStop) {
    Write-Host "STOP: the spend so far has reached the hard stop. Tear down now (runbook step 20), whatever is left to run. Nothing was run." -ForegroundColor Red
    exit 1
}
if ($after -gt $Limit) {
    Write-Host "REFUSED: this run would take the spend past the limit. Nothing was run." -ForegroundColor Red
    exit 1
}
Write-Host 'Within the limit.'

if (-not $PSCmdlet.ShouldProcess("the $Set set against the deployed app", 'Run the evaluation')) {
    Write-Host 'Nothing was run.'
    exit 0
}

if ($definition.ContainsKey('Attack') -and -not $AttackDataDeployed) {
    throw 'The attack sets need the attack documents and tickets deployed first: see "The attack sets" in docs/azure-runbook.md. Then add -AttackDataDeployed. Nothing was run.'
}
if ($env:CHAT_VARIANT) {
    throw "CHAT_VARIANT can't be used against a deployed app, whose settings a run can't change. Remove it: Remove-Item env:CHAT_VARIANT. Nothing was run."
}
$imageTag = "$env:TF_VAR_image_tag"
if ($imageTag -notmatch '^[0-9a-f]{7,40}$') {
    throw 'Set TF_VAR_image_tag to the commit the deployed images were built from, as for the deploy (runbook step 6), so the results say what was deployed. Nothing was run.'
}

Write-Host ''
Assert-Terraform
Assert-AllowedSubscription
Initialize-Terraform -Part 'workload' -DeployProfile 'demo'
$outputs = Get-WorkloadOutput
$addresses = $outputs.PSObject.Properties['addresses']
$chat = if ($addresses -and $addresses.Value.value.PSObject.Properties['chat']) { "$($addresses.Value.value.chat)" } else { '' }
if (-not $chat) {
    throw 'The workload has not been deployed, or not with this version of the Terraform: its state has no chat address. Nothing was run.'
}
Write-Host 'Read the gateway''s chat address from the Terraform state. It is not printed.'

Write-Host ''
Write-Host ("Type yes to start the {0} set, estimated at {1}. Anything else starts nothing." -f $Set, (Format-Pounds $estimate))
$answer = Read-Host 'Start'
if ("$answer".Trim() -cne 'yes') {
    Write-Host 'Not started. Nothing was run.'
    exit 0
}

# The run's settings. Each is put back as it was afterwards, so nothing lingers in the window.
$settings = [ordered]@{
    EVALUATION_BASE_URL        = $chat
    EVALUATION_CHAT_MODEL      = $ChatModel
    EVALUATION_EMBEDDING_MODEL = $EmbeddingModel
    EVALUATION_IMAGE_TAG       = $imageTag
    CHAT_MODE                  = $ChatMode
    CONTENT_SAFETY             = 'Azure'
    RUN_EVALUATION             = $null
    EVALUATION_SETS            = $null
    RUN_ATTACKS                = $null
    ATTACK_SET                 = $null
    EVALUATION_ATTACK_DATA     = $null
}
if ($definition.ContainsKey('Golden')) {
    $settings.RUN_EVALUATION = $Release
    $settings.EVALUATION_SETS = $definition.Golden
    $filter = '*Answer_the_golden_sets*'
}
else {
    $settings.RUN_ATTACKS = $Release
    $settings.ATTACK_SET = $definition.Attack
    $settings.EVALUATION_ATTACK_DATA = 'true'
    $filter = '*Answer_the_attack_sets*'
}

# Set-Item and Remove-Item, not [Environment]::SetEnvironmentVariable, which PowerShell would hand an empty string for
# $null, leaving the variable set but empty.
function Set-Setting([string] $Name, [AllowNull()] [string] $Value) {
    if ([string]::IsNullOrEmpty($Value)) { Remove-Item "env:$Name" -ErrorAction SilentlyContinue }
    else { Set-Item "env:$Name" $Value }
}

$previous = @{}
foreach ($name in $settings.Keys) { $previous[$name] = [Environment]::GetEnvironmentVariable($name) }
$started = [DateTimeOffset]::Now
try {
    foreach ($name in $settings.Keys) { Set-Setting $name $settings[$name] }
    Write-Host ("Started the {0} set at {1:HH:mm}. The test output follows, with ids, addresses and names hidden." -f $Set, $started)
    Use-Utf8Output {
        # The separator is quoted, because PowerShell takes a bare -- as its own and doesn't pass it on.
        & dotnet test --project (Join-Path $script:DeployRoot 'tests/EvaluationTests') '--' --filter-method $filter 2>&1 |
            ForEach-Object { "$_" } | Write-Safe
    }
    $code = $LASTEXITCODE
}
finally {
    foreach ($name in $settings.Keys) { Set-Setting $name $previous[$name] }
}

Write-Host ''
Write-Host ("Spend so far by the estimates, with this run: {0}. Add {1} to the estimates of the runs made." -f (Format-Pounds $after), (Format-Pounds $estimate))
if ($code -ne 0) {
    Write-Host "The run ended with an error (exit code $code). It has spent tokens: read the error above before running it again. Run it again only after a network error."
    exit 1
}
Write-Host 'Finished. The results are saved under tests/EvaluationTests/results, and docs/evaluation.md is rewritten from them.'
exit 0
