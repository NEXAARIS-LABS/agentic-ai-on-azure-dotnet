#Requires -Version 7.2
# The Windows side of Repair-WindowsPath.ps1: the registry, the folders on disk and the window's rights. The offline
# tests put a stand-in for this file beside a copy of the script, so the rest of it runs anywhere.

# Where Windows keeps each PATH: the machine's under HKEY_LOCAL_MACHINE, the user's under HKEY_CURRENT_USER.
$script:PathKeys = @{
    Machine = 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment'
    User    = 'Environment'
}

function Assert-WindowsHost {
    if (-not $IsWindows) {
        throw 'Repair-WindowsPath.ps1 works on Windows only. macOS and Linux keep PATH in shell start-up files instead. Nothing was changed.'
    }
}

function Get-PathHive([string] $Scope) {
    if ($Scope -eq 'Machine') { [Microsoft.Win32.Registry]::LocalMachine } else { [Microsoft.Win32.Registry]::CurrentUser }
}

# The PATH exactly as stored: its text with any %VARIABLES% left unexpanded, and its kind, ExpandString or String.
function Get-PathValue([ValidateSet('Machine', 'User')] [string] $Scope) {
    $key = (Get-PathHive $Scope).OpenSubKey($script:PathKeys[$Scope], $false)
    try {
        if (-not $key -or $null -eq $key.GetValue('Path')) {
            return [pscustomobject]@{ Value = ''; Kind = 'ExpandString'; Exists = $false }
        }
        [pscustomobject]@{
            Value  = [string]$key.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
            Kind   = $key.GetValueKind('Path').ToString()
            Exists = $true
        }
    }
    finally {
        if ($key) { $key.Dispose() }
    }
}

# Writes the PATH with the kind given, so an ExpandString value keeps its %VARIABLES%.
function Set-PathValue([ValidateSet('Machine', 'User')] [string] $Scope, [string] $Value, [ValidateSet('ExpandString', 'String')] [string] $Kind) {
    $key = (Get-PathHive $Scope).OpenSubKey($script:PathKeys[$Scope], $true)
    try {
        $key.SetValue('Path', $Value, [Microsoft.Win32.RegistryValueKind]$Kind)
    }
    finally {
        $key.Dispose()
    }
}

# Deletes the PATH value, for a scope that had none when its backup was made.
function Remove-PathValue([ValidateSet('Machine', 'User')] [string] $Scope) {
    $key = (Get-PathHive $Scope).OpenSubKey($script:PathKeys[$Scope], $true)
    try {
        $key.DeleteValue('Path', $false)
    }
    finally {
        $key.Dispose()
    }
}

# Tells running programs, such as Explorer, that the environment has changed, so that programs started from them
# afterwards get the new PATH. Programs already running keep the PATH they started with.
function Send-EnvironmentChange {
    if (-not ('RepairWindowsPath.NativeMethods' -as [type])) {
        Add-Type -Namespace RepairWindowsPath -Name NativeMethods -MemberDefinition @'
[DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);
'@
    }
    $result = [UIntPtr]::Zero
    # To every top-level window, WM_SETTINGCHANGE for "Environment", skipping windows that don't answer, 5 seconds each.
    [void][RepairWindowsPath.NativeMethods]::SendMessageTimeout([IntPtr]0xffff, 0x1A, [UIntPtr]::Zero, 'Environment', 2, 5000, [ref]$result)
}

function Test-Administrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    ([Security.Principal.WindowsPrincipal]::new($identity)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

# A variable as stored for this user, or else for the machine, which is the value a program started now gets; $null
# if neither stores it.
function Get-StoredVariable([string] $Name) {
    foreach ($scope in 'User', 'Machine') {
        $key = (Get-PathHive $scope).OpenSubKey($script:PathKeys[$scope], $false)
        try {
            $value = if ($key) { $key.GetValue($Name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames) }
            if ($null -ne $value) { return [string]$value }
        }
        finally {
            if ($key) { $key.Dispose() }
        }
    }
    return $null
}

# An entry with its %VARIABLES% expanded as a program started now would expand them, or $null if that can't be
# established. This window's variables were copied when it opened, so one changed since, such as JAVA_HOME after an
# upgrade, would expand to its old folder: each variable stored in the registry must still match this window's copy.
# Variables that Windows sets itself, such as SystemRoot and USERPROFILE, aren't stored there, and this window's copy
# of them is right. A copy that names the same folder in another form, such as a short C:\Users\ABCDEF~1 name, counts
# as changed too: the entry is then kept, which is the safe way to be wrong.
function Expand-PathEntry([string] $Entry) {
    $text = $Entry.Trim().Trim('"')
    foreach ($match in [regex]::Matches($text, '%([^%]+)%')) {
        $name = $match.Groups[1].Value
        $stored = Get-StoredVariable $name
        if ($null -ne $stored -and [Environment]::GetEnvironmentVariable($name) -ne [Environment]::ExpandEnvironmentVariables($stored)) {
            return $null
        }
    }
    [Environment]::ExpandEnvironmentVariables($text)
}

# Where an entry's folder stands:
# - Exists;
# - Missing: Windows says nothing is there, or there is a file rather than a folder;
# - Unreachable: its drive isn't connected, such as a USB drive that is out, or it is on a network share or a mapped
#   network drive, which are never probed because an unreachable server can take minutes to time out;
# - Unknown: it names a variable that isn't set or has changed since this window opened, it isn't a full path, or the
#   check failed for another reason, such as a folder this account isn't allowed to read. So it can't be checked.
function Get-FolderState([string] $Entry) {
    $expanded = Expand-PathEntry $Entry
    if ($null -eq $expanded -or $expanded -match '%[^%]+%' -or -not [IO.Path]::IsPathFullyQualified($expanded)) { return 'Unknown' }
    $root = [IO.Path]::GetPathRoot($expanded)
    if ($root.StartsWith('\\')) { return 'Unreachable' }
    # Before anything touches the drive: a mapped network drive, such as Z:\, waits on its server like a share does.
    $type = [IO.DriveInfo]::new($root).DriveType
    if ($type -in [IO.DriveType]::Network, [IO.DriveType]::NoRootDirectory) { return 'Unreachable' }
    if (-not [IO.Directory]::Exists($root)) { return 'Unreachable' }
    # Directory.Exists says false for a folder it isn't allowed to read too. Only "not found" means it is gone.
    try {
        $attributes = [IO.File]::GetAttributes($expanded)
    }
    catch [IO.FileNotFoundException], [IO.DirectoryNotFoundException] {
        return 'Missing'
    }
    catch {
        return 'Unknown'
    }
    if ($attributes.HasFlag([IO.FileAttributes]::Directory)) { 'Exists' } else { 'Missing' }
}
