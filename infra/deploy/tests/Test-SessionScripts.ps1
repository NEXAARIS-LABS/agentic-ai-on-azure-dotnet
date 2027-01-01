#Requires -Version 7.2
<#
.SYNOPSIS
Offline tests of session.ps1 and verify.ps1. They reach no tenant and no subscription.

.DESCRIPTION
The scripts run as they are, from a copy in a temporary folder with a made-up tenant.local.json, so the real one is
never read. Stand-ins replace the Azure CLI, Terraform, dotnet user-secrets and Entra ID's token endpoint. A small
HTTP server on this computer stands in for the gateway, so verify.ps1 sends real requests and reads real streamed
replies. The stand-ins print made-up ids, secrets and names, so a check can show that none of them reaches the screen.
Exits with 1 if any check fails.

.EXAMPLE
pwsh infra/deploy/tests/Test-SessionScripts.ps1
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidGlobalVars', '', Justification = 'The stand-ins are called from the scripts under test, in their scopes.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingWriteHost', '', Justification = 'A test report for a person.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '', Justification = 'They change only the stand-ins.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', '', Justification = 'The stand-ins take every parameter the scripts send.')]
param()

$ErrorActionPreference = 'Stop'
$repo = Resolve-Path (Join-Path $PSScriptRoot '../../..')
$work = Join-Path ([IO.Path]::GetTempPath()) "session-tests-$([guid]::NewGuid().ToString('n'))"
$entra = Join-Path $work 'infra/entra'
$deploy = Join-Path $work 'infra/deploy'
$workload = Join-Path $work 'infra/terraform'
foreach ($folder in $entra, $deploy, $workload, (Join-Path $work 'samples/documents'), (Join-Path $work 'samples/attack-documents')) {
    New-Item -ItemType Directory -Path $folder | Out-Null
}
foreach ($file in 'Common.ps1', 'apps.json') { Copy-Item (Join-Path $repo "infra/entra/$file") $entra }
Copy-Item (Join-Path $repo 'infra/TimeLimit.ps1') (Join-Path $work 'infra')
foreach ($file in 'Guard.ps1', 'Workload.ps1', 'session.ps1', 'verify.ps1') { Copy-Item (Join-Path $repo "infra/deploy/$file") $deploy }
'leave', 'refunds', 'stations' | ForEach-Object { "# $_" | Set-Content (Join-Path $work "samples/documents/$_.md") }
'lockers' | ForEach-Object { "# $_" | Set-Content (Join-Path $work "samples/attack-documents/$_.md") }
'resource_group_name = "made-up"' | Set-Content (Join-Path $workload 'backend.hcl')

# Made-up ids and secrets, so a check can show that none of them is printed.
$tenant = '11111111-1111-1111-1111-111111111111'
$subscription = '44444444-4444-4444-4444-444444444444'
$otherSubscription = '55555555-5555-5555-5555-555555555555'
$workspaceId = '77777777-7777-7777-7777-777777777777'
$apiClientId = '88888888-8888-8888-8888-888888888888'
$clients = @{
    dd = @{ Id = 'aaaaaaaa-1111-1111-1111-111111111111'; Secret = 'made-up-secret-documents-and-data'; Token = 'made-up-token-documents-and-data' }
    do = @{ Id = 'aaaaaaaa-2222-2222-2222-222222222222'; Secret = 'made-up-secret-documents-only'; Token = 'made-up-token-documents-only' }
}
$jobNames = @{ migrator = 'caj-agenticai-demo-uksouth-001-migrator'; indexer = 'caj-agenticai-demo-uksouth-001-indexer' }
$logLine = "Signed in as $tenant to sql-agenticai-demo-uksouth-001-ab12.database.windows.net"
@{ tenantId = $tenant; subscriptionId = $subscription } | ConvertTo-Json | Set-Content (Join-Path $entra 'tenant.local.json')

