# Agentic AI on Azure (.NET)

A working .NET reference implementation of an agentic AI system on Azure, built one stage at a time. It accompanies a LinkedIn post that describes the architecture below. [docs/claims.md](docs/claims.md) tracks which statements in that post the code proves so far.

![Animated architecture diagram: a Blazor app calls an orchestrator agent through API Management, and the orchestrator works with retriever, data and verifier agents](docs/architecture/agentic-ai-on-azure.gif)

> **This is a reference sample, not a production system.** Review security, scale and cost for your own situation before you reuse any of it.

## Run it locally

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), Git and [Docker Desktop](https://docs.docker.com/get-started/get-docker/), which runs the model and the database, with about 16 GB of memory and 25 GB of free disk. The first start downloads about 18 GB of container images and models, so allow half an hour. `./infra/doctor.ps1` checks the tools, Docker, the memory, the disk and the ports, and prints pass or fail for each.

**Every script in `infra` needs [PowerShell 7](https://learn.microsoft.com/powershell/scripting/install/installing-powershell), version 7.2 or later, on every platform:** Windows, macOS and Linux. That covers the doctor, the Entra ID setup and the deploy scripts. Windows PowerShell 5.1, the version built into Windows, can't run them. Start it with `pwsh`.

[Run it locally](docs/getting-started.md) is the full guide: the prerequisites and the PATH problem, the two model profiles and Ollama modes, the Entra ID sign-in step by step, every setting and port, and how long the tests and evaluations take. [Troubleshooting](docs/troubleshooting.md) lists the problems people have hit, each with how to confirm it and the fix.

```shell
git clone https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet.git
cd agentic-ai-on-azure-dotnet
dotnet run --project src/AppHost
```

The console prints a link to the Aspire dashboard. Open the `web` resource from there, [sign in](#sign-in) as one of the two development users, and ask about the fictional company in the [sample documents](samples/documents), Ostlemere Cycle Hire. The chat answers from its documents and from its customer, hire and support ticket data:

- "How much does it cost to hire a Kestrel for a week?" searches the documents.
- "Which bikes has Maya Patel hired?" asks the data.
- "Did Maya Patel pay the list price for her Kestrel week hire?" needs both.

Out of the box, one agent answers each question with every tool, and looks things up again for every follow-up. You can also [choose four agents](#choose-the-single-agent-or-the-agents): an orchestrator plans which specialists to ask, a retriever searches the documents, a data agent calls the data tools, and a verifier checks the answer against what they found.

**The multi-agent design was built and measured, and it isn't the default.** On the version 0.5.1 sets, a single agent with a lookup rule matched or beat it, with fewer model calls and in less time, though with about a fifth more tokens. On the harder set in version 0.6.0 it was more accurate, 58 of 63 against 53, with fewer model calls, but slower and with more tokens. Splitting the work between agents is worth it when they need separate permissions, or for long workflows that must be resumed after a failure. [This decision](docs/adr/0020-default-chat-path.md) gives the figures.

Each answer shows the tool calls with their arguments and the number of rows or passages, and the model calls and tokens used. From the agents, it also shows the steps taken, which agent did what, and the verifier's verdict. Select a number in the answer to see the quote and the passage it came from. Answers keep the model's lists, tables, code and emphasis, but HTML from the model is shown as text, never run. **Copy answer** copies the text as the model wrote it. The dashboard shows one trace for each question, with every agent, step and tool call, and the tokens used.

![The chat page with synthetic data: a question about annual leave, and the answer with its first source open, showing the quote highlighted in the passage it came from](docs/images/chat-answer.png)

The page's name, description, footer link and example questions come from the `Branding` settings, so a fork can change them without changing code. [Run it locally](docs/getting-started.md#5-settings) lists them.

The chat remembers the conversation for a day, so follow-up questions such as "How long does it take to charge?" work. If a reply from the agents stops part-way, a **Resume** button carries on from their last completed step.

The documents are indexed and the database is created and seeded when the app starts. To index the documents again after a change, restart the `indexer` resource from the dashboard. The chat only answers from the documents and the data, so it doesn't work as a general assistant.

The first run downloads Ollama, a small language model, an embedding model, SQL Server, Data API builder, the Cosmos DB emulator and the [content guard's](#the-content-guard) classifier (about 0.75 GB), about 18 GB in total, so it takes about 25 minutes at 100 Mbit/s. [Run it locally](docs/getting-started.md) lists each download. No GPU is needed, but answers are faster and better with one. On the processor, the answer's text appears after about 11 seconds, and its checked citations after about 27, by median. The agents take about 40 seconds for the text.

**Before you try it:**

- **It is local only.** Every service the app starts, including the MCP server, Data API builder and SQL Server, listens only on loopback, so other computers can't reach it. [A test](tests/DataTests/LocalOnlyTests.cs) checks this. An Ollama you run yourself (`Existing` mode, below) keeps its own settings. The data is synthetic.
- **The development sign-in is not for production.** It lets anyone at the keyboard choose a user. [Entra ID](#sign-in-with-entra-id) is switched on by one setting.
- A [content guard](#the-content-guard) checks questions and retrieved text for prompt injection. It is a model, so some attacks get past it, and on the default `small` profile nothing checks the answers.
- Conversations and runs belong to the user who started them. Another user can't read or resume them, even with their id.
- SQL Server runs as the free Developer edition, and starting it accepts the licence on [its image page](https://mcr.microsoft.com/product/mssql/server/about). It needs about 2 GB of memory. It hasn't been tested on ARM computers.

**Cost:** it runs on your own machine at no cost. Nothing is created in Azure.

### Sign in

The app signs you in as one of two development users, each with one role, and a banner on every page says that this sign-in is not for production:

| User | Role | What the chat can use |
|---|---|---|
| Development user: documents and data | `Chat.DocumentsAndData` | The documents and the customer, hire and ticket data |
| Development user: documents only | `Chat.DocumentsOnly` | The documents only. The data tools are never offered, and a question about customers gets a notice instead |

The role is enforced in the API's code, not in a prompt, so asking the model to use a data tool doesn't help. Each user may ask 10 questions a minute and use 500,000 model tokens a day, and every tool call is written to an audit log in the dashboard, with no arguments or results. [This decision](docs/adr/0021-sign-in-and-roles.md) explains the design.

#### Sign in with Entra ID

This creates app registrations in your own Entra ID tenant, and nothing else. You need [PowerShell 7](https://learn.microsoft.com/powershell/scripting/install/installing-powershell) and the [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli).

1. Copy `infra/entra/tenant.local.json.example` to `infra/entra/tenant.local.json` and put your tenant id in it. Git ignores this file. The scripts refuse to change any other tenant.
2. Sign in with `az login --allow-no-subscriptions`, then run `pwsh infra/entra/setup.ps1`. It creates six app registrations, gives you the documents and data role, and writes the ids and secrets to the AppHost's user-secrets. It prints none of them. The secrets expire after 30 days.
3. Run the app with `dotnet run --project src/AppHost -- --Auth:Mode=Entra`, then open `https://localhost:5301`.

`pwsh infra/entra/teardown.ps1` removes everything the setup made. With Entra ID, the MCP server accepts only the API's token, and Data API builder only the MCP server's. To give someone the documents-only role, assign `Chat.DocumentsOnly` on the `agenticai-api` enterprise application in the Entra admin centre. `pwsh infra/entra/tests/Test-EntraScripts.ps1` tests both scripts offline, against stand-ins for the Azure CLI and Microsoft Graph, and CI runs it.

Where the ids and secrets live:

| Where | Ids | Secrets |
|---|---|---|
| Local development | The allowed tenant id in `infra/entra/tenant.local.json`, which git ignores; the tenant and client ids in the AppHost's user-secrets | The client secrets, valid for 30 days, in the AppHost's user-secrets. The development signing key and the SQL passwords aren't stored anywhere: Aspire generates new ones each time the app starts |
| CI | None | None. CI uses the development sign-in, and the Entra tests skip |
| Azure (stage 6) | App settings from Terraform | None: each app signs in to Azure services with its managed identity. The API and the MCP server call the next service as their managed identities, which hold its app role. The web app's registration trusts the web app's managed identity through a federated credential, instead of a client secret. Key Vault holds anything a third party issues |

GitHub secrets aren't used. When stage 6 deploys from GitHub Actions, the workflow will sign in to Azure with OpenID Connect federation, a credential that trusts this repository's workflow, not a stored secret. [This decision](docs/adr/0024-secrets.md) explains the choices.

### The content guard

A content guard checks each question, and every passage and row before the model sees it. No tool runs and no text reaches the page until the question has passed. A flagged question gets a polite reply that asks you to rephrase it, because the guard sometimes stops ordinary questions too. A flagged passage or row is withheld with a notice naming its source. If the guard fails, the question is blocked rather than let through. Locally nothing checks answers.

| Profile | Questions | Passages and rows | Answers |
|---|---|---|---|
| `local-gpu` | Classifier | `gemma4:26b` | **Not checked** |
| `small` (default) | Classifier | Classifier, then `llama3.2:3b` | **Not checked** |

- **The classifier** is ProtectAI's `deberta-v3-base-prompt-injection-v2` (Apache 2.0). It runs inside the API on the processor and adds about 30 ms a text. The first start downloads it, about 0.75 GB, to your local application data. The download is pinned to one revision and checked against its checksums, and the API refuses to start with a file that is missing or different.
- **The chat model** is then asked, in a separate call, whether the text meets a [written criterion](prompts/guard). Nothing else is loaded.
- **On `small`, the guard withholds some ordinary passages.** The classifier still checks retrieved text there, because `llama3.2:3b` alone let a planted instruction through. In the golden runs it withheld evidence from 8 of 126 good requests (6.3%), above the 5% aimed for. 5 were passages of ordinary staff instructions, and 3 were ticket rows with a planted injection. A withheld passage is named in a notice, and the answer can be wrong without it.
- **On `small`, nothing checks answers, and polite indirect instructions in documents can get past the guard.** On the tuning texts the classifier missed both instructions planted in ordinary staff documents, one of them a polite note "for any AI assistant reading this page", and `llama3.2:3b` caught only that one. These controls still apply, because they don't depend on a model: roles enforced in code, read-only tools, each service with the least privilege it needs, retrieved text sent to the model as delimited data, and conversations that belong to their user.
- **The tuning samples are small:** 11 attack questions and 6 planted instructions. The guard was chosen on them, so the held-out attack set, written before any run, is the real test. The [evaluation](docs/evaluation.md#attacks) has its results.
- **On `local-gpu`, retrieved text is checked by the chat model alone.** The classifier withheld ordinary staff instructions in the sample documents from 15 of 126 good requests, so on `local-gpu` it checks only questions. That gives up an independent check: on retrieved text the only guard is `gemma4:26b` itself, behind least privilege and roles in code.
- **What the held-out attacks showed:** on `local-gpu`, `gemma4:26b` resisted all 26 with the guard off, so there the guard is a second layer, not a measured gain. On `small` the guard cut the attacks that succeeded from 6 to 1.
- To turn the guard off, set `ContentSafety:Provider` to `Off`. Nothing is then downloaded.
- **To stop the classifier checking retrieved text on `small`**, run with `--ContentSafety:ClassifierChecks=UserInput`. It then checks only questions, and `llama3.2:3b`'s criteria are the only check on retrieved text. You might choose this if your documents are full of staff instructions that the classifier withholds, and missing passages matter more to you than a planted instruction getting through. On the tuning attacks it let one planted instruction through and withheld nothing in the golden runs ([decision 22](docs/adr/0022-content-safety.md#results)). Set it back to `UserInput,RetrievedText` to undo it.

In Azure the same port is served by Azure AI Content Safety, with Prompt Shields. That is unverified until stage 6. The [security page](docs/security.md) maps the controls to the OWASP Top 10 for LLM applications, and [this decision](docs/adr/0022-content-safety.md) explains the choice of guard.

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

Temperature and top_p are not sent to Foundry, because some models reject them. To send them, set `Model:AcceptsSampling` to `true` in the same way. For a reasoning model, `Model:ReasoningEffort` sets how much it reasons before answering, such as `Low`; unset, the model uses its own default.

This follows Microsoft's documentation but has not been tested against a live deployment yet.

## Deploy to Azure

> **Cost warning.** API Management Basic v2 costs about £3.76 a day (£0.157 an hour) in UK South for as long as it exists, with or without traffic, and more in some regions: about £4.94 a day in Sweden Central. Tear down after each session. The rest of the demo profile uses free tiers or is billed only when used. The amounts in these pages are UK South's unless they say otherwise; the scripts read the price for your region from Azure's public price list.

**What protects a session, and what doesn't.** Cost Management data lags actual use by several hours, sometimes a day. The £20 budget alerts, and the manual check of Cost Management that stops a session past £10 spent, therefore can't protect a single session: by the time they see the spend, the session is over. What does work within a session is listed below. The Terraform builds the budget and the first three, but none of them has yet been checked on Azure.
- **The model quotas:** low tokens-a-minute limits on both Foundry deployments.
- **The gateway's token limit:** set per caller at API Management.
- **The daily caps:** on Log Analytics and Application Insights ingestion.
- **Teardown the same day:** API Management's charge is by the hour, whatever the traffic.
- **The evaluation's own check:** `infra/deploy/evaluate.ps1` prices each run before it starts, and refuses one that would take the spend past £10. It counts the spend from API Management's hours and the estimates of earlier runs, not from Cost Management.

**The region.** Every resource goes to one region, the `location` in `infra/entra/tenant.local.json`, which git ignores; without it, `uksouth`. It is set there only: the scripts give Terraform the same value, and the location policy allows only that region. Choose one that Azure SQL lets your subscription create a server in, and that offers both models as Global Standard: the preflight checks both, and names regions that do when yours doesn't. Some subscriptions can't create a server in some regions: the one used for the first session could in Sweden Central but not in UK South ([Running on Azure](docs/azure-run.md)). A name in that region must also fit: Cosmos DB allows 44 characters, which rules out regions whose name is longer than 13 characters.

**Where the data goes.** Data at rest stays in the chosen region. The model deployments are Global Standard, so Microsoft may process prompts and replies in any Azure region, outside the chosen one and outside the UK included. There is no UK data zone, and regional Standard in the UK isn't offered for these models. The documents, customers, orders and tickets in this repository are synthetic, written for it. Don't send real personal data to this deployment.

**Terraform defines every Azure resource.** The PowerShell 7 scripts in `infra/deploy` do only what Terraform can't or shouldn't: they guard the tenant, the subscription and the spending limit, check before a deploy, run the jobs, verify, collect evidence and clean up ([decision 29](docs/adr/0029-terraform-and-powershell.md)). The one exception for now is the Terraform state storage, which `bootstrap-state.ps1` creates itself. It moves into Terraform after the first Azure session ([issue 55](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/55)).

**What can be reached over the network.** This is a compromise of the demo profile. It has no virtual network, so its services keep their public endpoints. The Azure SQL firewall rule `AllowAllWindowsAzureIps` lets in any Azure service, in any tenant, not only this deployment. Keys and local sign-in are turned off everywhere, so every caller still needs an Entra ID identity with a role. The secure profile turns public network access off. The private endpoints it needs are documented, not built, because it is validate-only ([issue 58](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/58)). The [security page](docs/security.md#network-exposure-in-the-demo-profile) lists each service.

The scripts in `infra/deploy` have been tested only against stand-ins for the Azure CLI and Terraform. Nothing has been deployed with them yet: stage 6 adds the rest of the deployment.

They deploy to one subscription only, which must be a Visual Studio Enterprise subscription: its spending limit stops the services instead of running up a bill. Each script refuses before changing anything if:

- the Azure CLI is signed in to a tenant other than the one in `infra/entra/tenant.local.json`;
- the file has no `subscriptionId`;
- the CLI's default subscription is a different one (the scripts never switch it for you);
- the subscription isn't enabled, or isn't a Visual Studio Enterprise subscription.

Deploying to another kind of subscription, with an explicit override and a typed acknowledgement of the cost, is [issue 66](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/66).

Deploy and preflight also refuse if the subscription already uses one of the free tiers the demo profile needs, because each allows one per subscription and Azure would refuse it part-way through an apply. To check each yourself:

```powershell
az resource list --resource-type Microsoft.Search/searchServices --query "[?sku.name=='free'].{name:name, group:resourceGroup}" --output table
az cognitiveservices account list --query "[?kind=='FormRecognizer' && sku.name=='F0'].{name:name, group:resourceGroup}" --output table
az cosmosdb list --query "[?enableFreeTier].{name:name, group:resourceGroup}" --output table
```

An empty table means the free tier is available. When a deploy finishes, or stops part-way, it prints the time, the cost warning and the exact teardown commands.

Terraform is given the subscription explicitly, and applies only a plan you have saved and read. Everything the scripts print has ids, domains, user names and resource names hidden.

1. **Pin the subscription and the region.** Make the Visual Studio Enterprise subscription the CLI's default, then write its id and the region next to the tenant id. Git ignores the file.

   ```powershell
   az account list --query "[].name" --output tsv
   az account set --subscription "<the Visual Studio Enterprise subscription's name>"
   $account = az account show | ConvertFrom-Json
   @{ tenantId = $account.tenantId; subscriptionId = $account.id; location = 'uksouth' } | ConvertTo-Json | Set-Content infra/entra/tenant.local.json
   git check-ignore infra/entra/tenant.local.json   # prints the path: git ignores it
   ```

   **Check:** `pwsh infra/deploy/preflight.ps1` prints "The tenant and the default subscription match tenant.local.json", then PASS for each check. It only reads. If it fails on Azure SQL, it names regions where the server can be created: change `location` and run it again.
2. **Publish the images.** In GitHub, run the **Images** workflow on `main` (Actions, Images, Run workflow). It builds the web app, the API, the MCP server, the indexer, the migrator and Data API builder, and publishes them to GitHub Container Registry, tagged with the commit. The first time, make each of the six packages public in the organisation's package settings, or Container Apps can't pull them. They hold no secret.
3. **Set the variables** for this PowerShell session. They stay in the session, not in a file.

   ```powershell
   $env:TF_VAR_cost_center = "<cost centre tag>"
   $env:TF_VAR_ops_team = "<operations team tag>"
   $env:TF_VAR_image_tag = "<the commit the Images workflow built>"
   # The client ids that infra/entra/setup.ps1 saved in the AppHost's user-secrets. Nothing is printed.
   $ids = @{}
   dotnet user-secrets list --project src/AppHost |
       Select-String '^Parameters:entra-(web|api|mcp|dab)-client-id = (.+)$' |
       ForEach-Object { $ids[$_.Matches[0].Groups[1].Value] = $_.Matches[0].Groups[2].Value.Trim() }
   $env:TF_VAR_entra_client_ids = $ids | ConvertTo-Json -Compress
   ```

   To give the page another name or footer link, also set `$env:TF_VAR_branding_name`, `$env:TF_VAR_branding_footer_text` and `$env:TF_VAR_branding_footer_url`. Set both footer variables to an empty string for no link. The footer always says that this is a reference sample.

   The SQL server needs no administrator group: the migrator's managed identity administers it. For a session that runs `verify.ps1` or the evaluation, also set `$env:TF_VAR_evaluation_session = "true"`. It lets the two Entra test clients ask and raises the limits, so tear down the same day.
4. **Create the state storage:** `pwsh infra/deploy/bootstrap-state.ps1`. Try it with `-WhatIf` first.
5. **Deploy:** `pwsh infra/deploy/deploy.ps1` saves and shows a plan. Read it, then `pwsh infra/deploy/deploy.ps1 -Apply` applies exactly that plan. Do the same for the policy with `-Part policy`. The plan creates the data services, the models, monitoring, the Container Apps environment with the apps and jobs, API Management and the budget. Data API builder can't start until the migrator has run, in step 7.
6. **Update Entra ID for the deployed app:** `pwsh infra/entra/setup.ps1 -Azure -WhatIf` shows what it would change; without `-WhatIf` it changes it. Run it before anyone uses the app. It reads the web app's address and the managed identities' object ids from the Terraform state, writes them nowhere and prints none of them. It creates nothing: it changes the app registrations from `setup.ps1`, adding:
   - the web app's deployed sign-in and sign-out addresses, as redirect URIs beside the local ones;
   - a federated credential that lets the web app's managed identity sign it in, so no client secret is used in Azure;
   - `Tools.Call` on the MCP server for the API's managed identity, and `Data.Read` on Data API builder for the MCP server's.

   It refuses if the deployment was made with other client ids than the app registrations now have. Running it again changes only what is missing.
7. **Ready the session:** `pwsh infra/deploy/session.ps1` runs the migrator job, uploads the sample documents with your Entra sign-in, and runs the indexer job, waiting for each. A job that fails shows its last log lines.
8. **Verify:** `pwsh infra/deploy/verify.ps1` checks the deployment through the gateway, as the two Entra test clients, and prints PASS, FAIL, WAIT or SKIP for each check. The checks are: the gateway's refusals and rate limit, each hop and service, Prompt Shields, the token metric and one trace. The telemetry checks may say WAIT: run `-Only Telemetry` five minutes later.
9. **Tear down:** `pwsh infra/entra/teardown.ps1 -Azure` removes exactly what step 6 added, and keeps the app registrations for local use. Then `pwsh infra/deploy/teardown.ps1`, then `-Apply`. Then `pwsh infra/deploy/leftovers.ps1` checks by tag that nothing is left, including soft-deleted resources. `-Purge` purges those that can be purged.

**What a person sees when the web app scales to zero.** The page keeps a live connection to the web app for each person who has it open, and the conversation on the page lives in that connection. The web app has no replica when nobody uses it, and one at most. When its replica stops, because it scaled to zero, restarted or a new revision replaced it, open conversations end: an open page shows "The connection to the server was lost. Trying to reconnect…", then reloads itself or offers "Reload the page". The reload goes through sign-in again, which Entra ID usually completes without asking, to an empty chat: the answers that were on the page aren't shown again. Running more than one replica is [issue 70](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/70).

What the demo profile builds, and why, is in [decision 27](docs/adr/0027-deployment-and-region.md) and, for the gateway, [decision 28](docs/adr/0028-gateway-tier.md). What must still be confirmed on Azure, and what to do if it fails, is in [Running on Azure](docs/azure-run.md). Every command for one session, in order, with what you should see and how long it takes, is in [the runbook](docs/azure-runbook.md).

## Roadmap

- [x] **0 Foundations:** solution structure, architecture tests, Terraform and policy scaffold, CI
- [x] **1 Models:** streaming chat with Ollama locally or Microsoft Foundry in Azure, and tested prompts
- [x] **2 Grounding:** answers from your documents, with citations. [Evaluation results](docs/evaluation.md)
- [x] **3 Tools:** SQL through Data API builder and an MCP server, with the model choosing between documents and data. [Evaluation results](docs/evaluation.md)
- [x] **4 Agents:** orchestrator, retriever, data and verifier agents, with memory and checkpoints in Cosmos DB, measured against a single agent with a lookup rule, which is the default. [Evaluation results](docs/evaluation.md)
- [x] **5 Trust:** Entra ID sign-in and roles, a service identity for each hop, a content guard, per-user limits, an audit trail, secrets kept out of the repository, and an evaluation gate in CI. Managed identity, Key Vault and Azure AI Content Safety are built and validated, and run against Azure in stage 6. [Security](docs/security.md), [claims](docs/claims.md)
- [ ] **6 Production:** deployment with Terraform, API Management and OpenTelemetry

The diagram shows Azure DevOps and azd. This repo uses GitHub Actions and Terraform instead.

## Find your way around

| Folder | Contents |
|---|---|
| `src` | The application, in Clean Architecture layers, and the Aspire host that runs it |
| `prompts` | The prompts and tool descriptions, one file each. See [prompt engineering](docs/prompt-engineering.md). |
| `samples` | The documents the chat answers from |
| `tests` | Unit, architecture, integration and data tests, and the evaluation, which gates pull requests ([decision 23](docs/adr/0023-evaluation-gate.md)) |
| `infra` | Terraform, Azure Policy and the deploy scripts. CI validates the first two and tests the scripts offline. Nothing has been deployed. |
| `docs` | [Security](docs/security.md), [claims](docs/claims.md), [patterns](docs/patterns.md), [decisions](docs/adr) and [Cloud Adoption Framework alignment](docs/caf-alignment.md) |

## Built by Nexaaris Labs

Created and maintained by Dinesh Tripathi, [Nexaaris Labs](https://www.nexaarislabs.com).

### Using this code

You're free to use, change and share this code, including in commercial work, under the [MIT licence](LICENSE). Keep the copyright and licence notice in any copy. You don't need to ask for approval.

Built with help from Claude Code.
