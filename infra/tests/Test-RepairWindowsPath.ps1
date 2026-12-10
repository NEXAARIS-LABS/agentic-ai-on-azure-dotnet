#Requires -Version 7.2
<#
.SYNOPSIS
Offline tests of infra/tools/Repair-WindowsPath.ps1, against a stand-in registry. They change no real PATH.

.DESCRIPTION
The script runs as it is, from a copy in a temporary folder, beside a stand-in for WindowsPathAccess.ps1 that keeps
both PATHs in memory, says which folders exist, and records every write. So the tests run on any system, CI's Linux
included. Two tests need the real file: on Windows, a read-only check that it reads the real PATH; elsewhere, that the
script refuses to run. Each runs only where it can, and the other is reported as skipped. Exits with 1 if any check
fails.

.EXAMPLE
pwsh infra/tests/Test-RepairWindowsPath.ps1
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidGlobalVars', '', Justification = 'The stand-in reads it from the script under test.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingWriteHost', '', Justification = 'A test report for a person.')]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$tools = Join-Path (Split-Path $PSScriptRoot -Parent) 'tools'
$work = Join-Path ([IO.Path]::GetTempPath()) "path-tests-$([guid]::NewGuid().ToString('n'))"
$copy = Join-Path $work 'tools'
$real = Join-Path $work 'real'
$backups = Join-Path $work 'backups'
New-Item -ItemType Directory -Path $copy, $real | Out-Null
Copy-Item (Join-Path $tools 'Repair-WindowsPath.ps1') $copy
Copy-Item (Join-Path $tools 'Repair-WindowsPath.ps1'), (Join-Path $tools 'WindowsPathAccess.ps1') $real
$script = Join-Path $copy 'Repair-WindowsPath.ps1'

# The stand-in: both PATHs in memory, folder states by entry, and a record of each write with the number of backup
# files that existed at that moment.
@'
function Assert-WindowsHost { }
function Get-PathValue([string] $Scope) {
    $entry = $global:PathFake.Registry[$Scope]
    [pscustomobject]@{ Value = $entry.Value; Kind = $entry.Kind; Exists = $true }
}
function Set-PathValue([string] $Scope, [string] $Value, [string] $Kind) {
    $before = @(Get-ChildItem -LiteralPath $global:PathFake.BackupFolder -Filter '*.json' -ErrorAction SilentlyContinue).Count
    $global:PathFake.Writes.Add([pscustomobject]@{ Scope = $Scope; Value = $Value; Kind = $Kind; BackupsBefore = $before })
    $global:PathFake.Registry[$Scope] = @{ Value = $Value; Kind = $Kind }
}
function Send-EnvironmentChange { $global:PathFake.Broadcasts++ }
function Test-Administrator { $global:PathFake.Administrator }
function Get-FolderState([string] $Entry) {
    if ($global:PathFake.Folders.ContainsKey($Entry)) { $global:PathFake.Folders[$Entry] } else { 'Exists' }
}
'@ | Set-Content (Join-Path $copy 'WindowsPathAccess.ps1')

# A made-up user folder and Windows folder, so the tests don't depend on this computer's, and a check can show that
# the user folder's name is never printed.
$saved = @{ USERPROFILE = $env:USERPROFILE; SystemRoot = $env:SystemRoot }
$env:USERPROFILE = 'C:\Users\made-up-person'
$env:SystemRoot = 'C:\Windows'

# A machine PATH with three copies of Git, written three ways, System32 twice, an empty entry, a folder that is gone,
# a drive that isn't connected, a network share and a variable that isn't set. A user PATH that repeats Git, has a
# folder that is gone and ends with a semicolon.
$machine = @(
    '%SystemRoot%\system32', '%SystemRoot%', '%SystemRoot%\System32\Wbem', 'C:\Program Files\Git\cmd', 'C:\Program Files\Git\cmd\',
    'c:\program files\git\cmd', 'C:\Old Tool\bin', '', 'E:\Tools', '%SystemRoot%\system32', 'C:\Program Files\Docker\Docker\resources\bin',
    '\\made-up-server\share\bin', '%MADE_UP_UNSET_VARIABLE%\bin'
) -join ';'
$user = '%USERPROFILE%\.dotnet\tools;C:\Program Files\Git\cmd;C:\Users\made-up-person\AppData\Local\Gone;'
$machineRepaired = @(
    '%SystemRoot%\system32', '%SystemRoot%', '%SystemRoot%\System32\Wbem', 'C:\Program Files\Git\cmd', 'E:\Tools',
    'C:\Program Files\Docker\Docker\resources\bin', '\\made-up-server\share\bin', '%MADE_UP_UNSET_VARIABLE%\bin'
) -join ';'
$userRepaired = '%USERPROFILE%\.dotnet\tools'
$folders = @{
    'C:\Old Tool\bin'                          = 'Missing'
    'E:\Tools'                                 = 'Unreachable'
    '\\made-up-server\share\bin'               = 'Unreachable'
    '%MADE_UP_UNSET_VARIABLE%\bin'             = 'Unknown'
    'C:\Users\made-up-person\AppData\Local\Gone' = 'Missing'
}

