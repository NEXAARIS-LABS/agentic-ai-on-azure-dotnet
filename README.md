# Agentic AI on Azure (.NET)

A working .NET reference implementation of an agentic AI system on Azure, built one stage at a time. It accompanies a LinkedIn post that describes the architecture below. [docs/claims.md](docs/claims.md) tracks which statements in that post the code proves so far.

![Animated architecture diagram: a Blazor app calls an orchestrator agent through API Management, and the orchestrator works with retriever, data and verifier agents](docs/architecture/agentic-ai-on-azure.gif)

> **This is a reference sample, not a production system.** Review security, scale and cost for your own situation before you reuse any of it.

## Run it locally

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [Docker](https://docs.docker.com/get-started/get-docker/), which runs the model.

```shell
git clone https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet.git
cd agentic-ai-on-azure-dotnet
dotnet run --project src/AppHost
```

The console prints a link to the Aspire dashboard. Open the `web` resource from there and start chatting. The dashboard also shows the trace of each reply and the tokens it used.

The first run downloads Ollama and a small language model, several gigabytes in total, so it takes a few minutes. No GPU is needed.

**Cost:** it runs on your own machine at no cost. Nothing is created in Azure.

### Use Microsoft Foundry instead

If you already have a model deployed in Foundry, sign in with `az login` and point the app to it. Your account needs permission to call the model. No keys are used, and Foundry charges for the tokens.

```shell
dotnet user-secrets --project src/AppHost set "ModelProvider:Provider" "Foundry"
dotnet user-secrets --project src/AppHost set "ModelProvider:Endpoint" "https://<resource>.openai.azure.com/openai/v1/"
dotnet user-secrets --project src/AppHost set "Model:Name" "<deployment>"
```

Temperature and top_p are not sent to Foundry, because some models reject them. To send them, set `Model:AcceptsSampling` to `true` in the same way.

This follows Microsoft's documentation but has not been tested against a live deployment yet.

## Roadmap

- [x] **0 Foundations:** solution structure, architecture tests, Terraform and policy scaffold, CI
- [x] **1 Models:** streaming chat with Ollama locally or Microsoft Foundry in Azure, and tested prompts
- [ ] **2 Grounding:** document indexing and retrieval
- [ ] **3 Tools:** Azure SQL through Data API builder and an MCP server
- [ ] **4 Agents:** orchestrator, retriever, data and verifier agents, with memory and checkpoints
- [ ] **5 Trust:** Entra ID, managed identity, Key Vault, Content Safety and evaluations
- [ ] **6 Production:** deployment with Terraform, API Management and OpenTelemetry

The diagram shows Azure DevOps and azd. This repo uses GitHub Actions and Terraform instead.

## Find your way around

| Folder | Contents |
|---|---|
| `src` | The application, in Clean Architecture layers, and the Aspire host that runs it |
| `prompts` | The prompts, one file each. See [prompt engineering](docs/prompt-engineering.md). |
| `tests` | Unit, architecture and integration tests |
| `infra` | Terraform and Azure Policy. CI validates both, and nothing has been deployed. |
| `docs` | [Claims](docs/claims.md), [patterns](docs/patterns.md), [decisions](docs/adr) and [Cloud Adoption Framework alignment](docs/caf-alignment.md) |

## Built by Nexaaris Labs

[www.nexaarislabs.com](https://www.nexaarislabs.com). Released under the [MIT licence](LICENSE).
