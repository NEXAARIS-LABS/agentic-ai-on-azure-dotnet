#Requires -Version 7.2
<#
.SYNOPSIS
Tests Test-DocumentationVoice.ps1 against files written for the purpose: each phrase it must catch, and neutral text
it must let through.
#>
$ErrorActionPreference = 'Stop'

$check = Join-Path $PSScriptRoot 'Test-DocumentationVoice.ps1'
$folder = Join-Path ([IO.Path]::GetTempPath()) "voice-$([Guid]::NewGuid().ToString('n'))"
New-Item -ItemType Directory -Path $folder | Out-Null
$failures = 0

function Invoke-Check([string] $Text) {
    $file = Join-Path $folder "$([Guid]::NewGuid().ToString('n')).md"
    Set-Content -Path $file -Value $Text
    $output = & pwsh -NoProfile -File $check -Path $file 2>&1 | Out-String
    [pscustomobject]@{ Exit = $LASTEXITCODE; Output = $output }
}

function Test-Case([string] $Name, [bool] $Passed) {
    Write-Host ("{0} {1}" -f $(if ($Passed) { 'PASS' } else { 'FAIL' }), $Name)
    if (-not $Passed) { $script:failures++ }
}

try {
    $caught = @(
        'If it still says False, stop and tell me.'
        'Ask me before you run it.'
        'Let me know when it is green.'
        'Paste its output into the conversation.'
        'Paste this output to the maintainer before going on.'
        'Run it again, then paste the output.'
        'In Cost Management, note and paste the total.'
        "The list has ids: don't paste it."
        "You don't run the evaluation: I do."
        'Keep this conversation open.'
        "You don't run the evaluation: I run it."
        "I'll give you the estimate first."
        'Before each run I give you its estimate.'
        'I stop and ask if the spend passes £10.'
        'I wait for your go.'
        'Each run needs its own go: on your go.'
        'If it fails, ask Claude.'
        'Ask the AI assistant to read the log.'
        'Ask Copilot to fix it.'
    )
    foreach ($text in $caught) {
        $run = Invoke-Check $text
        Test-Case "Catches: $text" ($run.Exit -eq 1 -and $run.Output -match 'Found \d+\.')
    }

    $neutral = @(
        'Built with help from Claude Code.'
        'If it still says False, stop. Do not change a setting to get past it.'
        'The chat remembers the conversation for a day.'
        'The earlier turns stay in the conversation.'
        'What should I do with a swollen battery?'
        'When do parts arrive if I order them on Monday?'
        'Retrieved text is checked against instructions addressed to an AI assistant.'
        'Run the evaluation yourself: each run prints its estimate first.'
        'The maintainer ran them. All passed.'
        'Showing menus and sending messages are different things.'
    )
    foreach ($text in $neutral) {
        $run = Invoke-Check $text
        Test-Case "Lets through: $text" ($run.Exit -eq 0 -and $run.Output -match 'none found')
    }

    $run = Invoke-Check "Line one is fine.`nLine two: tell me.`nLine three: on your go."
    Test-Case 'Reports each match by line' ($run.Exit -eq 1 -and $run.Output -match ':2: ''tell me''' -and $run.Output -match ':3: ''your go''')
}
finally {
    Remove-Item -Recurse -Force $folder
}

Write-Host ''
if ($failures -gt 0) {
    Write-Host "$failures failed."
    exit 1
}
Write-Host 'All passed.'
exit 0
