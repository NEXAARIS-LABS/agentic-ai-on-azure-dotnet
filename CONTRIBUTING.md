# Contributing

Issues and pull requests are welcome. For anything larger than a small fix, please open an issue first so we can agree the approach.

Before you open a pull request, run:

```shell
dotnet build AgenticAi.slnx
dotnet format AgenticAi.slnx --verify-no-changes
dotnet test --solution AgenticAi.slnx
```

- Dependencies point inwards. The architecture tests fail if they don't.
- To add or change a prompt, follow [docs/prompt-engineering.md](docs/prompt-engineering.md).
- Keep secrets out of the repo. Use [user secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets) or environment variables.
- If you add a pattern or make a design decision, update `docs/patterns.md` or add an ADR to `docs/adr`.
- Write documentation in British English.
- Write public documentation for any reader, in a neutral voice. Every step is a command the reader runs, with what they should see and what to do if they don't. Never refer to an assistant, a conversation or "me", and never send the reader to an assistant for help: readers use different tools, or none. Script help and output follow the same rule. The **Documentation voice** check in CI fails on first-person and conversation phrases; [the check](.github/scripts/Test-DocumentationVoice.ps1) lists them.

## The evaluation gate

A pull request that changes the prompts, the code or the evaluation sets waits about 30 minutes for the **Evaluation gate** check. It asks four sets of questions and the page's example questions with the `small` profile on a GitHub-hosted runner. It fails if the answers get worse than the baseline in `tests/EvaluationTests/gate-baseline.json`, or if any example is answered wrongly: an example must be a question in the gate's tools or documents set.

- **If it fails,** its job summary shows which measure and by how much. [Decision 23](docs/adr/0023-evaluation-gate.md#rerunning-after-a-failure) says when to rerun the failed jobs (`gh run rerun <run id> --failed`) and when to fix the change.
- **Multi-turn is checked only for a large drop.** Its answers vary from run to run, so its floor is far below its usual score. A small loss there is caught by the local evaluation before a release, not by CI. Run the multi-turn set locally if your change touches follow-up questions.
- **The baseline changes only in a pull request of its own,** whose `reason` says why. The gate fails a pull request that changes it along with anything else. [Decision 23](docs/adr/0023-evaluation-gate.md#changing-the-baseline) explains how to measure a new one.