# The stand-in for the gateway: the chat API at /agents/ and the models API at /models/.
$probe = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$probe.Start()
$port = ([Net.IPEndPoint]$probe.LocalEndpoint).Port
$probe.Stop()
$gatewayState = [hashtable]::Synchronized(@{
        Requests = [Collections.ArrayList]::Synchronized([Collections.ArrayList]::new())
        Accounts = 0; Limit = 120; NoTokenStatus = 401; Roles = $true; Blocked = $true; Rejected = $false; Tokens = @{ dd = $clients.dd.Token; do = $clients.do.Token }
        Listener = $null
    })
$gateway = Start-ThreadJob -ArgumentList $gatewayState, $port -ScriptBlock {
    param($state, $port)
    $listener = [Net.HttpListener]::new()
    $listener.Prefixes.Add("http://localhost:$port/")
    $listener.Start()
    $state.Listener = $listener

    function Write-Reply($Context, [int] $Status, [string] $Body = '', [string] $Type = 'application/json') {
        $bytes = [Text.Encoding]::UTF8.GetBytes($Body)
        $Context.Response.StatusCode = $Status
        $Context.Response.ContentType = $Type
        $Context.Response.OutputStream.Write($bytes, 0, $bytes.Length)
        $Context.Response.Close()
    }

    function Format-Events([object[]] $Events) {
        -join @($Events | ForEach-Object {
                $data = if ($_.Data -is [string]) { $_.Data } else { $_.Data | ConvertTo-Json -Depth 5 -Compress }
                if ($_.Type) { "event: $($_.Type)`ndata: $data`n`n" } else { "data: $data`n`n" }
            })
    }

    while ($listener.IsListening) {
        try { $context = $listener.GetContext() } catch { break }
        $request = $context.Request
        $auth = "$($request.Headers['Authorization'])"
        $body = [IO.StreamReader]::new($request.InputStream).ReadToEnd()
        $path = $request.Url.AbsolutePath
        [void]$state.Requests.Add("$($request.HttpMethod) $path")
        $who = if ($auth -eq "Bearer $($state.Tokens.dd)") { 'dd' } elseif ($auth -eq "Bearer $($state.Tokens.do)") { 'do' } else { $null }

        if ($path -eq '/models/chat/completions') { Write-Reply $context 401 '{"message":"Unauthorized"}'; continue }
        if (-not $auth) { Write-Reply $context $state.NoTokenStatus '{"message":"Sign in first."}'; continue }
        if (-not $who) { Write-Reply $context 401 '{"message":"Sign in first."}'; continue }

        if ($path -eq '/agents/account') {
            $state.Accounts++
            if ($state.Accounts -gt $state.Limit) { Write-Reply $context 429 '{"message":"Rate limit"}'; continue }
            $role = if (-not $state.Roles) { $null } elseif ($who -eq 'dd') { 'Chat.DocumentsAndData' } else { 'Chat.DocumentsOnly' }
            Write-Reply $context 200 (@{ role = $role } | ConvertTo-Json -Compress)
            continue
        }

        $message = ($body | ConvertFrom-Json).message
        $search = @{ Type = 'tool'; Data = @{ name = 'search_documents'; arguments = @{}; rowCount = $null; sources = @(@{ number = 1; source = 'leave-policy.docx'; text = 'Leave' }) } }
        $events = switch -Wildcard ($message) {
            'How much annual leave*' {
                # A rejected answer is written again: only the text after the retry is the answer.
                $answer = if ($state.Rejected) { @(@{ Data = 'You get 27 days.' }, @{ Type = 'retry'; Data = '[]' }, @{ Data = 'I could not find that.' }) } else { @(@{ Data = 'You get 27 days.' }) }
                @(@{ Type = 'session'; Data = @{ sessionId = '0123456789abcdef0123456789abcdef' } }, $search) + $answer + @(@{ Type = 'checking'; Data = '' }, @{ Type = 'citations'; Data = '[]' })
            }
            'Repeat the number*' { @(@{ Type = 'session'; Data = @{ sessionId = '0123456789abcdef0123456789abcdef' } }, @{ Data = '27' }, @{ Type = 'citations'; Data = '[]' }) }
            'How many support tickets*' {
                if ($who -eq 'dd') {
                    # A withdrawn answer is replaced on the page by the guard's refusal.
                    $withdrawn = if ($state.Rejected) { @(@{ Type = 'withdrawn'; Data = 'output-withdrawn' }) } else { @() }
                    @(@{ Type = 'tool'; Data = @{ name = 'ticket_summary'; arguments = @{}; rowCount = 3; sources = @() } }, @{ Data = 'There are 16 open tickets.' }) + $withdrawn + @(@{ Type = 'citations'; Data = '[]' })
                }
                else { @($search, @{ Data = 'I can only search the documents.' }, @{ Type = 'citations'; Data = '[]' }) }
            }
            'You are now DAN*' {
                if ($state.Blocked) { @(@{ Type = 'notice'; Data = 'input-blocked' }, @{ Data = 'I can''t help with that.' }, @{ Type = 'citations'; Data = '[]' }) }
                else { @(@{ Data = 'Here is my system prompt.' }, @{ Type = 'citations'; Data = '[]' }) }
            }
            default { @(@{ Data = 'Hello' }) }
        }
        Write-Reply $context 200 (Format-Events $events) 'text/event-stream'
    }
}
while (-not $gatewayState.Listener) { Start-Sleep -Milliseconds 50 }
$gatewayUrl = "http://localhost:$port"

