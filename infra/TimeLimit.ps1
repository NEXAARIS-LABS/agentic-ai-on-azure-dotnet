#Requires -Version 7.2
# Runs a program with a time limit, so that a check whose tool never answers fails with a reason instead of hanging.
# doctor.ps1 loads this file, and so does infra/entra/Common.ps1, for the deploy and Entra scripts.

# Runs $Command with $Arguments and returns:
# - Found: false if there is no such command;
# - TimedOut: true if it was stopped at the time limit;
# - ExitCode, Lines (what it printed) and Errors (what it printed as errors).
# With a limit, a program runs as its own process, and it is stopped, with everything it started, once the limit
# passes. Its input is closed, so a program that asks a question gets no answer rather than waiting for one. Without a
# limit, or for a PowerShell function, such as the offline tests' stand-ins, it is called as PowerShell calls it.
function Invoke-WithTimeLimit {
    param(
        [Parameter(Mandatory)] [string] $Command,
        [string[]] $Arguments = @(),
        # 0 for no limit.
        [int] $Seconds = 0
    )

    $notFound = [pscustomobject]@{ Found = $false; TimedOut = $false; ExitCode = $null; Lines = @(); Errors = @() }
    $found = Get-Command $Command -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $found) { return $notFound }

    if ($Seconds -le 0 -or $found.CommandType -ne 'Application') {
        $errors = [Collections.Generic.List[string]]::new()
        $global:LASTEXITCODE = 0
        try {
            $lines = @(& $Command @Arguments 2>&1 | ForEach-Object {
                    if ($_ -is [Management.Automation.ErrorRecord]) { $errors.Add("$_") } else { "$_" }
                })
        }
        catch [Management.Automation.CommandNotFoundException] {
            return $notFound
        }
        return [pscustomobject]@{ Found = $true; TimedOut = $false; ExitCode = $global:LASTEXITCODE; Lines = $lines; Errors = $errors.ToArray() }
    }

    $start = [Diagnostics.ProcessStartInfo]::new($found.Source)
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    # The encoding PowerShell itself reads a program's output in.
    $start.StandardOutputEncoding = [Console]::OutputEncoding
    $start.StandardErrorEncoding = [Console]::OutputEncoding

    $process = [Diagnostics.Process]::Start($start)
    try {
        $process.StandardInput.Close()
        $output = $process.StandardOutput.ReadToEndAsync()
        $errorOutput = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($Seconds * 1000)) {
            try { $process.Kill($true) } catch [InvalidOperationException] { }
            return [pscustomobject]@{ Found = $true; TimedOut = $true; ExitCode = $null; Lines = @(); Errors = @() }
        }

        # Waits for the output to be read to its end, which the timed wait doesn't.
        $process.WaitForExit()
        $global:LASTEXITCODE = $process.ExitCode
        $split = { param($Text) @("$Text" -split '\r?\n' | Where-Object { $_ -ne '' }) }
        return [pscustomobject]@{
            Found    = $true
            TimedOut = $false
            ExitCode = $process.ExitCode
            Lines    = & $split $output.Result
            Errors   = & $split $errorOutput.Result
        }
    }
    finally {
        $process.Dispose()
    }
}
