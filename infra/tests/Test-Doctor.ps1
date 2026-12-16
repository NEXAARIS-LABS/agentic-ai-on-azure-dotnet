#Requires -Version 7.2
<#
.SYNOPSIS
Offline tests of infra/doctor.ps1 and infra/TimeLimit.ps1, with stand-ins for the tools that answer or never return.

.DESCRIPTION
The doctor runs as it is, in a new PowerShell process with only the stand-ins on PATH, against a made-up clone in a
temporary folder, so the real user-secrets and tenant.local.json are never read. Each stand-in is a small program that
answers some commands and never returns from the others, so a test can show that each check stops at its time limit,
fails with what to do, and leaves nothing running. The memory, disk and port checks read this computer, so no test
depends on what they find. Exits with 1 if any check fails.

.EXAMPLE
pwsh infra/tests/Test-Doctor.ps1
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingWriteHost', '', Justification = 'A test report for a person.')]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$infra = Split-Path $PSScriptRoot -Parent
. (Join-Path $infra 'TimeLimit.ps1')
. (Join-Path $PSScriptRoot 'StandIns.ps1')

$doctor = Join-Path $infra 'doctor.ps1'
$pwsh = [Environment]::ProcessPath
# The time limit the doctor runs with here, in seconds, and the most a run may take with one check that never returns:
# the limit, plus starting PowerShell and the checks that answer at once.
$limit = 2
$oneHang = 30

# A made-up clone: global.json, an AppHost project whose user-secrets id belongs to no real secrets, and a pin file
# with a made-up tenant id.
$work = Join-Path ([IO.Path]::GetTempPath()) "doctor-tests-$([guid]::NewGuid().ToString('n'))"
$root = Join-Path $work 'clone'
$tenant = '11111111-1111-1111-1111-111111111111'
New-Item -ItemType Directory -Path (Join-Path $root 'src/AppHost'), (Join-Path $root 'infra/entra') | Out-Null
'{ "sdk": { "version": "10.0.404", "rollForward": "latestFeature" } }' | Set-Content (Join-Path $root 'global.json')
"<Project><PropertyGroup><UserSecretsId>doctor-tests-$([guid]::NewGuid().ToString('n'))</UserSecretsId></PropertyGroup></Project>" |
    Set-Content (Join-Path $root 'src/AppHost/AppHost.csproj')
@{ tenantId = $tenant } | ConvertTo-Json | Set-Content (Join-Path $root 'infra/entra/tenant.local.json')

# What each tool answers when nothing is wrong, by its first argument. A stand-in given fewer answers never returns from
# the commands left out.
$healthy = @{
    git    = @{ '--version' = 'git version 2.56.0'; '-C' = 'infra/entra/tenant.local.json' }
    docker = @{ '--version' = 'Docker version 29.0.0'; info = '8589934592' }
    dotnet = @{ '--list-sdks' = '10.0.405 [/made-up/sdk]'; 'dev-certs' = 'A valid certificate was found.' }
    az     = @{ version = '{"azure-cli": "2.85.0"}'; account = $tenant }
}

$script:Failures = 0
$script:Passes = 0
$script:LastRun = $null
function Test-Case([string] $Name, [scriptblock] $Check) {
    try {
        if ((& $Check) -eq $true) { Write-Host "ok    $Name"; $script:Passes++ }
        else {
            Write-Host "FAIL  $Name"
            # What the last doctor run printed as failures, and how long it took, to say why.
            if ($script:LastRun) {
                Write-Host "      exit $($script:LastRun.Exit), $([math]::Round($script:LastRun.Seconds, 1)) seconds, finished: $($script:LastRun.Finished)"
                $script:LastRun.Output -split "`n" | Where-Object { $_ -match '^(FAIL|SKIP)' } | ForEach-Object { Write-Host "      $_" }
            }
            $script:Failures++
        }
    }
    catch {
        Write-Host "FAIL  $Name : $($_.Exception.Message)"
        $script:Failures++
    }
}