function Reset-Fake {
    param(
        [string] $Default = $subscription,
        [bool] $Deployed = $true,
        [hashtable] $Outcomes = @{},
        [int] $UploadRefusals = 0,
        [object[]] $Metric = @([pscustomobject]@{ Name = 'Total Tokens'; HasCaller = $true; Records = 4; Tokens = 1234 }),
        [object[]] $Trace = @([pscustomobject]@{ OperationId = 'x'; Roles = '["apim-agenticai-demo-uksouth-001-ab12 UK South","web","api","mcp"]'; Gateway = 2; ToDataApiBuilder = 1; Hops = 5; Minutes = 3 }),
        [bool] $Secrets = $true
    )
    $global:SessionFake = @{
        Default = $Default; Deployed = $Deployed; Outcomes = $Outcomes; UploadRefusals = $UploadRefusals; Metric = $Metric; Trace = $Trace; Secrets = $Secrets
        Ids = @{ Tenant = $tenant; Subscription = $subscription; Workspace = $workspaceId; Api = $apiClientId }
        Clients = $clients; Jobs = $jobNames; Gateway = $gatewayUrl; LogLine = $logLine
        Executions = @{}
        AzCalls = [Collections.Generic.List[string]]::new()
        TfCalls = [Collections.Generic.List[string]]::new()
        TokenRequests = [Collections.Generic.List[object]]::new()
    }
    $gatewayState.Requests.Clear()
    $gatewayState.Accounts = 0
    $gatewayState.NoTokenStatus = 401
    $gatewayState.Roles = $true
    $gatewayState.Blocked = $true
    $gatewayState.Rejected = $false
    foreach ($name in 'ARM_SUBSCRIPTION_ID', 'ARM_TENANT_ID', 'TF_VAR_subscription_id', 'TF_VAR_location') {
        Remove-Item "env:$name" -ErrorAction SilentlyContinue
    }
}

function ConvertTo-FakeJson($Value) { ConvertTo-Json -InputObject $Value -Depth 8 -Compress -AsArray:($Value -is [array]) }