function Reset-Fake([string] $Machine = $machine, [string] $User = $user, [string] $UserKind = 'ExpandString', [bool] $Administrator = $true, [hashtable] $Folders = $folders) {
    if (Test-Path $backups) { Remove-Item -Recurse -Force $backups }
    $global:PathFake = @{
        Registry      = @{ Machine = @{ Value = $Machine; Kind = 'ExpandString' }; User = @{ Value = $User; Kind = $UserKind } }
        Folders       = $Folders
        Administrator = $Administrator
        BackupFolder  = $backups
        Writes        = [Collections.Generic.List[object]]::new()
        Broadcasts    = 0
    }
}

function Invoke-Repair([string] $Path = $script, [hashtable] $Arguments = @{}) {
    $output = [Collections.Generic.List[string]]::new()
    $failure = $null
    $global:LASTEXITCODE = 0
    try { & $Path -BackupFolder $backups @Arguments *>&1 | ForEach-Object { $output.Add("$_") } }
    catch { $failure = $_.Exception.Message }
    [pscustomobject]@{ Output = $output -join "`n"; Error = $failure; Exit = $global:LASTEXITCODE; Text = ($output -join "`n") + "`n$failure" }
}

# The comma keeps an empty list a list: PowerShell would otherwise return nothing, which has no Count.
function Get-Backups { return ,@(Get-ChildItem -LiteralPath $backups -Filter '*.json' -ErrorAction SilentlyContinue) }

$script:Passes = 0
$script:Failures = 0
$script:Skips = 0
function Test-Case([string] $Name, [scriptblock] $Check) {
    try {
        if ((& $Check) -eq $true) { Write-Host "ok    $Name"; $script:Passes++ }
        else { Write-Host "FAIL  $Name"; $script:Failures++ }
    }
    catch {
        Write-Host "FAIL  $Name : $($_.Exception.Message)"
        $script:Failures++
    }
}
function Skip-Case([string] $Name, [string] $Why) { Write-Host "skip  $Name : $Why"; $script:Skips++ }

