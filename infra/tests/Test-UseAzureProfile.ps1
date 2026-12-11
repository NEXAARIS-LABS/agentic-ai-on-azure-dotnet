#Requires -Version 7.2
<#
.SYNOPSIS
Offline tests of infra/tools/Use-AzureProfile.ps1, with a stand-in for the Azure CLI. They reach no tenant.

.DESCRIPTION
Each test runs the script in a new PowerShell process, from a copy in a made-up clone with a made-up tenant.local.json,
with a made-up home folder and only a stand-in for az on PATH. The stand-in records every call, answers az account show
with the tenant a test gives it, or as the Azure CLI does when it isn't signed in, or never answers. So the tests show
what is set, what is printed and that az login is never run, on any system, CI's Linux included. Exits with 1 if any
check fails.

.EXAMPLE
pwsh infra/tests/Test-UseAzureProfile.ps1
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingWriteHost', '', Justification = 'A test report for a person.')]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$infra = Split-Path $PSScriptRoot -Parent
. (Join-Path $infra 'TimeLimit.ps1')
. (Join-Path $PSScriptRoot 'StandIns.ps1')

$pwsh = [Environment]::ProcessPath
$work = Join-Path ([IO.Path]::GetTempPath()) "profile-tests-$([guid]::NewGuid().ToString('n'))"
$root = Join-Path $work 'clone'
$tenant = '11111111-1111-1111-1111-111111111111'
$otherTenant = '22222222-2222-2222-2222-222222222222'
New-Item -ItemType Directory -Path (Join-Path $root 'infra/tools'), (Join-Path $root 'infra/entra') | Out-Null
Copy-Item (Join-Path $infra 'tools/Use-AzureProfile.ps1') (Join-Path $root 'infra/tools')
Copy-Item (Join-Path $infra 'TimeLimit.ps1') (Join-Path $root 'infra')
$pin = Join-Path $root 'infra/entra/tenant.local.json'
$script = Join-Path $root 'infra/tools/Use-AzureProfile.ps1'
# chmod, which the script runs off Windows, found now: the tests run with only the stand-ins on PATH.
$chmod = if (-not $IsWindows) { (Get-Command chmod -CommandType Application | Select-Object -First 1).Source }

