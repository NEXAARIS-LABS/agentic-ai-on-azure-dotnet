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

The console prints a link to the Aspire dashboard. Open the `web` resource from there and ask about the fictional company in the [sample documents](samples/documents), Ostlemere Cycle Hire. For example: "How much does it cost to hire a Kestrel for a week?" Select a number in the answer to see the passage it came from. The dashboard also shows the trace of each reply and the tokens it used.

The documents are indexed when the app starts. To index them again after a change, restart the `indexer` resource from the dashboard. The chat only answers from the documents, so it doesn't work as a general assistant.

The first run downloads Ollama, a small language model and an embedding model, several gigabytes in total, so it takes a few minutes. No GPU is needed.

**Cost:** it runs on your own machine at no cost. Nothing is created in Azure.

### Use Microsoft Foundry instead

If you already have a model deployed in Foundry, sign in with `az login` and point the app to it. You also need an embedding model that can return 768 dimensions, such as `text-embedding-3-small`. Your account needs permission to call both. No keys are used, and Foundry charges for the tokens.

```shell
dotnet user-secrets --project src/AppHost set "ModelProvider:Provider" "Foundry"
dotnet user-secrets --project src/AppHost set "ModelProvider:Endpoint" "https://<resource>.openai.azure.com/openai/v1/"
dotnet user-secrets --project src/AppHost set "Model:Name" "<deployment>"
dotnet user-secrets --project src/AppHost set "Embedding:Model" "<embedding deployment>"
```

Temperature and top_p are not sent to Foundry, because some models reject them. To send them, set `Model:AcceptsSampling` to `true` in the same way.

This follows Microsoft's documentation but has not been tested against a live deployment yet.

## Roadmap

- [x] **0 Foundations:** solution structure, architecture tests, Terraform and policy scaffold, CI
- [x] **1 Models:** streaming chat with Ollama locally or Microsoft Foundry in Azure, and tested prompts
- [x] **2 Grounding:** answers from your documents, with citations. [Evaluation results](docs/evaluation.md)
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
| `samples` | The documents the chat answers from |
| `tests` | Unit, architecture and integration tests, and the evaluation |
| `infra` | Terraform and Azure Policy. CI validates both, and nothing has been deployed. |
| `docs` | [Claims](docs/claims.md), [patterns](docs/patterns.md), [decisions](docs/adr) and [Cloud Adoption Framework alignment](docs/caf-alignment.md) |

## Built by Nexaaris Labs

[www.nexaarislabs.com](https://www.nexaarislabs.com). Released under the [MIT licence](LICENSE).

Built with help from Claude Code.
