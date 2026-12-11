#Requires -Version 7.2
<#
.SYNOPSIS
Gives this terminal its own Azure CLI sign-in for this project, kept apart from any other. Dot-source it.

.DESCRIPTION
The Azure CLI keeps its sign-in in a folder: ~/.azure, unless AZURE_CONFIG_DIR names another. Dot-sourced, this script
sets AZURE_CONFIG_DIR for this terminal to a folder named for the profile in your home folder, ~/.azure-<name>, and
creates the folder if it isn't there. Signing in there leaves your usual sign-in, and any other tenant's, as it is.

Then it reports, in the doctor's style:
- whether the profile is signed in. If it isn't, it prints the az login command to run;
- whether its tenant is the one in infra/entra/tenant.local.json, the only tenant the scripts may change.

It prints no tenant id, subscription id, domain or user name: only whether the two tenant ids match.

It never signs in and never changes anything in Azure or Entra ID. The setting lasts until this terminal closes, or
until -Clear removes it. The scripts and the doctor use whatever this terminal's Azure CLI uses, so run them here.

Run as a script instead, with pwsh or &, it changes nothing: see the first example.

.EXAMPLE
. infra/tools/Use-AzureProfile.ps1

Uses the agentic-ai profile, ~/.azure-agentic-ai. The dot and the space at the start are needed: a script that is run,
rather than dot-sourced, can't change the terminal it was started from.

.EXAMPLE
. infra/tools/Use-AzureProfile.ps1 -Name work-tenant

Uses the work-tenant profile, ~/.azure-work-tenant.

.EXAMPLE
. infra/tools/Use-AzureProfile.ps1 -Clear

Removes AZURE_CONFIG_DIR, so this terminal uses the usual sign-in again.
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingWriteHost', '', Justification = 'Output for a person at a console.')]
[CmdletBinding(DefaultParameterSetName = 'Use')]
param(
    # The profile: letters, digits, dots, hyphens and underscores. Its folder is ~/.azure-<name>.
    # Dot-sourced, a script's parameters become variables in the terminal, so each has a name unlikely to be in use
    # there, and the name to type as an alias. They are removed again at the end.
    [Parameter(ParameterSetName = 'Use', Position = 0)]
    [Alias('Name')]
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$', ErrorMessage = 'A profile name is letters, digits, dots, hyphens and underscores, starting with a letter or digit, not "{0}". Nothing was changed.')]
    [string] $UseAzureProfileName = 'agentic-ai',

    # Remove AZURE_CONFIG_DIR, so this terminal uses the usual sign-in again.
    [Parameter(ParameterSetName = 'Clear', Mandatory)]
    [Alias('Clear')]
    [switch] $UseAzureProfileClear,

    # How long the Azure CLI may take to say whether it is signed in.
    [Parameter(ParameterSetName = 'Use')]
    [Alias('TimeoutSeconds')]
    [ValidateRange(1, 300)]
    [int] $UseAzureProfileTimeout = 20
)

