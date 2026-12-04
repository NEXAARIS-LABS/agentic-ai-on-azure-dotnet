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
