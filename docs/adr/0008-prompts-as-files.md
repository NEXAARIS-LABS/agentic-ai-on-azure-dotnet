# 8. Keep prompts in files and test them with plain checks

**Status:** accepted, December 2026

## Context

A small change to a prompt can change every reply. Prompts need versions, reviews and tests, and a trace should show which version produced a reply.

## Decision

- Keep each prompt in its own Markdown file with YAML front matter, read with `YamlDotNet`. The files are built into the app and checked at start-up.
- Let each prompt own its temperature, top_p and reply length, because they are tuned together.
- Test replies with plain checks on a small golden set, not with `Microsoft.Extensions.AI.Evaluation`. Its quality evaluators use a second model as the judge, and Microsoft has [tuned them for models such as GPT-4o](https://devblogs.microsoft.com/dotnet/evaluate-the-quality-of-your-ai-applications-with-ease/). A small local model is not a reliable judge.

## Consequences

The golden set is free and runs offline, but it can't judge tone or overall quality. Stage 5 can add the evaluation packages with a hosted model as the judge. Changing a prompt means releasing the app.
