#Requires -Version 7.2
<#
.SYNOPSIS
Shows the spend so far on the resources tagged app = agenticai, from Cost Management, and the spend so far for the
session's limits. Read-only.

.DESCRIPTION
Cost Management data lags actual use by several hours, sometimes a day, so its total is usually lower than the real
spend on the day of a session. For that reason the script also works out a floor from the clock: API Management Basic
v2 is billed by the hour from the apply, whatever else runs, at its price in the region in tenant.local.json, read from
Azure's public price list (GBP 0.157 in UK South when read on 31 December 2026). Given the apply's time (-AppliedAt) and the
estimates of the evaluation runs made (-RunEstimates, which evaluate.ps1 prints), it shows the spend so far for the
limits: the larger of the Cost Management total, and the floor plus those estimates. That is the figure evaluate.ps1
takes as -SpentSoFar.

It asks Cost Management's query API for the actual cost at the subscription scope, filtered by the tag app = agenticai
and grouped by service, from -Since until now. Cost Management counts whole days, so a day that started before -Since
is counted in full. Only resources that carried the tag while they ran are counted, and a new tag reaches Cost
Management only after its data is next refreshed.

It stops before reading anything unless the Azure CLI's tenant and default subscription are the ones in
infra/entra/tenant.local.json. It prints no id, domain, user name or resource name.

.EXAMPLE
pwsh infra/deploy/cost.ps1

.EXAMPLE
pwsh infra/deploy/cost.ps1 -AppliedAt '2026-12-10 10:05' -RunEstimates 0.22,0.10,0.24

.EXAMPLE
pwsh infra/deploy/cost.ps1 -Since 2026-12-01
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingWriteHost', '', Justification = 'Output for a person at a console.')]
[CmdletBinding()]
param(
    # The start of the period, in local time unless it says otherwise. By default, the start of today in UTC, the
    # day Cost Management counts in.
    [DateTimeOffset] $Since = [DateTimeOffset]::new([DateTime]::UtcNow.Date, [TimeSpan]::Zero),

    # When the apply started (runbook step 10), for the API Management floor.
    [DateTimeOffset] $AppliedAt,

    # The estimates, in pounds, of the evaluation runs made so far, as evaluate.ps1 printed them: a list, or numbers
    # separated by commas.
    [string[]] $RunEstimates = @()
)

. (Join-Path $PSScriptRoot 'Guard.ps1')

# Cost Management's query API, from its REST reference (API version 2026-06-01, read on 9 December 2026).
$script:CostApiVersion = '2026-06-01'
$script:Lag = 'Cost Management data lags actual use by several hours, sometimes a day. Its total is not the spend so far on the day of a session.'
$script:Portal = 'In the portal: Cost Management, Cost analysis, scope the subscription, add the filter Tag "app" = "agenticai", and group by service name.'

function Format-Money([decimal] $Value, [string] $Currency) {
    if ($Currency -eq 'GBP') { return "`u{00A3}{0:0.00}" -f $Value }
    return "{0:0.00} {1}" -f $Value, $Currency
}

# pwsh -File passes "0.22,0.10" as one argument, so the numbers are split here, and read as decimals, which keeps
# them exact.
$estimateValues = foreach ($piece in @($RunEstimates | ForEach-Object { "$_" -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })) {
    $value = [decimal]0
    if (-not [decimal]::TryParse($piece, [Globalization.NumberStyles]::Number, [Globalization.CultureInfo]::InvariantCulture, [ref]$value) -or $value -lt 0) {
        throw "-RunEstimates takes amounts in pounds, such as 0.22,0.10, not $piece. Nothing was read."
    }
    $value
}
$estimateValues = @($estimateValues)

if ($AppliedAt -and $AppliedAt -gt [DateTimeOffset]::Now) {
    throw 'The time given with -AppliedAt is in the future. Give the time step 10 started. Nothing was read.'
}
if ($Since -gt [DateTimeOffset]::Now) {
    throw 'The time given with -Since is in the future. Nothing was read.'
}

Assert-AllowedSubscription -Cleanup

# The floor from the clock: API Management's hours since the apply, at its price in the region in tenant.local.json,
# plus the estimates of the runs made. Without the price there is no floor, rather than one that may be too low.
$clock = $null
$hourly = $null
if ($AppliedAt) {
    $hourly = Get-ApiManagementHourlyPrice
    $hours = [decimal]([DateTimeOffset]::Now - $AppliedAt).TotalHours
    $estimates = [decimal]0
    foreach ($value in $estimateValues) { $estimates += [Math]::Round($value, 2) }
    if ($null -ne $hourly) {
        $floor = [Math]::Round($hours * $hourly, 2)
        $clock = $floor + $estimates
    }
}

$from = $Since.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")
$to = [DateTimeOffset]::UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")
$query = @{
    type       = 'ActualCost'
    timeframe  = 'Custom'
    timePeriod = @{ from = $from; to = $to }
    dataset    = @{
        granularity = 'None'
        aggregation = @{ totalCost = @{ name = 'PreTaxCost'; function = 'Sum' } }
        grouping    = @(@{ type = 'Dimension'; name = 'ServiceName' })
        filter      = @{ tags = @{ name = 'app'; operator = 'In'; values = @($script:Workload) } }
    }
}