# A stand-in az that writes each call's arguments to $Log, and answers az account show with $Tenant, or, with no tenant,
# as the Azure CLI does when it isn't signed in.
function New-AzStandIn([string] $Folder, [string] $Tenant, [string] $Log) {
    if ($IsWindows) {
        $answer = if ($Tenant) { "echo $Tenant", 'exit /b 0' } else { "echo ERROR: Please run 'az login' to setup account. 1>&2", 'exit /b 1' }
        $lines = @('@echo off', "echo %*>>`"$Log`"", 'if "%~1"=="account" goto account', 'exit /b 2', ':account') + $answer
        Set-Content -Path (Join-Path $Folder 'az.cmd') -Value $lines -Encoding ascii
        return
    }
    $answer = if ($Tenant) { "printf '%s\n' '$Tenant'; exit 0" } else { "echo \`"ERROR: Please run 'az login' to setup account.\`" >&2; exit 1" }
    $lines = @('#!/bin/sh', "printf '%s\n' `"`$*`" >> '$Log'", "if [ `"`$1`" = 'account' ]; then $answer; fi", 'exit 2')
    $file = Join-Path $Folder 'az'
    [IO.File]::WriteAllText($file, ($lines -join "`n") + "`n")
    & $chmod +x $file
}

# Runs $Command in a new PowerShell process, with $HomeFolder as the home folder, only $Bin on PATH (and chmod off Windows),
# and AZURE_CONFIG_DIR as $ConfigDir, or unset. Returns what it printed, without colours, and its exit code.
function Invoke-Pwsh([string] $Command, [string] $Bin, [string] $HomeFolder, [string] $ConfigDir = $null, [string[]] $Arguments = @()) {
    if (-not $IsWindows -and -not (Test-Path (Join-Path $Bin 'chmod'))) {
        [IO.File]::WriteAllText((Join-Path $Bin 'chmod'), "#!/bin/sh`nexec '$chmod' `"`$@`"`n")
        & $chmod +x (Join-Path $Bin 'chmod')
    }
    $saved = @{ PATH = $env:PATH; HOME = $env:HOME; USERPROFILE = $env:USERPROFILE; AZURE_CONFIG_DIR = $env:AZURE_CONFIG_DIR }
    try {
        $env:PATH = $Bin
        $env:HOME = $HomeFolder
        $env:USERPROFILE = $HomeFolder
        if ($ConfigDir) { $env:AZURE_CONFIG_DIR = $ConfigDir } else { Remove-Item env:AZURE_CONFIG_DIR -ErrorAction SilentlyContinue }
        $all = if ($Command) { @('-NoProfile', '-NonInteractive', '-Command', $Command) } else { @('-NoProfile', '-NonInteractive') + $Arguments }
        $run = Invoke-WithTimeLimit $pwsh $all -Seconds 120
    }
    finally {
        foreach ($name in $saved.Keys) {
            if ($null -ne $saved[$name]) { Set-Item "env:$name" $saved[$name] } else { Remove-Item "env:$name" -ErrorAction SilentlyContinue }
        }
    }
    [pscustomobject]@{
        Output = ((@($run.Lines) + @($run.Errors)) -join "`n") -replace "`e\[[0-9;]*m", ''
        Exit   = $run.ExitCode
        Done   = -not $run.TimedOut
    }
}

# A new made-up home folder, a folder for the stand-in, and its call log.
function New-Case([string] $Tenant = $tenant, [switch] $NoAz, [switch] $Hang) {
    $case = Join-Path $work "case-$([guid]::NewGuid().ToString('n'))"
    $bin = Join-Path $case 'bin'
    $homeFolder = Join-Path $case 'made-up-home'
    New-Item -ItemType Directory -Path $bin, $homeFolder | Out-Null
    $log = Join-Path $case 'az-calls.txt'
    if ($Hang) { New-StandInProgram $bin 'az' @{ version = '{"azure-cli": "2.85.0"}' } }
    elseif (-not $NoAz) { New-AzStandIn $bin $Tenant $log }
    [pscustomobject]@{ Bin = $bin; Home = $homeFolder; Log = $log }
}

# The comma keeps an empty list a list: PowerShell would otherwise return nothing, which has no Count.
function Get-Calls($Case) { if (Test-Path $Case.Log) { return ,@(Get-Content $Case.Log) } else { return ,@() } }

# Dot-sources the script with $Arguments, then prints what it left: AZURE_CONFIG_DIR, the exit code, and how many of its
# variables and functions are still in the terminal.
function Invoke-DotSourced($Case, [string] $Arguments = '', [string] $ConfigDir = $null) {
    # In a terminal, an error ends only the command that raised it; here it would end them all, so it is caught and
    # printed, and the lines after it still run. try is no new scope: dot-sourcing in it still reaches the terminal's.
    $command = "try { . '$script' $Arguments } catch { 'ERROR: ' + `$_.Exception.Message }; " +
        "`$code = `$LASTEXITCODE; " +
        "'CONFIG=' + `$env:AZURE_CONFIG_DIR; 'EXIT=' + `$code; " +
        "'LEFT=' + @(Get-Variable UseAzureProfile*, Name, Clear, Timeout, Root, folder, account -ErrorAction SilentlyContinue).Count; " +
        "'FUNCTIONS=' + @(Get-Command Write-Check, Invoke-WithTimeLimit, Stop-ProcessTree -ErrorAction SilentlyContinue).Count"
    Invoke-Pwsh $command $Case.Bin $Case.Home $ConfigDir
}

$script:Passes = 0
$script:Failures = 0
function Test-Case([string] $Name, [scriptblock] $Check) {
    try {
        if ((& $Check) -eq $true) { Write-Host "ok    $Name"; $script:Passes++ }
        else { Write-Host "FAIL  $Name"; if ($script:Last) { $script:Last.Output -split "`n" | ForEach-Object { Write-Host "      $_" } }; $script:Failures++ }
    }
    catch {
        Write-Host "FAIL  $Name : $($_.Exception.Message)"
        $script:Failures++
    }
}

# Nothing the script printed names the tenant, the made-up home folder or the folder's full path. The lines the test
# itself prints, such as CONFIG=, are left out.
function Test-NothingNamed($Run, $Case) {
    $printed = ($Run.Output -split "`n" | Where-Object { $_ -notmatch '^(CONFIG|EXIT|LEFT|FUNCTIONS)=' }) -join "`n"
    -not $printed.Contains($tenant) -and -not $printed.Contains($otherTenant) -and -not $printed.Contains($Case.Home)
}

try {
    Write-Host 'Use-AzureProfile.ps1'
    @{ tenantId = $tenant } | ConvertTo-Json | Set-Content $pin

    $case = New-Case
    $script:Last = $run = Invoke-DotSourced $case
    $folder = Join-Path $case.Home '.azure-agentic-ai'
    Test-Case 'dot-sourced, it sets AZURE_CONFIG_DIR to ~/.azure-agentic-ai, creating the folder' {
        $run.Output -like "*CONFIG=$folder*" -and (Test-Path -LiteralPath $folder -PathType Container) -and
        $run.Output -like '*NOTE  Azure CLI profile folder*Created ~/.azure-agentic-ai.*' -and
        $run.Output -like '*PASS  Azure CLI profile*agentic-ai profile, ~/.azure-agentic-ai*'
    }
    Test-Case 'signed in to the tenant in tenant.local.json, it passes both checks and sets the exit code to 0' {
        $run.Output -like '*PASS  Azure CLI signed in*' -and $run.Output -like '*PASS  Azure CLI tenant*Matches tenant.local.json.*' -and
        $run.Output -like '*EXIT=0*' -and $run.Output -notlike '*FAIL*'
    }
    Test-Case 'it asks the Azure CLI only az account show, and never runs az login' {
        $calls = Get-Calls $case
        $calls.Count -eq 1 -and $calls[0] -like 'account show*' -and @($calls | Where-Object { $_ -like '*login*' }).Count -eq 0
    }
    Test-Case 'it prints no tenant id, and no path under the home folder' { Test-NothingNamed $run $case }
    Test-Case 'it leaves none of its variables or functions in the terminal' { $run.Output -like '*LEFT=0*' -and $run.Output -like '*FUNCTIONS=0*' }
    if (-not $IsWindows) {
        Test-Case 'off Windows, the new folder is readable by its owner only' {
            # UnixMode comes with PowerShell 7.3; before that, ls -ld gives the same text.
            $item = Get-Item -LiteralPath $folder -Force
            $mode = if ($item.PSObject.Properties['UnixMode']) { $item.UnixMode } else { "$(& ls -ld $folder)".Substring(0, 10) }
            $mode -eq 'drwx------'
        }
    }

    $script:Last = $run = Invoke-DotSourced $case
    Test-Case 'run again, it uses the folder that is there, and creates nothing' {
        $run.Output -like "*CONFIG=$folder*" -and $run.Output -notlike '*Created*' -and $run.Output -like '*EXIT=0*'
    }

    $case = New-Case
    $script:Last = $run = Invoke-DotSourced $case '-Name work-tenant'
    Test-Case '-Name work-tenant uses ~/.azure-work-tenant' {
        $run.Output -like "*CONFIG=$(Join-Path $case.Home '.azure-work-tenant')*" -and $run.Output -like '*work-tenant profile, ~/.azure-work-tenant*'
    }

    $case = New-Case -Tenant $otherTenant
    $script:Last = $run = Invoke-DotSourced $case
    Test-Case 'signed in to another tenant, it fails the tenant check, and prints the az login command without either id' {
        $run.Output -like '*PASS  Azure CLI signed in*' -and
        $run.Output -like "*FAIL  Azure CLI tenant*Doesn't match tenant.local.json*az login --tenant <your-tenant-id> --allow-no-subscriptions*" -and
        $run.Output -like '*EXIT=1*' -and (Test-NothingNamed $run $case)
    }

    $case = New-Case -Tenant ''
    $script:Last = $run = Invoke-DotSourced $case
    Test-Case 'not signed in, it says so and prints the az login command to run, and runs no az login' {
        $run.Output -like "*FAIL  Azure CLI signed in*agentic-ai profile isn't signed in*az login --tenant <your-tenant-id> --allow-no-subscriptions*" -and
        $run.Output -like "*CONFIG=$(Join-Path $case.Home '.azure-agentic-ai')*" -and $run.Output -like '*EXIT=1*' -and
        @(Get-Calls $case | Where-Object { $_ -like '*login*' }).Count -eq 0
    }

    $case = New-Case -NoAz
    $script:Last = $run = Invoke-DotSourced $case
    Test-Case 'without the Azure CLI, it still sets the profile, and fails saying to install it' {
        $run.Output -like '*PASS  Azure CLI profile*' -and $run.Output -like '*FAIL  Azure CLI *az isn''t on PATH*' -and $run.Output -like '*EXIT=1*'
    }

    $case = New-Case -Hang
    $script:Last = $run = Invoke-DotSourced $case '-TimeoutSeconds 2'
    Test-Case 'an Azure CLI that never answers is stopped at the time limit, and nothing is left running' {
        $run.Done -and $run.Output -like "*FAIL  Azure CLI signed in*didn't answer within 2 seconds*" -and $run.Output -like '*EXIT=1*' -and (Test-NoStandInLeft)
    }
    Stop-StandInLeft

    Remove-Item $pin
    $case = New-Case
    $script:Last = $run = Invoke-DotSourced $case
    Test-Case 'without tenant.local.json, it fails that check and still says whether the profile is signed in' {
        $run.Output -like '*FAIL  tenant.local.json*Missing*' -and $run.Output -like '*PASS  Azure CLI signed in*' -and
        $run.Output -notlike '*Azure CLI tenant*' -and $run.Output -like '*EXIT=1*'
    }
    @{ tenantId = '00000000-0000-0000-0000-000000000000' } | ConvertTo-Json | Set-Content $pin
    $script:Last = $run = Invoke-DotSourced $case
    Test-Case 'with the all-zero placeholder in tenant.local.json, it fails that check' {
        $run.Output -like '*FAIL  tenant.local.json*placeholder*' -and $run.Output -like '*EXIT=1*'
    }
    @{ tenantId = $tenant } | ConvertTo-Json | Set-Content $pin

    $case = New-Case
    $set = Join-Path $case.Home '.azure-agentic-ai'
    $script:Last = $run = Invoke-DotSourced $case '-Clear' $set
    Test-Case '-Clear removes AZURE_CONFIG_DIR, and asks the Azure CLI nothing' {
        $run.Output -match '(?m)^CONFIG=$' -and $run.Output -like '*PASS  Azure CLI profile*AZURE_CONFIG_DIR removed*' -and
        (Get-Calls $case).Count -eq 0 -and $run.Output -like '*LEFT=0*'
    }
    $script:Last = $run = Invoke-DotSourced $case '-Clear'
    Test-Case '-Clear with nothing set says so' { $run.Output -like '*AZURE_CONFIG_DIR wasn''t set*' -and $run.Output -like '*EXIT=0*' }

    # A file where the profile's folder would be: the script stops with an error, which is the way out that skips its
    # last lines unless they are in a finally clause.
    $case = New-Case
    Set-Content -LiteralPath (Join-Path $case.Home '.azure-agentic-ai') -Value 'not a folder'
    $script:Last = $run = Invoke-DotSourced $case
    Test-Case 'a file where the folder should be stops it with an error, sets nothing, and still leaves no variable behind' {
        $run.Output -like '*~/.azure-agentic-ai is a file, not a folder*AZURE_CONFIG_DIR wasn''t changed*' -and
        $run.Output -match '(?m)^CONFIG=$' -and $run.Output -like '*LEFT=0*' -and $run.Output -like '*FUNCTIONS=0*' -and (Get-Calls $case).Count -eq 0
    }

    $case = New-Case
    $script:Last = $run = Invoke-DotSourced $case "-Name '../elsewhere'"
    Test-Case 'a profile name that isn''t a plain name is refused, and nothing is set or created' {
        $run.Output -like '*A profile name is letters*Nothing was changed*' -and $run.Output -match '(?m)^CONFIG=$' -and
        @(Get-ChildItem -LiteralPath $case.Home -Force -Filter '.azure-*').Count -eq 0
    }

    $case = New-Case
    $script:Last = $run = Invoke-Pwsh $null $case.Bin $case.Home -Arguments @('-File', $script)
    Test-Case 'run with pwsh rather than dot-sourced, it changes nothing, explains why, and exits with 1' {
        $run.Exit -eq 1 -and $run.Output -like '*Nothing was changed: this script was run, not dot-sourced.*' -and
        $run.Output -like '*  . infra/tools/Use-AzureProfile.ps1*' -and (Get-Calls $case).Count -eq 0 -and
        @(Get-ChildItem -LiteralPath $case.Home -Force -Filter '.azure-*').Count -eq 0
    }
    $script:Last = $run = Invoke-Pwsh "& '$script'; 'CONFIG=' + `$env:AZURE_CONFIG_DIR" $case.Bin $case.Home
    Test-Case 'run with & in a terminal, it leaves that terminal''s AZURE_CONFIG_DIR as it was' {
        $run.Output -like '*not dot-sourced*' -and $run.Output -match '(?m)^CONFIG=$'
    }
}
finally {
    Stop-StandInLeft
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}

Write-Host ''
Write-Host "Run: $($script:Passes + $script:Failures), passed: $script:Passes, failed: $script:Failures."
if ($script:Failures -gt 0) { exit 1 }
exit 0
