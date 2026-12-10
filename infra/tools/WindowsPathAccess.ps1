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

# Where an entry's folder stands:
# - Exists, or Missing;
# - Unreachable: its drive isn't connected, such as a USB drive or a mapped drive that is off, or it is on a network
#   share, which is never probed because an unreachable share can take minutes to time out;
# - Unknown: it names a variable that isn't set, or it isn't a full path, so it can't be checked.
function Get-FolderState([string] $Entry) {
    $expanded = [Environment]::ExpandEnvironmentVariables($Entry.Trim().Trim('"'))
    if ($expanded -match '%[^%]+%' -or -not [IO.Path]::IsPathFullyQualified($expanded)) { return 'Unknown' }
    $root = [IO.Path]::GetPathRoot($expanded)
    if ($root.StartsWith('\\')) { return 'Unreachable' }
    if (-not [IO.Directory]::Exists($root)) { return 'Unreachable' }
    if ([IO.Directory]::Exists($expanded)) { 'Exists' } else { 'Missing' }
}