# The body goes in a file, because on Windows az is a batch file, and cmd.exe misreads the quotes in JSON on its
# command line.
$url = "https://management.azure.com/subscriptions/$script:PinnedSubscription/providers/Microsoft.CostManagement/query?api-version=$script:CostApiVersion"
$body = New-TemporaryFile
$rows = [Collections.Generic.List[object]]::new()
$columns = @()
try {
    $query | ConvertTo-Json -Depth 8 -Compress | Set-Content -Path $body -Encoding utf8NoBOM
    $pages = 0
    while ($url -and $pages -lt 20) {
        $pages++
        try {
            $result = Invoke-Az -Tenant -Arguments @('rest', '--method', 'post', '--url', $url, '--headers', 'Content-Type=application/json', '--body', "@$body")
        }
        catch {
            Write-Host "Cost Management refused the query. $($_.Exception.Message)"
            Write-Host 'A 429 means it is throttling queries: wait a minute and try again.'
            Write-Host $script:Portal
            Write-Host $script:Lag
            if ($null -ne $clock) {
                Write-Host ("Spend so far by the clock and the estimates alone: {0}. Use the larger of this and the portal's total." -f (Format-Money $clock 'GBP'))
            }
            exit 1
        }
        $columns = @($result.properties.columns | ForEach-Object { "$($_.name)" })
        foreach ($row in @($result.properties.rows | Where-Object { $null -ne $_ })) { $rows.Add(@($row)) }
        $next = $result.properties.PSObject.Properties['nextLink']
        $url = if ($next -and $next.Value) { "$($next.Value)" } else { $null }
    }
}
finally {
    Remove-Item $body -Force -ErrorAction SilentlyContinue
}

# The cost column is PreTaxCost, as asked for; Cost on some billing accounts. Read by name, not position.
$costIndex = [Array]::IndexOf($columns, 'PreTaxCost')
if ($costIndex -lt 0) { $costIndex = [Array]::IndexOf($columns, 'Cost') }
$serviceIndex = [Array]::IndexOf($columns, 'ServiceName')
$currencyIndex = [Array]::IndexOf($columns, 'Currency')
if ($rows.Count -gt 0 -and ($costIndex -lt 0 -or $serviceIndex -lt 0)) {
    Write-Host "Cost Management answered in a form this script doesn't read: its columns were $($columns -join ', ')."
    Write-Host $script:Portal
    exit 1
}

$byService = [ordered]@{}
$currencies = [Collections.Generic.HashSet[string]]::new()
foreach ($row in $rows) {
    $service = "$($row[$serviceIndex])"
    if (-not $service) { $service = '(no service name)' }
    if (-not $byService.Contains($service)) { $byService[$service] = [decimal]0 }
    $byService[$service] += [decimal]$row[$costIndex]
    if ($currencyIndex -ge 0) { [void]$currencies.Add("$($row[$currencyIndex])") }
}
if ($currencies.Count -gt 1) {
    Write-Host "Cost Management gave more than one currency ($($currencies -join ', ')), so no total is shown. $script:Portal"
    exit 1
}
$currency = if ($currencies.Count -eq 1) { @($currencies)[0] } else { 'GBP' }
$total = [decimal]0
foreach ($value in $byService.Values) { $total += $value }

Write-Host ''
Write-Host ("Cost Management, resources tagged app = {0}, from {1:yyyy-MM-dd HH:mm} UTC to now:" -f $script:Workload, $Since.ToUniversalTime())
if ($byService.Count -eq 0) {
    Write-Host '  Nothing recorded yet.'
}
foreach ($service in $byService.Keys | Sort-Object { $byService[$_] } -Descending) {
    ("  {0,-32} {1}" -f $service, (Format-Money $byService[$service] $currency)) | Write-Safe
}
Write-Host ("  {0,-32} {1}" -f 'Total', (Format-Money $total $currency))
Write-Host ''
Write-Host $script:Lag -ForegroundColor Yellow

if ($AppliedAt -and $null -eq $hourly) {
    Write-Host ''
    Write-Host "API Management's price in $($script:Location) couldn't be read from Azure's price list just now, so there is no floor from the clock. Run this again in a minute, or take its hourly price for Basic v2 from https://azure.microsoft.com/pricing/details/api-management/ and add the hours since the apply."
}
elseif ($null -ne $clock) {
    Write-Host ''
    Write-Host ([string]::Format([Globalization.CultureInfo]::InvariantCulture, "API Management since the apply, {0:0.0} hours at `u{00A3}{1:0.000} an hour in {2}: {3}", $hours, $hourly, $script:Location, (Format-Money $floor 'GBP')))
    Write-Host ("Estimates of the {0} evaluation runs made: {1}" -f $estimateValues.Count, (Format-Money $estimates 'GBP'))
    if ($currency -ne 'GBP') {
        Write-Host "Cost Management reports in $currency, not pounds, so the two can't be compared here. Convert its total and take the larger."
    }
    else {
        $spent = [Math]::Max($total, $clock)
        $source = if ($total -ge $clock) { 'Cost Management' } else { 'the clock and the estimates' }
        Write-Host ("Spend so far, for the limits: {0}, from {1}. Pass it to evaluate.ps1 as -SpentSoFar." -f (Format-Money $spent 'GBP'), $source)
    }
}
else {
    Write-Host 'For the spend so far on the day, give the apply''s time with -AppliedAt and the run estimates with -RunEstimates.'
}
exit 0
