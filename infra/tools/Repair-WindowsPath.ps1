#Requires -Version 7.2
<#
.SYNOPSIS
Measures the Windows PATH, for the machine and for the user, and repairs it: removes duplicates and folders that no
longer exist. Windows only. Changes nothing without -Apply.

.DESCRIPTION
Without -Apply it only reads, and prints for each PATH: its entries, how many are unique, the empty ones, the user
entries that repeat a machine entry, the folders that no longer exist, those on drives that aren't connected, and its length in characters. It also prints how many
entries this window's own PATH has. Then it lists what a repair would remove, and why.

With -Apply, from an administrator window, it:
1. backs up both PATHs to dated files, before anything else;
2. removes empty entries, duplicates (the later copy), user entries that repeat a machine entry, and folders that no
   longer exist on a drive that is connected;
3. keeps entries on drives that aren't connected, on network shares and mapped network drives, those naming a
   variable that isn't set or has changed since the window opened, and folders it can't check, such as one this
   account isn't allowed to read, because it can't tell whether they are still needed;
4. keeps each kept entry exactly as written, %VARIABLES% included, and the value's kind, so an expandable PATH stays
   expandable;
5. refuses, and changes nothing, if the result fails a sanity check: an empty machine PATH, System32 missing from it,
   a folder that exists dropped, or a PATH longer than before;
6. prints the command that restores both backups.

Programs that are already open, terminals and editors included, keep the old PATH until they are restarted.

Paths under your user folder are printed as %USERPROFILE%.

.EXAMPLE
pwsh infra/tools/Repair-WindowsPath.ps1

Measures both PATHs and shows what a repair would change. Changes nothing.

.EXAMPLE
pwsh infra/tools/Repair-WindowsPath.ps1 -Apply

From an administrator window: backs up both PATHs, then repairs them.

.EXAMPLE
pwsh infra/tools/Repair-WindowsPath.ps1 -Restore "$env:USERPROFILE\Documents\PATH backups\windows-path-20261210-103000"

From an administrator window: puts back both PATHs from a backup. The repair prints this command with its own backup.
A PATH that didn't exist when the backup was made is deleted.
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingWriteHost', '', Justification = 'A report for a person.')]
[CmdletBinding(DefaultParameterSetName = 'Repair')]
param(
    # Back up both PATHs, then write the repaired ones.
    [Parameter(ParameterSetName = 'Repair')] [switch] $Apply,

    # Put back both PATHs from a backup: the backup's path without its -machine.json or -user.json ending.
    [Parameter(ParameterSetName = 'Restore', Mandatory)] [string] $Restore,

    # Where the backups go.
    [string] $BackupFolder = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'PATH backups')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'WindowsPathAccess.ps1')

$scopes = 'Machine', 'User'

