#Requires -Version 7.2
# Programs that stand in for a tool in the offline tests, so that a test can show what a check does when the tool never
# returns. A PowerShell function stand-in runs inside the script under test and can't be stopped, so the time limit
# doesn't apply to it. A program runs as its own process, as the real tool does, and it does.

# How long a stand-in that doesn't answer sleeps for. The number also marks its processes, so that a test can show that
# none is left running once the time limit has stopped it.
$script:StandInSleep = 4321

# Writes a program called $Name into $Folder. Called with a first argument that $Answers holds, it prints that answer
# and exits with 0. Called with any other, it never returns, like a tool waiting on something stuck.
function New-StandInProgram([string] $Folder, [string] $Name, [hashtable] $Answers = @{}) {
    $keys = @($Answers.Keys)
    if ($IsWindows) {
        # A batch file. The full path to ping, because a test may run with only the stand-ins on PATH.
        $ping = (Get-Command ping -CommandType Application | Select-Object -First 1).Source
        $lines = @('@echo off')
        for ($i = 0; $i -lt $keys.Count; $i++) { $lines += "if `"%~1`"==`"$($keys[$i])`" goto answer$i" }
        $lines += "`"$ping`" -n $script:StandInSleep 127.0.0.1 >nul", 'exit /b 1'
        for ($i = 0; $i -lt $keys.Count; $i++) {
            # Escaped for the batch file: ^ before the characters it would act on, and % doubled.
            $text = ($Answers[$keys[$i]] -replace '%', '%%') -replace '([\^<>|&])', '^$1'
            $lines += ":answer$i", "echo $text", 'exit /b 0'
        }
        Set-Content -Path (Join-Path $Folder "$Name.cmd") -Value $lines -Encoding ascii
        return
    }

    $sleep = (Get-Command sleep -CommandType Application | Select-Object -First 1).Source
    $lines = @('#!/bin/sh')
    foreach ($key in $keys) {
        $text = "'" + ($Answers[$key] -replace "'", "'\''") + "'"
        $lines += "if [ `"`$1`" = '$key' ]; then printf '%s\n' $text; exit 0; fi"
    }
    $lines += "exec '$sleep' $script:StandInSleep"
    $file = Join-Path $Folder $Name
    [IO.File]::WriteAllText($file, ($lines -join "`n") + "`n")
    [IO.File]::SetUnixFileMode($file, [IO.UnixFileMode]'UserRead, UserWrite, UserExecute')
}

# True once no stand-in that never answered is still running. It waits up to five seconds, because a stopped process
# can take a moment to go.
function Test-NoStandInLeft {
    for ($i = 0; $i -lt 50; $i++) {
        $left = @(if ($IsWindows) {
                Get-CimInstance Win32_Process -Filter "Name = 'PING.EXE'" -OperationTimeoutSec 10 | Where-Object CommandLine -like "*-n $script:StandInSleep *"
            }
            else {
                Get-Process -Name sleep -ErrorAction SilentlyContinue | Where-Object CommandLine -like "*$script:StandInSleep*"
            })
        if ($left.Count -eq 0) { return $true }
        Start-Sleep -Milliseconds 100
    }
    return $false
}
