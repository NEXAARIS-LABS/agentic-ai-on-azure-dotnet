#Requires -Version 7.2
# Shared by session.ps1 and verify.ps1: what is deployed, read from the Terraform state; the jobs; and the logs. Nothing
# here prints an id, an address or a name: everything that reaches the screen goes through Protect-Output.

. (Join-Path $PSScriptRoot 'Guard.ps1')

$script:ContainerAppsApi = '2026-07-01'
$script:LogsQueryUrl = 'https://api.loganalytics.azure.com/v1/workspaces'
$script:LogsQueryResource = 'https://api.loganalytics.io'

# The deployed workload, from its Terraform state. Stops if it isn't deployed.
function Get-Deployment {
    Initialize-Terraform -Part 'workload' -DeployProfile 'demo'
    $outputs = Get-WorkloadOutput
    foreach ($name in 'resource_group_name', 'addresses', 'names', 'entra_client_ids') {
        if (-not $outputs.PSObject.Properties[$name]) {
            throw 'The workload has not been deployed, or not with this version of the Terraform. Deploy it first: pwsh infra/deploy/deploy.ps1, then -Apply. Nothing was changed.'
        }
    }

    return [pscustomobject]@{
        ResourceGroup = "$($outputs.resource_group_name.value)"
        Addresses     = $outputs.addresses.value
        Names         = $outputs.names.value
        ClientIds     = $outputs.entra_client_ids.value
    }
}

# Starts a Container Apps job and waits until its execution ends. Returns the execution's name and its last status.
# The start may answer before the execution is listed, so the new execution is found by comparing the lists before
# and after.
function Start-WorkloadJob {
    param(
        [Parameter(Mandatory)] [string] $ResourceGroup,
        [Parameter(Mandatory)] [string] $Job,
        [Parameter(Mandatory)] [string] $Label,
        [int] $TimeoutMinutes = 30,
        [int] $PollSeconds = 15
    )

    $path = "/resourceGroups/$ResourceGroup/providers/Microsoft.App/jobs/$Job"
    $before = @(Get-JobExecutions $path | ForEach-Object { "$($_.name)" })
    $url = "https://management.azure.com/subscriptions/$script:PinnedSubscription$path/start?api-version=$script:ContainerAppsApi"
    Invoke-Az -Tenant -Arguments @('rest', '--method', 'post', '--url', $url) | Out-Null
    Write-Host "Started the $Label job. Waiting for it to finish (at most $TimeoutMinutes minutes)."

    $clock = [Diagnostics.Stopwatch]::StartNew()
    $execution = $null
    while ($clock.Elapsed.TotalMinutes -lt $TimeoutMinutes) {
        Start-Sleep -Seconds $PollSeconds
        $execution = @(Get-JobExecutions $path | Where-Object { $before -notcontains "$($_.name)" }) | Select-Object -First 1
        if (-not $execution) { continue }

        $status = "$($execution.properties.status)"
        if ($status -in 'Succeeded', 'Failed', 'Stopped', 'Degraded') {
            Write-Host ("The {0} job ended: {1}, after {2:mm\:ss}." -f $Label, $status, $clock.Elapsed)
            return [pscustomobject]@{ Name = "$($execution.name)"; Status = $status; Elapsed = $clock.Elapsed }
        }
        Write-Host ("  {0:mm\:ss} {1}" -f $clock.Elapsed, $status)
    }

    Write-Host "The $Label job hadn't finished after $TimeoutMinutes minutes. It may still be running."
    $name = if ($execution) { "$($execution.name)" } else { '' }
    return [pscustomobject]@{ Name = $name; Status = 'TimedOut'; Elapsed = $clock.Elapsed }
}

function Get-JobExecutions([string] $Path) {
    $url = "https://management.azure.com/subscriptions/$script:PinnedSubscription$Path/executions?api-version=$script:ContainerAppsApi"
    $list = Invoke-Az -Tenant -Arguments @('rest', '--method', 'get', '--url', $url)
    if ($list -and $list.PSObject.Properties['value']) { return @($list.value | Where-Object { $_ }) }
    return @()
}

# The workload's Log Analytics workspace id, which the query API needs. Never printed.
function Get-WorkspaceId([string] $ResourceGroup) {
    $workspace = (Get-WorkloadNames 'demo').LogAnalytics
    $id = Invoke-Az -Arguments @('monitor', 'log-analytics', 'workspace', 'show', '--resource-group', $ResourceGroup, '--workspace-name', $workspace, '--query', 'customerId')
    if (-not $id) { throw "The workload's Log Analytics workspace wasn't found." }
    return "$id"
}

# Runs a KQL query against the workspace and returns its rows as objects. The query goes in a file, because on
# Windows az is a batch file, and cmd.exe misreads the quotes and pipes in a query on its command line.
function Invoke-LogQuery {
    param(
        [Parameter(Mandatory)] [string] $WorkspaceId,
        [Parameter(Mandatory)] [string] $Query,
        [string] $Timespan = 'PT3H'
    )

    $body = New-TemporaryFile
    try {
        @{ query = $Query; timespan = $Timespan } | ConvertTo-Json -Compress | Set-Content -Path $body -Encoding utf8NoBOM
        $result = Invoke-Az -Tenant -Arguments @('rest', '--method', 'post', '--url', "$script:LogsQueryUrl/$WorkspaceId/query",
            '--resource', $script:LogsQueryResource, '--headers', 'Content-Type=application/json', '--body', "@$body")
    }
    finally {
        Remove-Item $body -Force -ErrorAction SilentlyContinue
    }

    $table = @($result.tables)[0]
    $columns = @($table.columns | Where-Object { $_ } | ForEach-Object { "$($_.name)" })
    foreach ($row in @($table.rows | Where-Object { $null -ne $_ })) {
        $item = [ordered]@{}
        for ($i = 0; $i -lt $columns.Count; $i++) { $item[$columns[$i]] = $row[$i] }
        [pscustomobject]$item
    }
}

# The last lines a job execution wrote, from the workspace. Console logs reach it a few minutes late, so an empty
# result says when to look again rather than that there were none.
function Write-JobLog([string] $WorkspaceId, [string] $Execution, [int] $Lines = 40) {
    $query = "ContainerAppConsoleLogs | where ContainerGroupName startswith '$Execution' | top $Lines by TimeGenerated desc | sort by TimeGenerated asc | project Log"
    $rows = @(Invoke-LogQuery -WorkspaceId $WorkspaceId -Query $query)
    if ($rows.Count -eq 0) {
        Write-Host 'Its log has not reached Log Analytics yet: it can take five minutes. To read it later: pwsh infra/deploy/session.ps1 -Step <the step> -LogsOnly'
        return
    }
    Write-Host "The job's last $($rows.Count) lines, with ids and names hidden:"
    $rows | ForEach-Object { "  $($_.Log)" } | Write-Safe
}
