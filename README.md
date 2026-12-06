# Agentic AI on Azure (.NET)

A working .NET reference implementation of an agentic AI system on Azure, built one stage at a time. It accompanies a LinkedIn post that describes the architecture below. [docs/claims.md](docs/claims.md) tracks which statements in that post the code proves so far.

![Animated architecture diagram: a Blazor app calls an orchestrator agent through API Management, and the orchestrator works with retriever, data and verifier agents](docs/architecture/agentic-ai-on-azure.gif)

> **This is a reference sample, not a production system.** Review security, scale and cost for your own situation before you reuse any of it.

## Run it locally

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [Docker](https://docs.docker.com/get-started/get-docker/), which runs the model and the database.

```shell
git clone https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet.git
cd agentic-ai-on-azure-dotnet
dotnet run --project src/AppHost
```

The console prints a link to the Aspire dashboard. Open the `web` resource from there and ask about the fictional company in the [sample documents](samples/documents), Ostlemere Cycle Hire. The chat answers from its documents and from its customer, hire and support ticket data:

- "How much does it cost to hire a Kestrel for a week?" searches the documents.
- "Which bikes has Maya Patel hired?" asks the data.
- "Did Maya Patel pay the list price for her Kestrel week hire?" needs both.

Out of the box, one agent answers each question with every tool, and looks things up again for every follow-up. You can also [choose four agents](#choose-the-single-agent-or-the-agents): an orchestrator plans which specialists to ask, a retriever searches the documents, a data agent calls the data tools, and a verifier checks the answer against what they found.

**The multi-agent design was built and measured, and it isn't the default.** On this workload, a single agent with a lookup rule matched or beat it, with fewer model calls and in less time, though with about a fifth more tokens. Splitting the work between agents is worth it when they need separate permissions, or for long workflows that must be resumed after a failure. [This decision](docs/adr/0020-default-chat-path.md) gives the figures.

Each answer shows the tool calls with their arguments and the number of rows or passages, and the model calls and tokens used. From the agents, it also shows the steps taken, which agent did what, and the verifier's verdict. Select a number in the answer to see where it came from. The dashboard shows one trace for each question, with every agent, step and tool call, and the tokens used.

The chat remembers the conversation for a day, so follow-up questions such as "How long does it take to charge?" work. If a reply from the agents stops part-way, a **Resume** button carries on from their last completed step.

The documents are indexed and the database is created and seeded when the app starts. To index the documents again after a change, restart the `indexer` resource from the dashboard. The chat only answers from the documents and the data, so it doesn't work as a general assistant.

The first run downloads Ollama, a small language model, an embedding model, SQL Server, Data API builder and the Cosmos DB emulator, several gigabytes in total, so it takes a few minutes. No GPU is needed, but answers are faster and better with one. On the processor, the answer's text appears after about 11 seconds, and its checked citations after about 27, by median. The agents take about 40 seconds for the text.

**Before you try it:**

- **It is local only.** Nothing has authentication until stage 5, which adds it. Every service the app starts, including the MCP server, Data API builder and SQL Server, listens only on loopback, so other computers can't reach it. [A test](tests/DataTests/LocalOnlyTests.cs) checks this. An Ollama you run yourself (`Existing` mode, below) keeps its own settings. The data is synthetic.
- Instructions hidden in documents or data are sent to the model as data, which lowers the risk of prompt injection but doesn't remove it. The agents' plan is made before anything is read, so an injection can't change which agents are asked. Full defences, such as Prompt Shields, arrive in stage 5.
- A conversation is kept under a random session id. Without sign-in, anyone with that id could continue it.
- SQL Server runs as the free Developer edition, and starting it accepts the licence on [its image page](https://mcr.microsoft.com/product/mssql/server/about). It needs about 2 GB of memory. It hasn't been tested on ARM computers.

**Cost:** it runs on your own machine at no cost. Nothing is created in Azure.

### Use a graphics card, or your own Ollama

By default, Ollama runs in a container on the processor, with a small model. The small model trades quality for portability. If you have an NVIDIA card with 24 GB of memory, use a larger one:

```shell
dotnet user-secrets --project src/AppHost set "Ollama:Mode" "Gpu"
dotnet user-secrets --project src/AppHost set "Ollama:Profile" "local-gpu"
```

| Setting | Values |
|---|---|
| `Ollama:Mode` | `Cpu` (default), `Gpu` for a container that uses an NVIDIA card, or `Existing` for an Ollama that is already running |
| `Ollama:Endpoint` | The address for `Existing`. The default is `http://localhost:11434`. |
| `Ollama:Profile` | `small` (default, `llama3.2:3b`) or `local-gpu` (`gemma4:26b`, an 18 GB download) |

- Docker must be able to use the card. `docker run --rm --gpus all ollama/ollama --version` fails if it can't. On Linux, install the [NVIDIA Container Toolkit](https://docs.nvidia.com/datacenter/cloud-native/container-toolkit/latest/install-guide.html).
- `Existing` doesn't download anything. First run `ollama pull` for the chat model and for `nomic-embed-text`.
- The [evaluation](docs/evaluation.md) compares the profiles, and [this decision](docs/adr/0012-local-model-profiles.md) explains the choice of model.

### Choose the single agent or the agents

```shell
dotnet user-secrets --project src/AppHost set "Chat:Mode" "SingleAgent"
```

| `Chat:Mode` | What answers | When it is worth turning on |
|---|---|---|
| `SingleAgent` | One agent with every tool. The default on every profile, with the lookup rule | For most questions |
| `SingleAgentVerified` | The single agent, then the verifier, which checks each statement against the sources | For high-stakes answers, or with a weaker model that makes more mistakes for the verifier to catch |
| `MultiAgent` | The orchestrator, retriever, data agent and verifier. Shows each step, and can resume a reply that stopped | When agents need separate permissions, such as a data agent that alone can reach customer records, or for long workflows that must be resumed after a failure |

`Chat:LookupRule` is `true` by default. It tells the single agent to call a tool for every question, including a short follow-up, because earlier answers are not evidence. Set it to `false` for the stage 3 single agent, which answered 21 of the 32 turns of the multi-turn set correctly on `local-gpu`, against 32 with the rule. **The rule over-fetches:** the single agent sometimes calls one tool more than it needs. On the golden set the right tools were called for 16 of 23 questions rather than 22, and the median question used about twice the tokens, with no answers lost.

The [evaluation](docs/evaluation.md) compares them, and [this decision](docs/adr/0020-default-chat-path.md) explains the defaults. On `local-gpu`, the single agent with the lookup rule, the same with the follow-up rewrite, and the same followed by the verifier all answered 126 of 126 correctly, so the current sets can no longer tell the best paths apart. [Issue 16](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/16) proposes a harder set.

**What the verifier found.** On `local-gpu` it caught 19 of 20 seeded errors. On the real sets in version 0.5.1, after the single agent with the lookup rule, it found no wrong answers, because there were none, and wrongly flagged 2 correct ones.

**On `small`, the verifier's verdicts are not reliable.** It caught 15 of 20 seeded errors, below the 80% bar, missed 5 of 6 wrong sources, and rejected 2 of 10 good answers. On `local-gpu` it caught 19 of 20. `POST /chat` takes `{ "sessionId": "...", "message": "..." }`, and the first event of the reply gives the session id to send with the next message.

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
- [x] **3 Tools:** SQL through Data API builder and an MCP server, with the model choosing between documents and data. [Evaluation results](docs/evaluation.md)
- [x] **4 Agents:** orchestrator, retriever, data and verifier agents, with memory and checkpoints in Cosmos DB, measured against a single agent with a lookup rule, which is the default. [Evaluation results](docs/evaluation.md)
- [ ] **5 Trust:** Entra ID, managed identity, Key Vault, Content Safety and evaluations
- [ ] **6 Production:** deployment with Terraform, API Management and OpenTelemetry

The diagram shows Azure DevOps and azd. This repo uses GitHub Actions and Terraform instead.

## Find your way around

| Folder | Contents |
|---|---|
| `src` | The application, in Clean Architecture layers, and the Aspire host that runs it |
| `prompts` | The prompts and tool descriptions, one file each. See [prompt engineering](docs/prompt-engineering.md). |
| `samples` | The documents the chat answers from |
| `tests` | Unit, architecture, integration and data tests, and the evaluation |
| `infra` | Terraform and Azure Policy. CI validates both, and nothing has been deployed. |
| `docs` | [Claims](docs/claims.md), [patterns](docs/patterns.md), [decisions](docs/adr) and [Cloud Adoption Framework alignment](docs/caf-alignment.md) |

## Built by Nexaaris Labs

Created and maintained by Dinesh Tripathi, [Nexaaris Labs](https://www.nexaarislabs.com).

### Using this code

You're free to use, change and share this code, including in commercial work, under the [MIT licence](LICENSE). Keep the copyright and licence notice in any copy. You don't need to ask for approval.

Built with help from Claude Code.