# Runs the doctor with the healthy answers, changed by $Change: a tool's answers to replace, or $null to leave the tool
# out. Returns what it printed, its exit code and how many seconds it took.
function Invoke-Doctor([hashtable] $Change = @{}, [string[]] $Arguments = @(), [string] $Mode = 'Cpu') {
    $bin = Join-Path $work "bin-$([guid]::NewGuid().ToString('n'))"
    New-Item -ItemType Directory -Path $bin | Out-Null
    $tools = @{} + $healthy
    foreach ($tool in $Change.Keys) { $tools[$tool] = $Change[$tool] }
    foreach ($tool in $tools.Keys) { if ($null -ne $tools[$tool]) { New-StandInProgram $bin $tool $tools[$tool] } }

    $path = $env:PATH
    $modeBefore = $env:Ollama__Mode
    $watch = [Diagnostics.Stopwatch]::StartNew()
    try {
        $env:PATH = $bin
        $env:Ollama__Mode = $Mode
        # A limit on the doctor too, so that a broken time limit fails this test instead of hanging it.
        $run = Invoke-WithTimeLimit $pwsh (@('-NoProfile', '-NonInteractive', '-File', $doctor, '-Root', $root, '-TimeoutSeconds', "$limit") + $Arguments) -Seconds 180
    }
    finally {
        $env:PATH = $path
        $env:Ollama__Mode = $modeBefore
    }
    $text = (@($run.Lines) + @($run.Errors)) -join "`n"
    $script:LastRun = [pscustomobject]@{
        Output   = $text -replace "`e\[[0-9;]*m", ''
        Exit     = $run.ExitCode
        Finished = -not $run.TimedOut
        Seconds  = $watch.Elapsed.TotalSeconds
    }
    return $script:LastRun
}

# A check that stopped at the limit: the run finished in time, printed $Expected, and left no stand-in running.
function Test-Stopped($Run, [string] $Expected, [int] $Within = $oneHang) {
    $Run.Finished -and $Run.Seconds -lt $Within -and $Run.Exit -eq 1 -and $Run.Output -like $Expected -and (Test-NoStandInLeft)
}