try {
    Write-Host 'Repair-WindowsPath.ps1'

    Reset-Fake
    $run = Invoke-Repair
    Test-Case 'without -Apply it measures both PATHs: entries, unique, empty, repeats, missing, not connected and characters' {
        $run.Exit -eq 0 -and
        $run.Output -match 'Entries\s+12\s+3' -and
        $run.Output -match 'Unique\s+9\s+3' -and
        $run.Output -match 'Empty\s+1\s+1' -and
        $run.Output -match 'Also in the machine PATH\s+-\s+1' -and
        $run.Output -match 'Missing folders\s+1\s+1' -and
        $run.Output -match 'On drives not connected\s+2\s+0' -and
        $run.Output -match "Characters\s+$($machine.Length)\s+$($user.Length)" -and
        $run.Output -match "This window's own PATH has \d+ entries"
    }
    Test-Case 'without -Apply it changes nothing and writes no backup' {
        $global:PathFake.Writes.Count -eq 0 -and (Get-Backups).Count -eq 0 -and $global:PathFake.Broadcasts -eq 0 -and $run.Output -like '*Nothing was changed. To make these changes*-Apply*'
    }
    Test-Case 'it lists each removal with its reason, and the entries it keeps because their drive is not connected' {
        $run.Output -like '*remove  duplicate  C:\Program Files\Git\cmd\*' -and
        $run.Output -like '*remove  duplicate  c:\program files\git\cmd*' -and
        $run.Output -like '*remove  missing    C:\Old Tool\bin*' -and
        $run.Output -like '*remove  duplicate  %SystemRoot%\system32*' -and
        $run.Output -like '*keep    not connected  E:\Tools*' -and
        $run.Output -like '*keep    not connected  \\made-up-server\share\bin*'
    }
    Test-Case 'it prints the user folder as %USERPROFILE%, never its name' {
        $run.Output -like '*remove  missing    %USERPROFILE%\AppData\Local\Gone*' -and -not $run.Text.Contains('made-up-person')
    }

    Reset-Fake -Administrator $false
    $run = Invoke-Repair -Arguments @{ Apply = $true }
    Test-Case '-Apply outside an administrator window refuses, and changes nothing' {
        $run.Exit -eq 1 -and $run.Output -like '*needs an administrator window*Nothing was changed*' -and $global:PathFake.Writes.Count -eq 0 -and (Get-Backups).Count -eq 0
    }

    Reset-Fake
    $run = Invoke-Repair -Arguments @{ Apply = $true }
    $machineWrite = @($global:PathFake.Writes | Where-Object Scope -eq 'Machine') | Select-Object -First 1
    $userWrite = @($global:PathFake.Writes | Where-Object Scope -eq 'User') | Select-Object -First 1
    Test-Case '-Apply removes duplicates, repeats of machine entries and missing folders, and keeps the rest in order' {
        $run.Exit -eq 0 -and $machineWrite.Value -eq $machineRepaired -and $userWrite.Value -eq $userRepaired
    }
    Test-Case '-Apply keeps entries on drives that are not connected, on network shares and with unset variables' {
        $machineWrite.Value -like '*E:\Tools*' -and $machineWrite.Value -like '*\\made-up-server\share\bin*' -and $machineWrite.Value -like '*%MADE_UP_UNSET_VARIABLE%\bin*'
    }
    Test-Case '-Apply keeps %VARIABLES% as written, and the expandable kind' {
        $machineWrite.Value.StartsWith('%SystemRoot%\system32;%SystemRoot%;') -and $userWrite.Value -eq '%USERPROFILE%\.dotnet\tools' -and
        $machineWrite.Kind -eq 'ExpandString' -and $userWrite.Kind -eq 'ExpandString'
    }
    Test-Case '-Apply backs up both PATHs to dated files before it writes anything' {
        $files = Get-Backups
        $machineBackup = Get-Content ($files | Where-Object Name -like 'windows-path-*-machine.json').FullName -Raw | ConvertFrom-Json
        $userBackup = Get-Content ($files | Where-Object Name -like 'windows-path-*-user.json').FullName -Raw | ConvertFrom-Json
        $files.Count -eq 2 -and @($global:PathFake.Writes | Where-Object BackupsBefore -ne 2).Count -eq 0 -and
        $machineBackup.value -eq $machine -and $machineBackup.kind -eq 'ExpandString' -and $userBackup.value -eq $user -and
        $files[0].Name -match '^windows-path-\d{8}-\d{6}-(machine|user)\.json$'
    }
    Test-Case '-Apply tells running programs, prints the restore command, and says open programs keep the old PATH' {
        $stem = (Get-Backups)[0].FullName -replace '-(machine|user)\.json$', ''
        $global:PathFake.Broadcasts -eq 1 -and $run.Output -like "*-Restore `"$stem`"*" -and $run.Output -like '*keep the old PATH until they are restarted*'
    }

    $run = Invoke-Repair
    Test-Case 'run again after the repair, it finds nothing to do' {
        $run.Exit -eq 0 -and $run.Output -like '*already tidy*' -and $global:PathFake.Writes.Count -eq 2
    }

    # The backups are named to the second.
    Start-Sleep -Milliseconds 1100
    $stem = (Get-Backups)[0].FullName -replace '-(machine|user)\.json$', ''
    $run = Invoke-Repair -Arguments @{ Restore = $stem }
    Test-Case '-Restore puts both PATHs back with their kinds, after backing up the ones it replaces' {
        $run.Exit -eq 0 -and
        $global:PathFake.Registry.Machine.Value -eq $machine -and $global:PathFake.Registry.User.Value -eq $user -and
        $global:PathFake.Registry.Machine.Kind -eq 'ExpandString' -and (Get-Backups).Count -eq 4 -and $global:PathFake.Broadcasts -eq 2
    }

    $run = Invoke-Repair -Arguments @{ Restore = (Join-Path $backups 'windows-path-20000101-000000') }
    Test-Case '-Restore without both backup files refuses, and changes nothing' {
        $run.Exit -eq 1 -and $run.Output -like '*No backup was found*Nothing was changed*' -and $global:PathFake.Writes.Count -eq 4
    }

    Reset-Fake -User 'C:\Program Files\Git\cmd;C:\Users\made-up-person\AppData\Local\Gone' -UserKind 'String'
    $run = Invoke-Repair -Arguments @{ Apply = $true }
    Test-Case 'a PATH stored as a plain string stays a plain string' {
        $write = @($global:PathFake.Writes | Where-Object Scope -eq 'User') | Select-Object -First 1
        $run.Exit -eq 0 -and $write.Kind -eq 'String'
    }

    Reset-Fake -Folders (@{ '%SystemRoot%\system32' = 'Missing' } + $folders)
    $run = Invoke-Repair -Arguments @{ Apply = $true }
    Test-Case 'it refuses a result without System32, and changes nothing and backs up nothing' {
        $run.Exit -eq 1 -and $run.Output -like '*Refused: System32 would no longer be in the machine PATH. Nothing was changed.*' -and
        $global:PathFake.Writes.Count -eq 0 -and (Get-Backups).Count -eq 0
    }

    $gone = @{}
    foreach ($entry in $machine -split ';') { if ($entry) { $gone[$entry] = 'Missing' } }
    Reset-Fake -Folders $gone
    $run = Invoke-Repair -Arguments @{ Apply = $true }
    Test-Case 'it refuses an empty machine PATH, and changes nothing' {
        $run.Exit -eq 1 -and $run.Output -like '*Refused: the machine PATH would be empty*' -and $global:PathFake.Writes.Count -eq 0
    }

    Reset-Fake
    $run = Invoke-Repair -Arguments @{ Apply = $true }
    Test-Case 'with -Apply too, nothing printed names the user folder' {
        $run.Exit -eq 0 -and -not $run.Text.Contains('made-up-person')
    }

    Write-Host 'WindowsPathAccess.ps1'

    if ($IsWindows) {
        Skip-Case 'off Windows, the script refuses to run' 'this is Windows'
        # Read-only: nothing here writes to the registry.
        $env:USERPROFILE = $saved.USERPROFILE
        $env:SystemRoot = $saved.SystemRoot
        . (Join-Path $real 'WindowsPathAccess.ps1')
        Test-Case 'on Windows, it reads the real machine PATH unexpanded, with its kind, and checks folders' {
            $read = Get-PathValue 'Machine'
            $free = [char[]](68..90) | Where-Object { -not (Test-Path "$($_):\") } | Select-Object -Last 1
            $read.Exists -and $read.Kind -in 'ExpandString', 'String' -and $read.Value.Length -gt 0 -and
            (Get-FolderState '%SystemRoot%\System32') -eq 'Exists' -and
            (Get-FolderState '%SystemRoot%\made-up-folder-that-is-not-there') -eq 'Missing' -and
            (-not $free -or (Get-FolderState "$($free):\Tools") -eq 'Unreachable') -and
            (Get-FolderState '%MADE_UP_UNSET_VARIABLE%\bin') -eq 'Unknown'
        }
    }
    else {
        $run = Invoke-Repair -Path (Join-Path $real 'Repair-WindowsPath.ps1')
        Test-Case 'off Windows, the script refuses to run, and changes nothing' {
            "$($run.Error)" -like '*works on Windows only*Nothing was changed*'
        }
        Skip-Case 'on Windows, it reads the real machine PATH unexpanded, with its kind, and checks folders' 'this isn''t Windows'
    }
}
finally {
    $env:USERPROFILE = $saved.USERPROFILE
    $env:SystemRoot = $saved.SystemRoot
    Remove-Variable PathFake -Scope Global -ErrorAction SilentlyContinue
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}

Write-Host ''
Write-Host "Run: $($script:Passes + $script:Failures + $script:Skips), passed: $script:Passes, skipped: $script:Skips, failed: $script:Failures."
if ($script:Failures -gt 0) { exit 1 }
exit 0