# Everything runs in a child scope, so that nothing but AZURE_CONFIG_DIR is left in the terminal: environment
# variables belong to the process, so setting one here still changes the terminal. The finally clause removes the
# parameters even when something in the child scope fails.
try {
& {
    param([string] $Name, [bool] $Clear, [int] $Timeout, [string] $Invocation, [string] $Root)

    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'

    function Write-Check([ValidateSet('PASS', 'FAIL', 'NOTE')] [string] $Outcome, [string] $Check, [string] $Detail) {
        $colour = @{ PASS = 'Green'; FAIL = 'Red'; NOTE = 'DarkGray' }[$Outcome]
        Write-Host ('{0,-5} {1,-30} {2}' -f $Outcome, $Check, $Detail) -ForegroundColor $colour
    }

    if ($Invocation -ne '.') {
        Write-Host 'Nothing was changed: this script was run, not dot-sourced.' -ForegroundColor Red
        Write-Host 'A script that is run gets its own copy of the environment: with pwsh, a new process; with & or its path, a scope'
        Write-Host 'that this script keeps apart. Either way, the terminal you started it from keeps its own AZURE_CONFIG_DIR.'
        Write-Host 'Dot-source it instead, with a dot and a space before the path:'
        Write-Host ''
        Write-Host '  . infra/tools/Use-AzureProfile.ps1'
        # Safe only here: in a script that was run, exit ends the script. Dot-sourced, it would close the terminal.
        exit 1
    }

    if ($Clear) {
        if ($env:AZURE_CONFIG_DIR) {
            Remove-Item env:AZURE_CONFIG_DIR
            Write-Check PASS 'Azure CLI profile' 'AZURE_CONFIG_DIR removed: this terminal uses the usual Azure CLI sign-in again.'
        }
        else {
            Write-Check PASS 'Azure CLI profile' 'AZURE_CONFIG_DIR wasn''t set: this terminal already uses the usual sign-in.'
        }
        $global:LASTEXITCODE = 0
        return
    }

    . (Join-Path $Root 'infra/TimeLimit.ps1')
    $failed = $false

    # The folder, under the home folder, printed as ~ so the user name isn't.
    $leaf = ".azure-$Name"
    $folder = Join-Path $HOME $leaf
    $shown = "~/$leaf"
    if (Test-Path -LiteralPath $folder -PathType Leaf) {
        throw "$shown is a file, not a folder, so it can't hold a sign-in. Move it, or choose another -Name. AZURE_CONFIG_DIR wasn't changed."
    }
    if (-not (Test-Path -LiteralPath $folder)) {
        New-Item -ItemType Directory -Path $folder | Out-Null
        # The sign-in's tokens go here. A new folder in the home folder is the user's own on Windows already; elsewhere
        # it would be readable by others unless the umask says not.
        if (-not $IsWindows) {
            & chmod 700 $folder
            if ($LASTEXITCODE -ne 0) { throw "chmod couldn't make $shown readable by you only. AZURE_CONFIG_DIR wasn't changed." }
        }
        Write-Check NOTE 'Azure CLI profile folder' "Created $shown."
    }
    $env:AZURE_CONFIG_DIR = $folder
    Write-Check PASS 'Azure CLI profile' "This terminal now uses the $Name profile, $shown, until it closes or -Clear."

    $file = Join-Path $Root 'infra/entra/tenant.local.json'
    $allowed = $null
    if (-not (Test-Path -LiteralPath $file)) {
        Write-Check FAIL 'tenant.local.json' 'Missing. See 4.2 in docs/getting-started.md.'
        $failed = $true
    }
    else {
        $parsed = [guid]::Empty
        $value = try { (Get-Content -LiteralPath $file -Raw | ConvertFrom-Json).PSObject.Properties['tenantId']?.Value } catch { $null }
        if ([guid]::TryParse("$value", [ref]$parsed) -and $parsed -ne [guid]::Empty) { $allowed = $parsed.ToString() }
        else {
            Write-Check FAIL 'tenant.local.json' 'Its tenantId isn''t a GUID, or is the all-zero placeholder. See 4.2 in docs/getting-started.md.'
            $failed = $true
        }
    }

    $login = 'az login --tenant <your-tenant-id> --allow-no-subscriptions'
    $account = Invoke-WithTimeLimit az @('account', 'show', '--query', 'tenantId', '--output', 'tsv') -Seconds $Timeout
    $tenant = if ($account.Found -and -not $account.TimedOut -and $account.ExitCode -eq 0) {
        @($account.Lines) | Where-Object { "$_".Trim() } | Select-Object -First 1
    }
    if (-not $account.Found) {
        Write-Check FAIL 'Azure CLI' 'az isn''t on PATH. Install the Azure CLI: https://learn.microsoft.com/cli/azure/install-azure-cli'
        $failed = $true
    }
    elseif ($account.TimedOut) {
        Write-Check FAIL 'Azure CLI signed in' "az account show didn't answer within $Timeout seconds. It may be renewing the sign-in over a slow or blocked network: check the connection and any proxy, or sign in again with: $login"
        $failed = $true
    }
    elseif (-not $tenant) {
        Write-Check FAIL 'Azure CLI signed in' "The $Name profile isn't signed in. In this terminal, run: $login"
        $failed = $true
    }
    else {
        Write-Check PASS 'Azure CLI signed in' "The $Name profile is signed in."
        if ($allowed) {
            if ([string]::Equals("$tenant".Trim(), $allowed, [StringComparison]::OrdinalIgnoreCase)) {
                Write-Check PASS 'Azure CLI tenant' 'Matches tenant.local.json.'
            }
            else {
                Write-Check FAIL 'Azure CLI tenant' "Doesn't match tenant.local.json. Sign this profile in to the right tenant with: $login. Or fix the file: see 4.2 in docs/getting-started.md."
                $failed = $true
            }
        }
    }

    $global:LASTEXITCODE = if ($failed) { 1 } else { 0 }
} $UseAzureProfileName $UseAzureProfileClear.IsPresent $UseAzureProfileTimeout $MyInvocation.InvocationName (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent)
}
finally {
    # Dot-sourced, the parameters are variables in the terminal. Run, they are this script's own and go when it ends.
    if ($MyInvocation.InvocationName -eq '.') {
        Remove-Variable -Name UseAzureProfileName, UseAzureProfileClear, UseAzureProfileTimeout -ErrorAction SilentlyContinue
    }
}