# Your user folder, written as %USERPROFILE% in entries and as $env:USERPROFILE in commands, so nothing printed names you.
function Hide-Profile([string] $Text, [string] $As = '%USERPROFILE%') {
    if (-not $env:USERPROFILE) { return $Text }
    [regex]::Replace($Text, [regex]::Escape($env:USERPROFILE.TrimEnd('\')), $As.Replace('$', '$$'), 'IgnoreCase')
}

# The form two entries are compared in: expanded, without quotes or a trailing backslash, in lower case. An entry whose
# variables can't be expanded safely, because one has changed since this window opened, is compared as written, so it
# only matches an entry written the same way.
$entryKeys = @{}
function Get-EntryKey([string] $Entry) {
    if ($entryKeys.ContainsKey($Entry)) { return $entryKeys[$Entry] }
    $expanded = Expand-PathEntry $Entry
    if ($null -eq $expanded) { $expanded = $Entry.Trim().Trim('"') }
    if ($expanded.Length -gt 3) { $expanded = $expanded.TrimEnd('\', '/') }
    $entryKeys[$Entry] = $expanded.ToLowerInvariant()
    return $entryKeys[$Entry]
}

# Each PATH as read, split into its entries, with each entry's folder state.
$current = [ordered]@{}
$states = @{}
function Read-Paths {
    foreach ($scope in $scopes) {
        $read = Get-PathValue $scope
        $entries = @("$($read.Value)" -split ';')
        foreach ($entry in $entries) {
            if ($entry.Trim() -and -not $states.ContainsKey($entry)) { $states[$entry] = Get-FolderState $entry }
        }
        $current[$scope] = [pscustomobject]@{ Scope = $scope; Value = "$($read.Value)"; Kind = $read.Kind; Exists = $read.Exists; Entries = $entries }
    }
}

# What a repair keeps and removes, for both PATHs. The machine PATH comes first in every program's PATH, so a user
# entry that repeats a machine entry adds nothing.
function Get-Repair {
    $seen = [Collections.Generic.HashSet[string]]::new()
    $plan = [ordered]@{}
    foreach ($scope in $scopes) {
        $kept = [Collections.Generic.List[string]]::new()
        $removed = [Collections.Generic.List[object]]::new()
        $unreachable = [Collections.Generic.List[string]]::new()
        foreach ($entry in $current[$scope].Entries) {
            if (-not $entry.Trim()) { continue }
            $key = Get-EntryKey $entry
            if ($seen.Contains($key)) {
                $removed.Add([pscustomobject]@{ Entry = $entry; Reason = 'duplicate' })
                continue
            }
            if ($states[$entry] -eq 'Missing') {
                $removed.Add([pscustomobject]@{ Entry = $entry; Reason = 'missing' })
                continue
            }
            if ($states[$entry] -eq 'Unreachable') { $unreachable.Add($entry) }
            [void]$seen.Add($key)
            $kept.Add($entry)
        }
        $plan[$scope] = [pscustomobject]@{
            Scope       = $scope
            Kept        = $kept.ToArray()
            Removed     = $removed.ToArray()
            Unreachable = $unreachable.ToArray()
            Value       = $kept -join ';'
            Changed     = ($kept -join ';') -ne $current[$scope].Value
        }
    }
    return $plan
}

# Why the repair must not be written, or $null if it may.
function Get-SanityProblem($Plan) {
    if ($current.Machine.Exists -and $Plan.Machine.Kept.Count -eq 0) { return 'the machine PATH would be empty' }
    $system32 = Get-EntryKey '%SystemRoot%\System32'
    $hadSystem32 = @($current.Machine.Entries | Where-Object { $_.Trim() -and (Get-EntryKey $_) -eq $system32 }).Count -gt 0
    if ($hadSystem32 -and @($Plan.Machine.Kept | Where-Object { (Get-EntryKey $_) -eq $system32 }).Count -eq 0) {
        return 'System32 would no longer be in the machine PATH'
    }
    $keptKeys = [Collections.Generic.HashSet[string]]::new([string[]]@($Plan.Machine.Kept + $Plan.User.Kept | ForEach-Object { Get-EntryKey $_ }))
    foreach ($scope in $scopes) {
        foreach ($entry in $current[$scope].Entries) {
            if ($entry.Trim() -and $states[$entry] -ne 'Missing' -and -not $keptKeys.Contains((Get-EntryKey $entry))) {
                return "a folder that exists, or can't be checked, would be dropped from the $($scope.ToLowerInvariant()) PATH"
            }
        }
        if ($Plan[$scope].Value.Length -gt $current[$scope].Value.Length) { return "the $($scope.ToLowerInvariant()) PATH would be longer than before" }
    }
    return $null
}

function Write-Measures {
    Write-Host 'Windows PATH, as stored in the registry'
    Write-Host ''
    Write-Host ('{0,-26} {1,8} {2,8}' -f '', 'Machine', 'User')
    $rows = [ordered]@{
        'Entries'                = { param($p) @($p.Entries | Where-Object { $_.Trim() }).Count }
        'Unique'                 = { param($p) @($p.Entries | Where-Object { $_.Trim() } | ForEach-Object { Get-EntryKey $_ } | Sort-Object -Unique).Count }
        'Empty'                  = { param($p) if ($p.Value) { @($p.Entries | Where-Object { -not $_.Trim() }).Count } else { 0 } }
        # Every program's PATH is the machine PATH, then the user PATH, so a user entry that repeats a machine entry adds
        # nothing.
        'Also in the machine PATH' = { param($p) if ($p.Scope -eq 'User') { $machineKeys = @($current.Machine.Entries | Where-Object { $_.Trim() } | ForEach-Object { Get-EntryKey $_ }); @($p.Entries | Where-Object { $_.Trim() -and (Get-EntryKey $_) -in $machineKeys }).Count } else { '-' } }
        'Missing folders'        = { param($p) @($p.Entries | Where-Object { $_.Trim() -and $states[$_] -eq 'Missing' }).Count }
        'On drives not connected' = { param($p) @($p.Entries | Where-Object { $_.Trim() -and $states[$_] -eq 'Unreachable' }).Count }
        'Characters'             = { param($p) $p.Value.Length }
    }
    foreach ($name in $rows.Keys) {
        Write-Host ('{0,-26} {1,8} {2,8}' -f $name, (& $rows[$name] $current.Machine), (& $rows[$name] $current.User))
    }
    Write-Host ''
    $window = @("$env:PATH" -split ';' | Where-Object { $_.Trim() })
    Write-Host "This window's own PATH has $($window.Count) entries and $("$env:PATH".Length) characters. It was copied when the window opened."
}

function Write-Plan($Plan) {
    foreach ($scope in $scopes) {
        $part = $Plan[$scope]
        $before = @($current[$scope].Entries | Where-Object { $_.Trim() }).Count
        Write-Host ''
        if (-not $part.Changed) {
            Write-Host "$scope PATH: nothing to change."
        }
        else {
            Write-Host "$scope PATH: $before entries to $($part.Kept.Count), $($current[$scope].Value.Length) characters to $($part.Value.Length)."
            foreach ($item in $part.Removed) { Write-Host ('  remove  {0,-9}  {1}' -f $item.Reason, (Hide-Profile $item.Entry)) }
        }
        foreach ($entry in $part.Unreachable) { Write-Host "  keep    not connected  $(Hide-Profile $entry)" }
    }
}

# Writes both PATHs to dated files, reads them back, and returns the backup's name without its ending.
function Save-Backup {
    New-Item -ItemType Directory -Path $BackupFolder -Force | Out-Null
    $stem = Join-Path $BackupFolder "windows-path-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
    foreach ($scope in $scopes) {
        $file = "$stem-$($scope.ToLowerInvariant()).json"
        if (Test-Path -LiteralPath $file) { throw 'A backup with this time already exists. Wait a second and run this again. Nothing was changed.' }
        $saved = [ordered]@{ scope = $scope; kind = $current[$scope].Kind; exists = $current[$scope].Exists; value = $current[$scope].Value }
        $saved | ConvertTo-Json | Set-Content -LiteralPath $file -Encoding utf8
        $check = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json
        if ("$($check.value)" -ne $current[$scope].Value -or "$($check.kind)" -ne $current[$scope].Kind) {
            throw 'The backup could not be read back as written. Nothing was changed.'
        }
    }
    return $stem
}

function Write-RestoreCommand([string] $Stem) {
    Write-Host 'To put both PATHs back as they were, from an administrator window:'
    Write-Host "  pwsh infra/tools/Repair-WindowsPath.ps1 -Restore `"$(Hide-Profile $Stem -As '$env:USERPROFILE')`""
}

function Write-Restart {
    Write-Host 'Programs that are already open, terminals and editors included, keep the old PATH until they are restarted.'
    Write-Host 'Open a new terminal, then run: pwsh infra/doctor.ps1'
}

function Assert-Administrator {
    if (-not (Test-Administrator)) {
        Write-Host ''
        Write-Host 'Changing the machine PATH needs an administrator window. Open PowerShell 7 with "Run as administrator", go to this folder, and run the same command. Nothing was changed.' -ForegroundColor Red
        exit 1
    }
}

Assert-WindowsHost
Read-Paths

if ($PSCmdlet.ParameterSetName -eq 'Restore') {
    $files = $scopes | ForEach-Object { [pscustomobject]@{ Scope = $_; File = "$Restore-$($_.ToLowerInvariant()).json" } }
    $missing = @($files | Where-Object { -not (Test-Path -LiteralPath $_.File) })
    if ($missing.Count -gt 0) {
        Write-Host "No backup was found there: it needs both $(Split-Path "$Restore-machine.json" -Leaf) and $(Split-Path "$Restore-user.json" -Leaf). Nothing was changed." -ForegroundColor Red
        exit 1
    }
    $backups = @{}
    foreach ($item in $files) {
        $read = Get-Content -LiteralPath $item.File -Raw | ConvertFrom-Json
        if ("$($read.scope)" -ne $item.Scope -or "$($read.kind)" -notin 'ExpandString', 'String') {
            Write-Host "$(Split-Path $item.File -Leaf) isn't a backup this script wrote. Nothing was changed." -ForegroundColor Red
            exit 1
        }
        $backups[$item.Scope] = $read
    }
    Assert-Administrator
    $stem = Save-Backup
    foreach ($scope in $scopes) {
        if ($backups[$scope].exists) { Set-PathValue $scope "$($backups[$scope].value)" "$($backups[$scope].kind)" }
        # That scope had no PATH when the backup was made, so one it has now goes.
        elseif ($current[$scope].Exists) { Remove-PathValue $scope }
    }
    Send-EnvironmentChange
    Write-Host 'Both PATHs are back as they were in the backup.'
    Write-Host "The PATHs they replaced were saved first, as $(Split-Path $stem -Leaf)."
    Write-RestoreCommand $stem
    Write-Restart
    exit 0
}

Write-Measures
$plan = Get-Repair
Write-Plan $plan
$problem = Get-SanityProblem $plan

Write-Host ''
if ($problem) {
    Write-Host "Refused: $problem. Nothing was changed." -ForegroundColor Red
    exit 1
}
if (-not ($plan.Machine.Changed -or $plan.User.Changed)) {
    Write-Host 'Both PATHs are already tidy. Nothing to do.'
    exit 0
}
if (-not $Apply) {
    Write-Host 'Nothing was changed. To make these changes, from an administrator window: pwsh infra/tools/Repair-WindowsPath.ps1 -Apply'
    exit 0
}

Assert-Administrator
$stem = Save-Backup
Write-Host "Backed up both PATHs, as $(Split-Path $stem -Leaf), in $(Hide-Profile $BackupFolder)."
foreach ($scope in $scopes) {
    if ($plan[$scope].Changed) { Set-PathValue $scope $plan[$scope].Value $current[$scope].Kind }
}
# Read back, so a write that didn't take is reported rather than assumed.
foreach ($scope in $scopes) {
    if ($plan[$scope].Changed -and (Get-PathValue $scope).Value -ne $plan[$scope].Value) {
        Write-Host "The $($scope.ToLowerInvariant()) PATH didn't read back as written." -ForegroundColor Red
        Write-RestoreCommand $stem
        exit 1
    }
}
Send-EnvironmentChange
Write-Host 'Repaired.'
Write-RestoreCommand $stem
Write-Restart
exit 0
