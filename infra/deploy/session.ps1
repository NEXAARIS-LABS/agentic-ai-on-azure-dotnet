#Requires -Version 7.2
<#
.SYNOPSIS
Readies the deployed demo profile for a session: runs the migrator, uploads the sample documents, runs the indexer.

.DESCRIPTION
COST: API Management Basic v2 costs about GBP 3.76 a day in UK South for as long as it exists, and more in some
regions. The indexer also uses Document Intelligence F0 pages and embedding tokens, a few pence at most.

Run it after deploy.ps1 -Apply and infra/entra/setup.ps1 -Azure. The steps, in order:
- Migrate: starts the migrator job, which creates the tables, views and sample rows in Azure SQL and makes Data API
  builder's managed identity a database user. Data API builder can't start until it has run.
- Upload: uploads samples/documents to the documents container, signed in as you with Entra ID (no keys). With
  -Attacks it also uploads samples/attack-documents, for an attack run only.
- Index: starts the indexer job, which reads the documents with its managed identity, extracts their text with
  Document Intelligence, embeds it through the gateway and fills the AI Search index.

-Step runs one of them; the default runs all three. Each job is waited for until it ends. If a job fails, its last log
lines are shown. Running a step again is safe: the migrator skips the scripts it has run, the upload overwrites, and
the indexer brings the index up to date, skipping documents that haven't changed.

It stops before changing anything unless the Azure CLI's tenant and default subscription are the ones in
infra/entra/tenant.local.json. Ids, domains, user names and resource names are hidden in everything it prints.

.EXAMPLE
pwsh infra/deploy/session.ps1

.EXAMPLE
pwsh infra/deploy/session.ps1 -Step Index

.EXAMPLE
pwsh infra/deploy/session.ps1 -Step Migrate -LogsOnly
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateSet('All', 'Migrate', 'Upload', 'Index')]
    [string] $Step = 'All',

    # Upload the attack documents too, for an attack run only. They change the answers to other questions.
    [switch] $Attacks,

    # Show the last log lines of the step's most recent job run, and start nothing.
    [switch] $LogsOnly,

    [ValidateRange(1, 120)]
    [int] $TimeoutMinutes = 30
)

. (Join-Path $PSScriptRoot 'Workload.ps1')

Write-CostWarning
Assert-Terraform
Assert-AllowedSubscription
$deployment = Get-Deployment
$jobs = $deployment.Names.jobs
$failed = [Collections.Generic.List[string]]::new()

function Invoke-JobStep([string] $Key, [string] $Label, [int] $Minutes) {
    $job = "$($jobs.$Key)"
    if ($LogsOnly) {
        $path = "/resourceGroups/$($deployment.ResourceGroup)/providers/Microsoft.App/jobs/$job"
        $latest = @(Get-JobExecutions $path | Sort-Object { "$($_.properties.startTime)" } -Descending) | Select-Object -First 1
        if (-not $latest) { Write-Host "The $Label job has not run yet."; return }
        Write-Host "The $Label job's most recent run: $($latest.properties.status)."
        Write-JobLog -WorkspaceId (Get-WorkspaceId $deployment.ResourceGroup) -Execution "$($latest.name)"
        return
    }

    if (-not $PSCmdlet.ShouldProcess("the $Label job", 'Start it and wait for it to finish')) { return }
    $run = Start-WorkloadJob -ResourceGroup $deployment.ResourceGroup -Job $job -Label $Label -TimeoutMinutes $Minutes
    if ($run.Status -ne 'Succeeded') {
        $failed.Add($Label)
        if ($run.Name) { Write-JobLog -WorkspaceId (Get-WorkspaceId $deployment.ResourceGroup) -Execution $run.Name }
    }
}

function Invoke-Upload {
    $folders = @('samples/documents')
    if ($Attacks) { $folders += 'samples/attack-documents' }
    if ($LogsOnly) { Write-Host 'The upload has no log.'; return }

    foreach ($folder in $folders) {
        $source = Join-Path $script:DeployRoot $folder
        $count = @(Get-ChildItem $source -File).Count
        if (-not $PSCmdlet.ShouldProcess("$count files from $folder", 'Upload them to the documents container')) { continue }

        # Your Storage Blob Data Contributor role comes from the same apply, and can take a few minutes to work.
        for ($attempt = 1; ; $attempt++) {
            try {
                Invoke-Az -Arguments @('storage', 'blob', 'upload-batch', '--auth-mode', 'login', '--account-name', "$($deployment.Names.storage_account)",
                    '--destination', "$($deployment.Names.documents)", '--source', $source, '--overwrite', 'true') | Out-Null
                Write-Host "Uploaded $count files from $folder."
                break
            }
            catch {
                if ($attempt -ge 6 -or "$($_.Exception.Message)" -notmatch 'AuthorizationPermissionMismatch|AuthorizationFailure|403') { throw }
                Write-Host "Storage refused the upload: your role on it can take a few minutes to work after the apply. Trying again in 30 seconds ($attempt of 5)."
                Start-Sleep -Seconds 30
            }
        }
    }
}

if ($Step -in @('All', 'Migrate')) { Invoke-JobStep -Key 'migrator' -Label 'migrator' -Minutes ([Math]::Min($TimeoutMinutes, 15)) }
if ($Step -in @('All', 'Upload')) { Invoke-Upload }
# After a failed migrator, the indexer isn't started: the session stops there either way.
if (($Step -in @('All', 'Index')) -and -not ($Step -eq 'All' -and $failed.Count -gt 0)) {
    Invoke-JobStep -Key 'indexer' -Label 'indexer' -Minutes $TimeoutMinutes
}

Write-Host ''
if ($failed.Count -gt 0) {
    Write-Host "Not ready: the $($failed -join ' and ') job did not succeed. Its log, if it has arrived, is above. Don't go on to the next step: docs/azure-runbook.md says what the log means and what to check."
    Write-CostWarning
    Write-TeardownCommands
    exit 1
}
if ($WhatIfPreference) {
    Write-Host 'A dry run: nothing was started or uploaded.'
}
elseif (-not $LogsOnly) {
    Write-Host 'Ready. Next: pwsh infra/deploy/verify.ps1'
}
