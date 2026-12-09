#Requires -Version 7.2
<#
.SYNOPSIS
Fails if public documentation, script help or script output speaks as an assistant, or refers to a conversation.

.DESCRIPTION
Public documentation is written for any reader, in a neutral voice, as CONTRIBUTING.md says. Every step is a command
the reader runs. Nothing refers to an assistant, a conversation or "me", or sends the reader to an assistant for help.

It checks the tracked Markdown files and the PowerShell scripts, whose help and output the reader sees. It leaves out:
- the sample company documents, which are the app's data;
- the prompts, which are written to the model, not to a reader;
- the evaluation page and its saved results, which quote the model's answers and are generated from them;
- this check and its test, which list the phrases.

It prints each match as path:line and the phrase, and exits with 1 if there is any.

.PARAMETER Path
Files to check instead of the tracked ones. The self-test uses it.

.EXAMPLE
pwsh .github/scripts/Test-DocumentationVoice.ps1
#>
[CmdletBinding()]
param(
    [string[]] $Path
)

$ErrorActionPreference = 'Stop'

# Each pattern is matched without regard to case, on one line at a time.
$phrases = [ordered]@{
    'tell me'                         = '\btell me\b'
    'ask me'                          = '\bask me\b'
    'show me'                         = '\bshow me\b'
    'send me'                         = '\bsend me\b'
    'give me'                         = '\bgive me\b'
    'let me know'                     = '\blet me know\b'
    'paste into a conversation'       = '\bpaste\b.{0,60}\b(conversation|chat|assistant|maintainer)\b'
    'paste the output'                = '\bpaste (this|that|its|the|your) output\b'
    'paste it'                        = '\bpaste (it|them|the total)\b'
    'this conversation'               = '\b(this|our) conversation\b'
    'I run'                           = '\bI run\b'
    'I do'                            = '\bI do\.'
    "I'll or I will"                  = "\bI('ll| will)\b"
    'I give you'                      = '\bI give you\b'
    'I stop'                          = '\bI stop\b'
    'I wait'                          = '\bI wait\b'
    'I confirm'                       = '\bI confirm\b'
    'your go'                         = '\b(on )?your go\b'
    'ask an assistant'                = '\bask (claude|copilot|chatgpt|gemini|(the|an|your) (ai )?assistant)\b'
}

# The app's data, the prompts, the pages and results that quote the model's answers, and this check and its test.
$excluded = '^(samples/|prompts/|tests/EvaluationTests/results/|docs/evaluation\.md$|\.github/scripts/Test-DocumentationVoice)'

if (-not $Path) {
    $root = (git rev-parse --show-toplevel).Trim()
    Push-Location $root
    try {
        $Path = @(git ls-files -- '*.md' '*.ps1' | Where-Object { $_ -notmatch $excluded })
    }
    finally {
        Pop-Location
    }
    $Path = @($Path | ForEach-Object { Join-Path $root $_ })
}

$found = 0
foreach ($file in $Path) {
    $number = 0
    foreach ($line in [IO.File]::ReadLines($file)) {
        $number++
        foreach ($phrase in $phrases.GetEnumerator()) {
            if ($line -match $phrase.Value) {
                $shown = if ($root) { [IO.Path]::GetRelativePath($root, $file) -replace '\\', '/' } else { $file }
                Write-Host "${shown}:${number}: '$($phrase.Key)'"
                $found++
            }
        }
    }
}

if ($found -gt 0) {
    Write-Host ''
    Write-Host "Found $found. Write for any reader, in a neutral voice: see CONTRIBUTING.md."
    exit 1
}
Write-Host "Checked $($Path.Count) files: none found."
exit 0