try {
    Write-Host 'TimeLimit.ps1'

    $bin = Join-Path $work 'bin-time-limit'
    New-Item -ItemType Directory -Path $bin | Out-Null
    New-StandInProgram $bin 'made-up-tool' @{ '--version' = 'made-up-tool 1.2.3' }
    $tool = Join-Path $bin $(if ($IsWindows) { 'made-up-tool.cmd' } else { 'made-up-tool' })

    Test-Case 'a program that answers in time gives its output and exit code' {
        $run = Invoke-WithTimeLimit $tool @('--version') -Seconds 10
        $run.Found -and -not $run.TimedOut -and $run.ExitCode -eq 0 -and "$($run.Lines)" -eq 'made-up-tool 1.2.3'
    }

    Test-Case 'a program that never returns is stopped at the limit, with nothing left running' {
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $run = Invoke-WithTimeLimit $tool @('serve') -Seconds 1
        $run.TimedOut -and $watch.Elapsed.TotalSeconds -lt 10 -and @($run.Lines).Count -eq 0 -and (Test-NoStandInLeft)
    }

    New-StandInProgram $bin 'made-up-launcher' -LeaveRunning 'start'
    $launcher = Join-Path $bin $(if ($IsWindows) { 'made-up-launcher.cmd' } else { 'made-up-launcher' })
    Test-Case 'a program that exits but leaves a child holding its output is stopped at the limit too' {
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $run = Invoke-WithTimeLimit $launcher @('start') -Seconds 2
        $seconds = $watch.Elapsed.TotalSeconds
        # On Windows the time limit stops the child as well; elsewhere the test stops it.
        $gone = if ($IsWindows) { Test-NoStandInLeft } else { Stop-StandInLeft; Test-NoStandInLeft }
        $run.TimedOut -and $seconds -lt 10 -and $gone
    }

    Test-Case 'a command that isn''t there is reported as not found' {
        $run = Invoke-WithTimeLimit 'made-up-tool-that-is-not-installed' @('--version') -Seconds 1
        -not $run.Found -and -not $run.TimedOut
    }

    function Get-MadeUpLines { 'first'; 'second' }
    Test-Case 'a PowerShell function, such as a test''s stand-in, is called as it is, with its output' {
        $run = Invoke-WithTimeLimit 'Get-MadeUpLines' @() -Seconds 1
        $run.Found -and -not $run.TimedOut -and ($run.Lines -join ',') -eq 'first,second'
    }

    Write-Host 'doctor.ps1'

    $run = Invoke-Doctor -Arguments '-Entra'
    Test-Case 'with every tool answering, each tool check passes and none times out' {
        $run.Finished -and
        $run.Output -like '*PASS  .NET SDK*10.0.405*' -and
        $run.Output -like '*PASS  Git*git version 2.56.0*' -and
        $run.Output -like '*PASS  Docker command*Docker version 29.0.0*' -and
        $run.Output -like '*PASS  Docker engine running*' -and
        $run.Output -like '*PASS  Memory Docker can use*8 GiB*' -and
        $run.Output -like '*PASS  Azure CLI *azure-cli 2.85.0*' -and
        $run.Output -like '*PASS  tenant.local.json ignored*' -and
        $run.Output -like '*PASS  Azure CLI tenant*' -and
        $run.Output -like '*PASS  HTTPS developer certificate*' -and
        $run.Output -notlike "*didn't answer*" -and -not $run.Output.Contains($tenant)
    }

    $pinFile = Join-Path $root 'infra/entra/tenant.local.json'
    foreach ($case in @(
            @{ Name = 'isn''t valid JSON'; Text = "{ `"tenantId`": `"$tenant`" `"subscriptionId`": `"44444444-4444-4444-4444-444444444444`" }"; Expected = "*FAIL  tenant.local.json*Isn't valid JSON (line 1, position *). Write it again as in 4.2 of docs/getting-started.md.*" },
            @{ Name = 'is empty'; Text = ''; Expected = "*FAIL  tenant.local.json*Doesn't hold a JSON object. Write it again as in 4.2 of docs/getting-started.md.*" })) {
        Set-Content $pinFile $case.Text
        try { $run = Invoke-Doctor -Arguments '-Entra' }
        finally { @{ tenantId = $tenant } | ConvertTo-Json | Set-Content $pinFile }
        Test-Case "with -Entra, a tenant.local.json that $($case.Name) fails with a message of its own, without PowerShell's error or the id, and the checks go on" {
            $run.Finished -and $run.Exit -eq 1 -and
            $run.Output -like $case.Expected -and
            $run.Output -like '*PASS  tenant.local.json ignored*' -and
            $run.Output -like '*SKIP  Azure CLI tenant*Needs a valid tenant.local.json.*' -and
            $run.Output -notlike '*ConvertFrom-Json*' -and $run.Output -notlike '*Conversion from JSON*' -and -not $run.Output.Contains($tenant)
        }
    }

    $run = Invoke-Doctor -Change @{ docker = @{ '--version' = 'Docker version 29.0.0' } }
    Test-Case 'a Docker engine that never answers fails, says to start or restart Docker Desktop, and stops there' {
        (Test-Stopped $run "*FAIL  Docker engine running*docker info didn't answer within $limit seconds. Docker is installed but its engine isn't responding: start or restart Docker Desktop*") -and
        $run.Output -notlike '*Memory Docker can use*'
    }

    $run = Invoke-Doctor -Change @{ docker = @{} }
    Test-Case 'a docker command that never answers fails, and the engine check is skipped' {
        (Test-Stopped $run "*FAIL  Docker command*docker --version didn't answer within $limit seconds*") -and $run.Output -like '*SKIP  Docker engine running*'
    }

    $run = Invoke-Doctor -Change @{ git = @{} }
    Test-Case 'git that never answers fails, with what to do' {
        Test-Stopped $run "*FAIL  Git*git --version didn't answer within $limit seconds. Run it in a terminal*"
    }

    $run = Invoke-Doctor -Change @{ dotnet = @{} }
    Test-Case 'a .NET SDK that never answers fails, with what to do' {
        Test-Stopped $run "*FAIL  .NET SDK*dotnet --list-sdks didn't answer within $limit seconds*reinstall the .NET 10 SDK*"
    }

    $run = Invoke-Doctor -Change @{ 'nvidia-smi' = @{} } -Mode 'Gpu'
    Test-Case 'nvidia-smi that never answers fails, and points to the graphics driver' {
        Test-Stopped $run "*FAIL  NVIDIA graphics card*nvidia-smi didn't answer within $limit seconds*graphics driver*"
    }

    $run = Invoke-Doctor -Change @{ az = @{} } -Arguments '-Entra'
    Test-Case 'with -Entra, an Azure CLI that never answers fails, and its sign-in isn''t checked' {
        (Test-Stopped $run "*FAIL  Azure CLI *az version --output json didn't answer within $limit seconds*") -and $run.Output -notlike '*Azure CLI signed in*'
    }

    $run = Invoke-Doctor -Change @{ az = @{ version = '{"azure-cli": "2.85.0"}' } } -Arguments '-Entra'
    Test-Case 'with -Entra, az account show that never answers fails, and says to check the network or sign in again' {
        Test-Stopped $run "*FAIL  Azure CLI signed in*az account show didn't answer within $limit seconds*az login*"
    }

    $run = Invoke-Doctor -Change @{ az = @{ version = '{"azure-cli": "2.85.0"}'; account = '22222222-2222-2222-2222-222222222222' } } -Arguments '-Entra'
    Test-Case 'with -Entra, a sign-in to another tenant fails, names Use-AzureProfile.ps1 as the fix, and prints neither id' {
        $run.Finished -and $run.Exit -eq 1 -and
        $run.Output -like "*FAIL  Azure CLI tenant*Doesn't match tenant.local.json*. infra/tools/Use-AzureProfile.ps1*" -and
        -not $run.Output.Contains($tenant) -and -not $run.Output.Contains('22222222-2222-2222-2222-222222222222')
    }

    $run = Invoke-Doctor -Change @{ git = @{ '--version' = 'git version 2.56.0' } } -Arguments '-Entra'
    Test-Case 'with -Entra, git check-ignore that never answers fails, and says not to commit the file meanwhile' {
        Test-Stopped $run "*FAIL  tenant.local.json ignored*git check-ignore didn't answer within $limit seconds*Don't commit the file meanwhile*"
    }

    $run = Invoke-Doctor -Change @{ dotnet = @{ '--list-sdks' = '10.0.405 [/made-up/sdk]' } } -Arguments '-Entra'
    Test-Case 'with -Entra, dotnet dev-certs that never answers fails, and says it may be waiting for a prompt' {
        Test-Stopped $run "*FAIL  HTTPS developer certificate*dotnet dev-certs didn't answer within $limit seconds*prompt*"
    }

    # Six calls never return: dotnet, git, docker, az, git check-ignore and dotnet dev-certs.
    $run = Invoke-Doctor -Change @{ git = @{}; docker = @{}; dotnet = @{}; az = @{} } -Arguments '-Entra'
    Test-Case 'with every tool stuck, each check fails in turn and the doctor still finishes' {
        (Test-Stopped $run '*FAIL  .NET SDK*' -Within ($oneHang + 6 * $limit)) -and
        ([regex]::Matches($run.Output, "didn't answer within $limit seconds").Count -eq 6)
    }
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}

Write-Host ''
Write-Host "Run: $($script:Passes + $script:Failures), passed: $script:Passes, skipped: 0, failed: $script:Failures."
# Explicitly, because the doctor runs above leave $LASTEXITCODE at 1, and GitHub's pwsh shell exits with it.
if ($script:Failures -gt 0) { exit 1 }
exit 0