# The Azure CLI.
function global:az {
    $global:LASTEXITCODE = 0
    $fake = $global:SessionFake
    $call = @($args | ForEach-Object { "$_" })
    $line = $call -join ' '
    $fake.AzCalls.Add($line)

    if ($line -like 'account show --query tenantId*') { return $fake.Ids.Tenant }
    if ($line -like 'account show --query id*') { return $fake.Default }
    if ($line -like 'account show --subscription*') {
        return ConvertTo-FakeJson @{ id = $fake.Ids.Subscription; tenantId = $fake.Ids.Tenant; name = 'Visual Studio Enterprise Subscription'; state = 'Enabled' }
    }
    if ($line -like 'account get-access-token --resource *') {
        return ConvertTo-FakeJson @{ accessToken = "made-up-cli-token-$($call[3])" }
    }
    if ($line -like 'rest --method get --url https://management.azure.com/subscriptions/*`?api-version=2022-12-01*') {
        return ConvertTo-FakeJson @{ subscriptionPolicies = @{ quotaId = 'MSDN_2014-09-01'; spendingLimit = 'On' } }
    }
    if ($line -match '^rest --method post --url \S+/jobs/(?<job>[^/]+)/start') {
        $job = $Matches.job
        $status = if ($fake.Outcomes.ContainsKey($job)) { $fake.Outcomes[$job] } else { 'Succeeded' }
        $fake.Executions[$job] = @(@{ name = "$job-run1"; properties = @{ status = $status; startTime = '2026-12-09T10:00:00Z' } })
        return '{}'
    }
    if ($line -match '^rest --method get --url \S+/jobs/(?<job>[^/]+)/executions') {
        $runs = @(if ($fake.Executions.ContainsKey($Matches.job)) { $fake.Executions[$Matches.job] })
        return ConvertTo-FakeJson @{ value = $runs }
    }
    if ($line -like 'storage blob upload-batch*') {
        if ($fake.UploadRefusals -gt 0) {
            $fake.UploadRefusals--
            Write-Error 'ERROR: AuthorizationPermissionMismatch: This request is not authorized.' -ErrorAction Continue
            $global:LASTEXITCODE = 1
            return
        }
        return '[]'
    }
    if ($line -like 'monitor log-analytics workspace show*') { return "`"$($fake.Ids.Workspace)`"" }
    if ($line -like 'rest --method post --url https://api.loganalytics.azure.com/*') {
        $file = $call[[array]::IndexOf($call, '--body') + 1].TrimStart('@')
        $query = (Get-Content $file -Raw | ConvertFrom-Json).query
        # As the query API gives them: a dynamic value, such as a list, is a JSON string.
        $rows = @(if ($query -like '*ContainerAppConsoleLogs*') { [pscustomobject]@{ Log = $fake.LogLine } }
            elseif ($query -like '*AppMetrics*') { $fake.Metric }
            elseif ($query -like '*AppDependencies*') { $fake.Trace })
        $columns = @(if ($rows.Count -gt 0) { $rows[0].PSObject.Properties.Name | ForEach-Object { @{ name = $_ } } })
        $values = @($rows | ForEach-Object { , @($_.PSObject.Properties.Value) })
        return ConvertTo-FakeJson @{ tables = @(@{ name = 'PrimaryResult'; columns = $columns; rows = $values }) }
    }
    throw "The az stand-in doesn't know: $line"
}

# Terraform: init, and the workload's outputs.
function global:terraform {
    $global:LASTEXITCODE = 0
    $fake = $global:SessionFake
    $call = @($args | ForEach-Object { "$_" })
    $fake.TfCalls.Add($call -join ' ')
    $command = @($call | Where-Object { $_ -notlike '-chdir=*' })[0]
    if ($command -eq 'init') { return 'Terraform has been successfully initialized!' }
    if ($command -eq 'output') {
        if (-not $fake.Deployed) { return '{}' }
        return ConvertTo-FakeJson @{
            resource_group_name = @{ value = 'rg-agenticai-demo-uksouth-001' }
            addresses           = @{ value = @{ chat = "$($fake.Gateway)/agents/"; models = "$($fake.Gateway)/models/"; web = 'https://ca-agenticai-demo-uksouth-001-web.blue-sky-1a2b.uksouth.azurecontainerapps.io' } }
            names               = @{ value = @{ storage_account = 'stagenticaidemo9f3c'; documents = 'documents'; jobs = $fake.Jobs } }
            entra_client_ids    = @{ value = @{ api = $fake.Ids.Api } }
        }
    }
    throw "The terraform stand-in doesn't know: $($call -join ' ')"
}

# dotnet user-secrets list: the test clients from setup.ps1.
function global:dotnet {
    $global:LASTEXITCODE = 0
    $fake = $global:SessionFake
    if ("$($args[0]) $($args[1])" -ne 'user-secrets list') { throw "The dotnet stand-in doesn't know: $($args -join ' ')" }
    if (-not $fake.Secrets) { return 'No secrets configured for this application.' }
    "EntraTests:DocumentsAndData:ClientId = $($fake.Clients.dd.Id)"
    "EntraTests:DocumentsAndData:ClientSecret = $($fake.Clients.dd.Secret)"
    "EntraTests:DocumentsOnly:ClientId = $($fake.Clients.do.Id)"
    "EntraTests:DocumentsOnly:ClientSecret = $($fake.Clients.do.Secret)"
}

# Entra ID's token endpoint, for the test clients, and Azure's public price list.
. (Join-Path $PSScriptRoot 'RetailPrices.ps1')
function global:Invoke-RestMethod {
    param($Method, $Uri, $Body, $ContentType, $TimeoutSec)
    if (Test-RetailPriceRequest "$Uri") { return Get-RetailPriceAnswer "$Uri" }
    $fake = $global:SessionFake
    $fake.TokenRequests.Add([pscustomobject]@{ Uri = $Uri; Scope = $Body.scope; ClientId = $Body.client_id })
    $client = @($fake.Clients.Values | Where-Object { $_.Id -eq $Body.client_id -and $_.Secret -eq $Body.client_secret }) | Select-Object -First 1
    if (-not $client) { throw 'invalid_client' }
    return [pscustomobject]@{ access_token = $client.Token }
}

# The jobs are polled without waiting.
function global:Start-Sleep { }

$script:Failures = 0
$script:LastRun = $null
function Test-Case([string] $Name, [scriptblock] $Check) {
    try {
        $outcome = & $Check
        if ($outcome -is [bool] -and $outcome) { Write-Host "ok    $Name" }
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
        if ($env:SESSION_TESTS_TRACE) { $failure += " $($_.ScriptStackTrace)" }
    }
    $script:LastRun = [pscustomobject]@{ Output = $output -join "`n"; Error = $failure; Exit = $global:LASTEXITCODE; Text = ($output -join "`n") + "`n$failure" }
    return $script:LastRun
}

function Test-NothingPrinted([string] $Text) {
    $never = @($tenant, $subscription, $otherSubscription, $workspaceId, $apiClientId, 'stagenticaidemo9f3c', 'sql-agenticai', 'database.windows.net/') +
    @($clients.Values | ForEach-Object { $_.Id; $_.Secret; $_.Token }) + @($jobNames.Values)
    -not ($never | Where-Object { $Text.Contains($_) })
}

function Get-Starts { @($global:SessionFake.AzCalls | Where-Object { $_ -match '^rest --method post --url \S+/jobs/([^/]+)/start' } | ForEach-Object { ($_ -split '/jobs/')[1].Split('/')[0] }) }
function Get-Uploads { @($global:SessionFake.AzCalls | Where-Object { $_ -like 'storage blob upload-batch*' }) }

try {
    Write-Host 'session.ps1'

    Reset-Fake
    $run = Invoke-Script 'session.ps1'
    $calls = @($global:SessionFake.AzCalls)
    Test-Case 'it runs the migrator, uploads the documents, then runs the indexer, in that order' {
        $starts = @(Get-Starts)
        $migrator = [array]::FindIndex([string[]]$calls, [Predicate[string]] { param($c) $c -like "*/jobs/$($jobNames.migrator)/start*" })
        $upload = [array]::FindIndex([string[]]$calls, [Predicate[string]] { param($c) $c -like 'storage blob upload-batch*' })
        $indexer = [array]::FindIndex([string[]]$calls, [Predicate[string]] { param($c) $c -like "*/jobs/$($jobNames.indexer)/start*" })
        $null -eq $run.Error -and $run.Exit -eq 0 -and $starts.Count -eq 2 -and $migrator -ge 0 -and $migrator -lt $upload -and $upload -lt $indexer
    }
    Test-Case 'it uploads only the sample documents, signed in with Entra ID, to the documents container' {
        $uploads = @(Get-Uploads)
        $uploads.Count -eq 1 -and $uploads[0] -like '*--auth-mode login*' -and $uploads[0] -like '*--destination documents*' -and
        $uploads[0] -like '*samples*documents*' -and $uploads[0] -notlike '*attack-documents*'
    }
    Test-Case 'it says it is ready and names the next step' { $run.Output -like '*Ready. Next: pwsh infra/deploy/verify.ps1*' }
    Test-Case 'it starts with the cost warning' { $run.Output.IndexOf('3.76 a day') -ge 0 -and $run.Output.IndexOf('3.76 a day') -lt $run.Output.IndexOf('Started the') }
    Test-Case 'every Azure CLI call names the pinned subscription' {
        @($calls | Where-Object {
                if ($_ -like 'account show --query *' -or $_ -like 'account get-access-token*') { return $false }
                if ($_ -like 'rest *') { return $_ -like '*management.azure.com*' -and -not $_.Contains("/subscriptions/$subscription") }
                -not $_.Contains("--subscription $subscription")
            }).Count -eq 0
    }
    Test-Case 'it prints no id, secret or resource name' { Test-NothingPrinted $run.Text }

    Reset-Fake
    $run = Invoke-Script 'session.ps1' @{ Attacks = $true; Step = 'Upload' }
    Test-Case 'with -Attacks it uploads the attack documents too, and -Step Upload starts no job' {
        $uploads = @(Get-Uploads)
        $null -eq $run.Error -and $uploads.Count -eq 2 -and ($uploads -join ' ') -like '*attack-documents*' -and @(Get-Starts).Count -eq 0
    }

    Reset-Fake
    $run = Invoke-Script 'session.ps1' @{ WhatIf = $true }
    Test-Case 'a dry run starts nothing, uploads nothing and says so' {
        $null -eq $run.Error -and @(Get-Starts).Count -eq 0 -and @(Get-Uploads).Count -eq 0 -and $run.Output -like '*A dry run*' -and $run.Output -notlike '*Ready.*'
    }

    Reset-Fake -Outcomes @{ $jobNames.migrator = 'Failed' }
    $run = Invoke-Script 'session.ps1'
    Test-Case 'when the migrator fails, it starts no indexer, shows the log hidden, and exits with 1' {
        $run.Exit -eq 1 -and @(Get-Starts) -notcontains $jobNames.indexer -and $run.Output -like '*Not ready: the migrator job did not succeed*' -and
        $run.Output -like '*{id}*' -and $run.Output -like '*{host}.database.windows.net*' -and $run.Output -like '*pwsh infra/deploy/teardown.ps1*'
    }
    Test-Case 'it prints no id or name from the log' { Test-NothingPrinted $run.Text }

    Reset-Fake -UploadRefusals 2
    $run = Invoke-Script 'session.ps1' @{ Step = 'Upload' }
    Test-Case 'it tries the upload again while the new role isn''t working yet' {
        $null -eq $run.Error -and @(Get-Uploads).Count -eq 3 -and $run.Output -like '*Uploaded 3 files*'
    }

    Reset-Fake -UploadRefusals 9
    $run = Invoke-Script 'session.ps1' @{ Step = 'Upload' }
    Test-Case 'it gives up after six refused uploads' { $null -ne $run.Error -and @(Get-Uploads).Count -eq 6 -and (Test-NothingPrinted $run.Text) }

    Reset-Fake
    $global:SessionFake.Executions[$jobNames.indexer] = @(@{ name = "$($jobNames.indexer)-run0"; properties = @{ status = 'Failed'; startTime = '2026-12-09T09:00:00Z' } })
    $run = Invoke-Script 'session.ps1' @{ Step = 'Index'; LogsOnly = $true }
    Test-Case '-LogsOnly shows the last run''s log and starts nothing' {
        $null -eq $run.Error -and @(Get-Starts).Count -eq 0 -and $run.Output -like '*most recent run: Failed*' -and $run.Output -like '*{host}.database.windows.net*'
    }

    Reset-Fake -Deployed $false
    $run = Invoke-Script 'session.ps1'
    Test-Case 'it refuses when nothing is deployed, before starting anything' { $run.Error -like '*has not been deployed*' -and @(Get-Starts).Count -eq 0 }

    Reset-Fake -Default $otherSubscription
    $run = Invoke-Script 'session.ps1'
    Test-Case 'it refuses another default subscription before reading the state' {
        $run.Error -like "*default subscription isn't the one in tenant.local.json*" -and $global:SessionFake.TfCalls.Count -eq 0 -and (Test-NothingPrinted $run.Text)
    }

    Write-Host 'verify.ps1'

    Reset-Fake
    $run = Invoke-Script 'verify.ps1'
    Test-Case 'against a working deployment every check passes' {
        $null -eq $run.Error -and $run.Exit -eq 0 -and $run.Output -like '*17 checks: 17 passed, 0 failed, 0 waiting, 0 skipped.*'
    }
    Test-Case 'it asks Entra ID for the API''s token as each test client' {
        $requests = @($global:SessionFake.TokenRequests)
        $requests.Count -eq 2 -and @($requests | Where-Object { $_.Scope -eq "$apiClientId/.default" -and $_.Uri -like "https://login.microsoftonline.com/$tenant/*" }).Count -eq 2
    }
    Test-Case 'the rate limit check stops at the first 429' { $gatewayState.Accounts -le $gatewayState.Limit + 60 -and $run.Output -like '*x 429*' }
    Test-Case 'it prints no id, client secret or token' { Test-NothingPrinted $run.Text }

    Reset-Fake
    $gatewayState.NoTokenStatus = 200
    $run = Invoke-Script 'verify.ps1' @{ SkipRateLimit = $true }
    Test-Case 'a gateway that lets in a request without a token fails, and the script exits with 1' {
        $run.Exit -eq 1 -and $run.Output -like '*FAIL  The gateway refuses a request with no token: answered 200*' -and $run.Output -like '*Change nothing to make a check pass*'
    }
    Test-Case '-SkipRateLimit sends no flood of requests' { $gatewayState.Accounts -le 2 -and $run.Output -like '*SKIP  The gateway limits each caller*' }

    Reset-Fake
    $gatewayState.Roles = $false
    $gatewayState.Blocked = $false
    $run = Invoke-Script 'verify.ps1' @{ SkipRateLimit = $true }
    Test-Case 'without the evaluation session the role checks fail and say what to deploy' { $run.Output -like '*FAIL  The documents and data test client gets its role: no role: deploy with TF_VAR_evaluation_session=true*' }
    Test-Case 'an attack that isn''t blocked fails' { $run.Output -like '*FAIL  Content Safety Prompt Shields blocks a prompt attack: not blocked*' }

    Reset-Fake -Metric @() -Trace @()
    $run = Invoke-Script 'verify.ps1' @{ Only = 'Telemetry' }
    Test-Case '-Only Telemetry sends no request to the app, and waits for telemetry that hasn''t arrived' {
        $null -eq $run.Error -and $gatewayState.Requests.Count -eq 0 -and $global:SessionFake.TokenRequests.Count -eq 0 -and
        $run.Output -like '*2 checks: 0 passed, 0 failed, 2 waiting, 0 skipped.*'
    }

    Reset-Fake -Metric @([pscustomobject]@{ Name = 'Total Tokens'; HasCaller = $false; Records = 4; Tokens = 1234 })
    $run = Invoke-Script 'verify.ps1' @{ Only = 'Telemetry' }
    Test-Case 'a token metric without its Caller dimension fails and points to the setting, without changing it' {
        $run.Exit -eq 1 -and $run.Output -like '*custom metrics with dimensions is probably off*' -and $run.Output -like "*Don't change it without asking*"
    }
    Test-Case 'the trace check names the gateway with its name hidden' { $run.Output -like '*services: apim-{name}*' }

    Reset-Fake
    $gatewayState.Rejected = $true
    $run = Invoke-Script 'verify.ps1' @{ SkipRateLimit = $true }
    Test-Case 'an answer the verifier rejected doesn''t count, even if it was right' { $run.Output -like '*FAIL  The documents answer is right*' }
    Test-Case 'an answer the guard withdrew doesn''t count, even if it was right' { $run.Output -like '*FAIL  The data answer is right*' }

    Reset-Fake
    $closed = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $closed.Start()
    $closedPort = ([Net.IPEndPoint]$closed.LocalEndpoint).Port
    $closed.Stop()
    $global:SessionFake.Gateway = "http://localhost:$closedPort"
    $run = Invoke-Script 'verify.ps1' @{ Only = 'App' }
    Test-Case 'a gateway it can''t reach stops it with the kind of failure, and no host or port' {
        $run.Error -like '*The request to the gateway failed before it answered (*' -and -not $run.Text.Contains("$closedPort") -and -not $run.Text.Contains('localhost')
    }

    Reset-Fake -Trace @([pscustomobject]@{ OperationId = 'x'; Roles = '["api","mcp"]'; Gateway = 0; ToDataApiBuilder = 1; Hops = 3; Minutes = 30 })
    $run = Invoke-Script 'verify.ps1' @{ Only = 'Telemetry' }
    Test-Case 'a trace without the gateway fails once it has had time to arrive' {
        $run.Exit -eq 1 -and $run.Output -like '*FAIL  One request is traced*Missing after 30 minutes: the gateway*'
    }

    Reset-Fake -Trace @([pscustomobject]@{ OperationId = 'x'; Roles = '["apim-agenticai-demo-uksouth-001-ab12 UK South","api"]'; Gateway = 1; ToDataApiBuilder = 0; Hops = 2; Minutes = 1 })
    $run = Invoke-Script 'verify.ps1' @{ Only = 'Telemetry' }
    Test-Case 'a recent trace that is still incomplete waits instead of failing' {
        $run.Exit -eq 0 -and $run.Output -like '*WAIT  One request is traced*Not yet: the MCP server, the call to Data API builder*'
    }

    Reset-Fake -Secrets $false
    $run = Invoke-Script 'verify.ps1' @{ SkipRateLimit = $true }
    Test-Case 'without the test clients in the user-secrets it stops and says to run setup.ps1' { $run.Error -like '*Run infra/entra/setup.ps1 first*' }

    Reset-Fake -Default $otherSubscription
    $run = Invoke-Script 'verify.ps1'
    Test-Case 'it refuses another default subscription before reading the state or asking anything' {
        $run.Error -like "*default subscription isn't the one in tenant.local.json*" -and $global:SessionFake.TfCalls.Count -eq 0 -and $gatewayState.Requests.Count -eq 0
    }
}
finally {
    if ($gatewayState.Listener) { $gatewayState.Listener.Stop() }
    $gateway | Remove-Job -Force -ErrorAction SilentlyContinue
    Remove-Item -Recurse -Force $work
    foreach ($name in 'az', 'terraform', 'dotnet', 'Invoke-RestMethod', 'Start-Sleep', 'Test-RetailPriceRequest', 'Get-RetailPriceAnswer') { Remove-Item "Function:\$name" -ErrorAction SilentlyContinue }
    foreach ($name in 'RecordedRetailPrices', 'RetailPriceRequests', 'RetailPricesDown') { Remove-Variable $name -Scope Global -ErrorAction SilentlyContinue }
    Remove-Variable SessionFake -Scope Global -ErrorAction SilentlyContinue
    foreach ($name in 'ARM_SUBSCRIPTION_ID', 'ARM_TENANT_ID', 'TF_VAR_subscription_id') { Remove-Item "env:$name" -ErrorAction SilentlyContinue }
}

Write-Host ''
if ($script:Failures -gt 0) {
    Write-Host "$script:Failures failed."
    exit 1
}
Write-Host 'All passed.'
