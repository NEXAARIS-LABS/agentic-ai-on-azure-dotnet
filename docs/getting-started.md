# Run it locally

This guide takes you from a fresh clone to a working chat: first with the development sign-in, which needs no tenant, then with Entra ID in your own tenant. Each step ends with a check. The [troubleshooting](#7-troubleshooting) section lists the problems people have actually hit, with their causes and fixes.

Everything runs on your own computer. Nothing is created in Azure and nothing costs money. The Entra ID steps create app registrations in a tenant you choose, and nothing else.

**Start with the doctor.** It checks everything in [step 1](#1-prerequisites) and prints PASS, WARN or FAIL for each item. It prints no ids or secrets. Each check gives a program 10 seconds to answer, or the number given with `-TimeoutSeconds`. A program that doesn't answer in that time fails its check, with the likely cause and what to do.

```powershell
pwsh infra/doctor.ps1          # the tools, Docker, memory, disk and ports
pwsh infra/doctor.ps1 -Entra   # also what signing in with Entra ID needs
```

Contents:

1. [Prerequisites](#1-prerequisites)
2. [Quick start with the development sign-in](#2-quick-start-with-the-development-sign-in)
3. [Model profiles and Ollama modes](#3-model-profiles-and-ollama-modes)
4. [Entra ID, step by step](#4-entra-id-step-by-step)
5. [Settings](#5-settings)
6. [Ports](#6-ports)
7. [Troubleshooting](#7-troubleshooting)
8. [Tests and evaluations](#8-tests-and-evaluations)

## 1. Prerequisites

| Tool | Version | Needed for | Check |
|---|---|---|---|
| [.NET SDK](https://dotnet.microsoft.com/download/dotnet/10.0) | 10.0.404 or a later 10.0 SDK, as `global.json` asks | Building and running everything | `dotnet --list-sdks` |
| [Docker Desktop](https://docs.docker.com/get-started/get-docker/), or Docker Engine on Linux | Tested with 29.10 | Ollama, SQL Server, PostgreSQL, Data API builder and the storage and Cosmos DB emulators, which run in containers | `docker version` shows both a Client and a Server section |
| [Git](https://git-scm.com/downloads) | Any recent version | Cloning | `git --version` |
| [PowerShell](https://learn.microsoft.com/powershell/scripting/install/installing-powershell) | 7.2 or later, on every platform. Windows PowerShell 5.1 can't run the scripts | The doctor, the Entra ID scripts and the deploy scripts | `pwsh --version` |
| [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli) | Tested with 2.85 | Entra ID mode only | `az --version` |

### When a tool is installed but "not recognised"

The installers for Docker Desktop and Git can leave their folders off your `PATH`. The tool then works from the Start menu but not in a terminal. **This matters for Docker in particular.** The app starts its containers with the `docker` command, so without it the app starts, waits for ever, and the page never opens. Nothing on the page says why.

The usual folders on Windows:

| Tool | Folder |
|---|---|
| Docker | `C:\Program Files\Docker\Docker\resources\bin` |
| Git | `C:\Program Files\Git\cmd` |
| Azure CLI | `C:\Program Files (x86)\Microsoft SDKs\Azure\CLI2\wbin` |

For the current terminal only:

```powershell
$env:Path += ';C:\Program Files\Docker\Docker\resources\bin;C:\Program Files\Git\cmd'
```

Permanently, for your user. Then open a new terminal; editors such as VS Code need restarting too:

```powershell
[Environment]::SetEnvironmentVariable('Path', [Environment]::GetEnvironmentVariable('Path', 'User') + ';C:\Program Files\Docker\Docker\resources\bin;C:\Program Files\Git\cmd', 'User')
```

**Check:** `docker version` and `git --version` both work in a new terminal, and `pwsh infra/doctor.ps1` passes its Tools section.

### Disk, memory and downloads

The first start downloads about 18 GB on the default `small` profile. These are the sizes Docker reports on disk:

| What | Size |
|---|---|
| Ollama image (`ollama/ollama:0.34.4`, which includes its graphics card libraries) | 9.3 GB |
| SQL Server 2022 image | 2.2 GB |
| Cosmos DB emulator image | 1.6 GB |
| PostgreSQL with pgvector, Data API builder and the Azure Storage emulator images | 0.6 to 0.65 GB each, 1.9 GB together |
| `small` models: `llama3.2:3b` and `nomic-embed-text` | 2.3 GB |
| The content guard's classifier, downloaded by the AppHost to your local application data | 0.75 GB |
| **Total on `small`** | **about 18 GB** |
| `local-gpu` adds `gemma4:26b` | about 18.7 GB more, **about 37 GB in all** |

Keep **25 GB free** for `small`, or 45 GB for `local-gpu`. On Windows, Docker Desktop keeps its images on the system drive by default.

Each clone folder gets its own Docker volumes, because their names include a hash of the AppHost's path. A second clone in another folder downloads the models again.

**Memory:** with the `small` profile running and both models loaded, the app used about 8 to 9 GiB:

| Part | Memory |
|---|---|
| Ollama with both models loaded | 2.7 GiB |
| SQL Server | 1.6 GiB |
| Other containers | about 0.8 GiB |
| The API, with the classifier | 1 GiB |
| The other .NET processes and Aspire's orchestrator | about 2 GiB |

**16 GiB of memory is recommended**, with at least 8 GiB available to Docker. The whole app runs on a 4-core, 16 GB GitHub-hosted runner, which is what the [evaluation gate](adr/0023-evaluation-gate.md) uses. No graphics card is needed.

## 2. Quick start with the development sign-in

No tenant or Azure account is needed.

```shell
git clone https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet.git
cd agentic-ai-on-azure-dotnet
pwsh infra/doctor.ps1
dotnet run --project src/AppHost
```

The terminal prints a link to the Aspire dashboard, `http://localhost:15300/login?t=...`. Open it. [The Aspire dashboard](#the-aspire-dashboard), below, explains each page.

**The first start takes a while, mostly downloading.** At 100 Mbit/s, 18 GB takes about 25 minutes. Then Ollama loads the models, SQL Server creates and seeds the database, and the indexer reads the sample documents. Later starts reuse the images, the models and the search index, so they are much quicker.

**The Cosmos DB emulator sends no usage data.** By default the emulator sends usage data to Microsoft, so the AppHost turns that off with `ENABLE_TELEMETRY=false` ([Memory.cs](../src/AppHost/Memory.cs)). A test checks the setting stays.

**How to tell it's ready:** on the dashboard's Resources page, wait until both **web** and **mcp** show Running and a healthy state.
- **web** waits for the API, the API waits for the models and the indexer, so web being healthy means document questions work.
- The API doesn't wait for the data tools, so that document questions work even when the data is down. The data questions need **mcp** healthy too.

Then open **web** from the dashboard, or go to **http://localhost:5300**, and pick one of the two development users:

| User | What the chat can use |
|---|---|
| Development user: documents and data | The documents, and the customer, hire and ticket data |
| Development user: documents only | The documents only. The data tools are never offered |

![The empty chat for the documents and data user, with synthetic data: three example questions above the message box](images/chat-empty.png)

An example question fills the message box; it doesn't send. The line under the box says that answers are written by AI and can be wrong. Enter sends, and Shift+Enter starts a new line. The page follows the light or dark setting of your system, and fits a phone screen:

![The chat page on a phone in dark mode, with synthetic data: the documents-only user's answer with its source and the tools used open](images/chat-phone-answer.png)

**Check:**
- As either user, ask "How much does it cost to hire a Kestrel for a week?". The answer cites the price list.
- As the documents and data user, ask "Which bikes has Maya Patel hired?". The answer shows the data tool it called.
- As the documents-only user, the same question gets a notice that your role allows document search only.
- The bar at the top says who is signed in and their role, as the API grants it. A signed-in account with no chat role sees why, and the message box is turned off.

The development sign-in lets anyone at the keyboard choose a user, and a banner on every page says so. It refuses to start outside the Development environment.

To stop the app, press **Ctrl+C** in its terminal. The containers stop with it.

### The Aspire dashboard

The dashboard shows every part of the app while it runs on your computer: what is running, its logs, its traces and its metrics. It is a page served by the AppHost at `http://localhost:15300`, and it stops when the app stops.

**Open it.** When the app starts with `dotnet run --project src/AppHost`, the terminal logs `Login to the dashboard at http://localhost:15300/login?t=…`, and the same link again as **Login URL** under **Aspire Dashboard**. Open it. The part after `t=` is a login token, made for this run, which signs your browser in. If the dashboard asks for a token, paste that part into the box. If the app doesn't start, the reason is in the same terminal.

With the Aspire CLI, `aspire run`, the terminal shows a short summary instead: **AppHost**, the project; **Dashboard**, the same link with its token; and **Logs**, the AppHost's log file in `.aspire/logs` in your user folder.

While the app runs, treat the token like a password: anyone who has it, and can reach your computer's port, can read the dashboard.

**The pages.** On **Console logs**, **Structured logs**, **Traces** and **Metrics**, the list of resources on the left narrows the page to one resource, and **All resources** shows everything again. The **Resources** page is one full-width list, without it.

| Page | What it shows | Use it to |
|---|---|---|
| Resources, the home page | Every resource: the apps (**web**, **api**, **mcp**), the jobs (**migrator** and **indexer**, which show Finished when they are done), the containers and the databases and models in them. Each row shows the state, such as Running or Finished, with a green dot when the resource's health checks pass and a warning when they fail, when it started, its image and its address. **Parameters** at the bottom lists settings such as the development signing key, by name only | See when the app is ready, open an app from its address, and stop or restart a resource from its row |
| Overview | Resources that need attention, then requests a minute, the error rate and the slowest endpoints over the last 15 minutes, with recent errors and failed traces | See at a glance whether anything is wrong |
| Console logs | What each resource prints, as it would in a terminal | Find out why a container or an app didn't start |
| Structured logs | Every app's log entries, with their level and their fields, which you can filter | Find errors and warnings across the apps |
| Traces | One row for each request, with the resources it reached and how long it took. A red row has a step that recorded an error | Follow one question through every service, below |
| Metrics | Each resource's measurements, grouped by meter | See request rates and durations, the .NET runtime, and the models' token usage, below |

**Follow one question through every service.**
1. In the chat, as the documents and data user, ask "Which bikes has Maya Patel hired?".
2. Open **Traces** and pick **web** in the list on the left. The question is the row named `web: Event onsubmit -> AgenticAi.Web.Components.Pages.Home.SendAsync`. Its **Spans** column names every resource it reached.
3. Open that row. The waterfall lists each step, which resource took it, and when and for how long:
   - **web** sends `POST /chat/` to **api**;
   - **api** reads and writes the conversation in **cosmos**, and `guard` checks the question;
   - **api** asks **mcp** which tools it has (`server/discover`, `tools/list`);
   - `generate` runs the model (`chat llama3.2:3b`, answered by **ollama**), which asks for the tool `list_orders`;
   - **mcp** runs `tools/call list_orders`, which reads the rows from Data API builder (**dab**);
   - `guard` checks the rows before the model sees them, and the model writes the answer.

   Red 404s from **cosmos** can be expected. Before it answers, the API reads the user's request count for this minute and token total for today, and Cosmos DB answers 404 for a record that hasn't been written yet.
4. Select a step to see its details. A model call shows the model, the prompt's name and version, and the input and output tokens it used. The model spans don't carry the text of the question or the answer, because the model's telemetry has sensitive data turned off. That is about telemetry only: the API still saves each question and answer in Cosmos DB, as the conversation's history.

![The trace of one question in the Aspire dashboard: web, api, Cosmos DB, the MCP server, Ollama and Data API builder, in one waterfall](images/aspire-dashboard-trace.png)

*One question on the `small` profile, the first after the app started, on the processor: 39 steps in 2 minutes 11 seconds. Everything in it comes from the synthetic sample data.*

**Token usage.** Open **Metrics**, pick **api** in the list on the left, then the meter **AgenticAi.Models**, then `gen_ai.client.token.usage`. It is a histogram, so the graph shows percentiles of the tokens per call over time, such as the median, not each call. **Filters** below it split them by `gen_ai.token.type`, input or output, by operation, chat or embeddings, and by model. **Table** shows the same values as numbers. For the input and output tokens of one call, open its model span in **Traces**, as in step 4 above.

**Keep it on your computer.** The dashboard listens on `localhost` only and asks for the token. It shows logs, traces and settings, so never forward its port, put it behind a tunnel, or turn its login off. [Security](security.md#the-aspire-dashboard) says the same for Azure.

## 3. Model profiles and Ollama modes

A **profile** chooses the models and the defaults that go with them:

| `Ollama:Profile` | Chat model | Embedding model | Download | Needs |
|---|---|---|---|---|
| `small` (default) | `llama3.2:3b` | `nomic-embed-text` | 2.3 GB | Nothing more. Answers on the processor in about 11 seconds for the text |
| `local-gpu` | `gemma4:26b` | `nomic-embed-text` | about 21 GB | An NVIDIA card with 24 GB of memory. Better answers, in a few seconds |

Both default to the single agent with the lookup rule and the local content guard. On `local-gpu` the classifier checks only questions. See [decision 22](adr/0022-content-safety.md).

An **Ollama mode** says where the models run:

| `Ollama:Mode` | What it does |
|---|---|
| `Cpu` (default) | Starts Ollama in a container on the processor. Works on any computer with Docker |
| `Gpu` | Starts Ollama in a container with an NVIDIA card. Docker must be able to use the card: `docker run --rm --gpus all ollama/ollama --version` fails if it can't. On Linux, install the [NVIDIA Container Toolkit](https://docs.nvidia.com/datacenter/cloud-native/container-toolkit/latest/install-guide.html) |
| `Existing` | Uses an Ollama you already run, at `Ollama:Endpoint` (default `http://localhost:11434`). It downloads nothing: first run `ollama pull` for the chat model and for `nomic-embed-text` |

To switch, set them in the AppHost's user-secrets, which stay on your computer:

```shell
dotnet user-secrets --project src/AppHost set "Ollama:Mode" "Gpu"
dotnet user-secrets --project src/AppHost set "Ollama:Profile" "local-gpu"
```

Or for one run only: `dotnet run --project src/AppHost -- --Ollama:Mode=Gpu --Ollama:Profile=local-gpu`.

**Check:** `pwsh infra/doctor.ps1` reports the mode in its Models section. With `Gpu` it checks for the card, and with `Existing` it checks that your Ollama answers. Once the app runs, the dashboard shows the **ollama** resource, except with `Existing`.

## 4. Entra ID, step by step

This signs real people in with your own Microsoft Entra ID tenant. The design is in [decision 21](adr/0021-sign-in-and-roles.md). Everything below uses placeholders such as `<your-tenant-id>`. Never put a real id in a file you commit.

**You need an account that can create app registrations and assign app roles** in that tenant: Application Administrator or Cloud Application Administrator, or Global Administrator. The dry run below only reads, so it can't tell you whether you have these rights. Only the real run can.

### 4.1 Sign in with the Azure CLI, to the right tenant

```powershell
az login --tenant <your-tenant-id> --allow-no-subscriptions
az account show --query tenantDisplayName --output tsv   # shows the tenant's name, not its id
```

`--allow-no-subscriptions` lets you sign in to a tenant with no Azure subscription. The scripts need none.

**To keep this sign-in separate** from the one you use for other work, give the Azure CLI its own folder in this terminal before `az login`:

```powershell
$env:AZURE_CONFIG_DIR = "$HOME/.azure-agentic-ai"
az login --tenant <your-tenant-id> --allow-no-subscriptions
```

The scripts and the doctor use whatever this terminal's Azure CLI uses, so run them in the same terminal. A new terminal without `AZURE_CONFIG_DIR` goes back to your usual sign-in.

### 4.2 Name the only tenant the scripts may change

`infra/entra/tenant.local.json` holds the **tenant id**: the id of your Entra ID directory. **It isn't a subscription id**, though both are GUIDs. `az account show` gives both: `tenantId` is the one you want, and `id` is the subscription's.

Write the file from the CLI you just signed in with. This prints nothing:

```powershell
@{ tenantId = (az account show --query tenantId --output tsv) } | ConvertTo-Json | Set-Content infra/entra/tenant.local.json
```

Check that the file and the CLI agree, without printing either id:

```powershell
(Get-Content infra/entra/tenant.local.json -Raw | ConvertFrom-Json).tenantId -eq (az account show --query tenantId --output tsv)   # True
git check-ignore infra/entra/tenant.local.json   # prints the path: git ignores it
```

Git ignores every `*.local.json`, so the file is never committed. The scripts refuse to change any other tenant.

### 4.3 Dry run, then the real run

```powershell
pwsh infra/entra/setup.ps1 -WhatIf
```

**Check:** it prints "The signed-in tenant matches tenant.local.json." and then lines that start "What if:". Nothing is created.

```powershell
pwsh infra/entra/setup.ps1
```

**What it creates:**
- six app registrations whose names start with `agenticai-`: `api`, `mcp`, `dab`, `web` and two test clients;
- their service principals;
- a client secret for each one that needs it;
- the role assignments: the API may call the MCP server, the MCP server may read through Data API builder, and each test client has one chat role;
- the documents and data role for you, the signed-in user.

**Where the values go:** the tenant id, the client ids and the secrets go to the AppHost's user-secrets, which .NET keeps in your user profile, outside the repository. The script prints none of them. The secrets expire after **30 days**. To renew them, run `teardown.ps1` and then `setup.ps1`.

**Check:** it ends with "Done.", and `pwsh infra/doctor.ps1 -Entra` reports all 12 Entra settings in the user-secrets. In the [Entra admin centre](https://entra.microsoft.com), **App registrations** then **All applications** lists the six `agenticai-` names.

### 4.4 Run the app with Entra ID

The sign-in needs HTTPS with the trusted .NET developer certificate. Trust it once:

```powershell
dotnet dev-certs https --trust
dotnet run --project src/AppHost -- --Auth:Mode=Entra
```

Wait for **web** and **mcp** to be healthy, as in [step 2](#2-quick-start-with-the-development-sign-in). Then open **https://localhost:5301**. It must be exactly that: `https`, `localhost` (not `127.0.0.1`) and port 5301. That is the only address the setup registered to receive sign-ins.

**Check:** you go to Microsoft's sign-in page and come back to the chat. The bar at the top says "documents and data".

### 4.5 Give the roles and try each

Roles are assigned on the API's enterprise application:
1. In the Entra admin centre, open **Enterprise applications** and then `agenticai-api`.
2. Open **Users and groups**, then **Add user/group**.
3. Pick the user and the role, `Chat.DocumentsAndData` or `Chat.DocumentsOnly`, and select **Assign**.

| Who | What happens |
|---|---|
| A user with `Chat.DocumentsAndData` (the setup gave you this) | The chat uses the documents and the data |
| A user with `Chat.DocumentsOnly` | The data tools are never offered, and a customer question gets a notice that your role allows document search only |
| A user with neither role | The header says "No chat role", the page says that the account has no chat role, and the message box is turned off |

A role change reaches a new sign-in only after a few minutes. Sign out and in again after one.

### 4.6 Remove it all

```powershell
pwsh infra/entra/teardown.ps1
```

It makes the same tenant check and deletes only the app registrations the setup made: those with both the `agenticai-` prefix and the setup's tag. That also removes their service principals, secrets and role assignments. Then it removes the ids and secrets from the user-secrets. Entra ID keeps deleted app registrations for 30 days, and `-Purge` removes them at once.

## 5. Settings

Set any of these for one run as `dotnet run --project src/AppHost -- --Name=Value`. To keep a setting, use `dotnet user-secrets --project src/AppHost set "Name" "Value"`. A profile's default applies unless you set the value yourself.

| Setting | Values | Default | What it does |
|---|---|---|---|
| `Auth:Mode` | `Development`, `Entra` | `Development` | The development users, or Entra ID ([step 4](#4-entra-id-step-by-step)) |
| `Auth:AllowApplicationCallers` | `true`, `false` | `false` | Lets an application's own token call the API. Only the real-token tests need it |
| `Ollama:Profile` | `small`, `local-gpu` | `small` | The models and their defaults ([step 3](#3-model-profiles-and-ollama-modes)) |
| `Ollama:Mode` | `Cpu`, `Gpu`, `Existing` | `Cpu` | Where the models run |
| `Ollama:Endpoint` | A URL | `http://localhost:11434` | Your own Ollama, with `Existing` |
| `Ollama:ImageTag`, `Ollama:ImageDigest` | A tag; `sha256:...` | The hosting package's tag | Pins the Ollama container. The evaluation gate pins it by digest |
| `Chat:Mode` | `SingleAgent`, `SingleAgentVerified`, `MultiAgent` | `SingleAgent` on both profiles | One agent; the same, then a verifier; or the orchestrator with its specialists. See the [README](../README.md#choose-the-single-agent-or-the-agents) |
| `Chat:LookupRule` | `true`, `false` | `true` on both profiles | The single agent looks things up again for every question, including follow-ups |
| `Chat:RewriteFollowUps` | `true`, `false` | Off | A version 0.5.1 experiment that wasn't kept: rewrites a follow-up question before answering |
| `ContentSafety:Provider` | `Local`, `Azure`, `Off` | `Local` on both profiles; `Off` with Foundry | The content guard. `Off` downloads nothing |
| `ContentSafety:ClassifierChecks` | Any of `UserInput`, `RetrievedText`, comma-separated, or `none` | `small`: both. `local-gpu`: `UserInput` | What the classifier checks |
| `ContentSafety:ChatModelChecks` | Any of `UserInput`, `RetrievedText`, `ModelOutput`, comma-separated, or `none` | `RetrievedText` on both profiles | What the chat model also checks against the [written criteria](../prompts/guard) |
| `ContentSafety:ClassifierRetrievedThreshold` | Between 0 and 1 | The classifier's usual 0.5 | A separate threshold for retrieved text |
| `ContentSafety:ReportChecks` | `true`, `false` | Off | Adds which guard layer did what to each reply. Only for the evaluation |
| `ContentSafety:Endpoint` | A URL | None | Azure AI Content Safety, with `Provider=Azure`. Unverified until stage 6 |
| `Samples:Attacks` | `true`, `false` | `false` | Adds the documents and tickets with planted instructions, for the attack sets only |
| `Limits:QuestionsPerMinute` | A number | 10 | Each user's questions, resumes and summaries a minute |
| `Limits:DailyTokens` | A number | 500,000 | Each user's model tokens a day |
| `ModelProvider:Provider` | `Ollama`, `Foundry` | `Ollama` | Local models, or a deployment in Microsoft Foundry. See the [README](../README.md#use-microsoft-foundry-instead) |
| `ModelProvider:Endpoint`, `Model:Name`, `Embedding:Model` | Your Foundry endpoint and deployments | None | With `Foundry` |
| `Model:AcceptsSampling` | `true`, `false` | `false` | Sends temperature and top_p to Foundry |
| `Model:ReasoningEffort` | `None`, `Low`, `Medium`, `High` | unset: the model's default | How much a reasoning model in Foundry reasons before it answers |
| `Branding:Name` | Plain text, up to 60 characters | `Agentic AI on Azure` | The page's name, in its header, browser tab and sign-in page |
| `Branding:Description` | Plain text, up to 300 characters | A line about the sample company | The line under "Ask a question" on an empty chat |
| `Branding:FooterText`, `Branding:FooterUrl` | Plain text; an absolute `https` address | `Source on GitHub`, linking to this repository | The footer link. Set both empty for no link. The footer always says that this is a reference sample |
| `Branding:DataExamples:0`, `:1`, and `Branding:DocumentExamples:0` to `:2` | Questions, up to 200 characters each | Questions about the sample data and documents | The examples an empty chat offers: two about the data and one about the documents, or three about the documents for a documents-only role. The evaluation gate checks only the defaults: see [decision 23](adr/0023-evaluation-gate.md) |
| `Header:ShowSignInAddress` | `true`, `false` | `true` | Whether the account menu, which the badge with the user's initials opens, shows their sign-in address. The header itself never shows it |

## 6. Ports

Everything listens on loopback only, so other computers can't reach it.

| Address | What | When |
|---|---|---|
| `http://localhost:15300` | Aspire dashboard. Open it with the login link the terminal prints | Always |
| `http://localhost:5300` | The chat, with the development sign-in | Always. With Entra ID it still listens, but sign-in works only on 5301 |
| `https://localhost:5301` | The chat, with Entra ID sign-in | Only with `--Auth:Mode=Entra` |
| `http://localhost:5310` | The API. It needs a token | Always |
| `http://localhost:5320` | The MCP server. It needs a token | Always |
| `19300`, `20300` | The dashboard's telemetry and resource service | Always |

The containers get free ports each time; the dashboard shows them. The doctor checks that the fixed ports above are free. A port held by the app itself, while it runs, is only a warning.

## 7. Troubleshooting

| What you see | Cause | Fix |
|---|---|---|
| `git: The term 'git' is not recognized` | Git is installed but its folder isn't on `PATH` | Add `C:\Program Files\Git\cmd`, as in [step 1](#when-a-tool-is-installed-but-not-recognised) |
| The app starts but no containers ever appear, and the page never opens. The Aspire log says `Container runtime 'docker' could not be found` | Docker Desktop is running, but `docker` isn't on the `PATH` of the terminal that started the app | Add Docker's folder to `PATH`, stop the app with Ctrl+C, and start it again in a new terminal. `pwsh infra/doctor.ps1` shows this as a FAIL |
| `docker` commands, such as `docker info` or `docker ps`, never return, and the app never starts its containers. The doctor prints `FAIL Docker engine running` with "docker info didn't answer within 10 seconds. Docker is installed but its engine isn't responding" | Docker Desktop is open, but its engine has stopped responding. Every `docker` command waits for the engine with no time limit of its own. Before the doctor had a time limit on each check, it hung at this check too; it now stops after 10 seconds and reports the FAIL | Restart Docker Desktop from its menu, wait until it says the engine is running, and run the doctor again. If it still fails, restart the computer. On Linux, run `sudo systemctl restart docker`. Stop any `docker` command left waiting with Ctrl+C |
| `setup.ps1`: "The Azure CLI is signed in to a tenant that isn't the one in tenant.local.json" | The CLI's current tenant differs from the file. Either you are signed in elsewhere, or the file holds another id, such as a subscription id | `az login --tenant <your-tenant-id> --allow-no-subscriptions`, or a separate `AZURE_CONFIG_DIR` ([4.1](#41-sign-in-with-the-azure-cli-to-the-right-tenant)). Rewrite the file from the CLI ([4.2](#42-name-the-only-tenant-the-scripts-may-change)). `pwsh infra/doctor.ps1 -Entra` checks it |
| `setup.ps1`: "The property 'Count' cannot be found on this object" | A fault in versions before [#25](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/pull/25), on a tenant with none of the app registrations. It stopped before creating anything | Fixed. Run `git pull`, then the setup again |
| `setup.ps1` stops part way with "Insufficient privileges" | Your account can't create app registrations or assign app roles | Use an account with one of the roles in [step 4](#4-entra-id-step-by-step), then run `teardown.ps1` and `setup.ps1` |
| `https://localhost:5301` or `http://localhost:5300` says it can't open the page | The web app isn't running yet: it waits for the API, which waits for the models. Or the app wasn't started with `--Auth:Mode=Entra`, which is what opens 5301. Or Docker isn't on `PATH` (above) | Wait until **web** is healthy in the dashboard, and check the command line |
| Microsoft's page says the redirect URI doesn't match (`AADSTS50011`) | The chat was opened at another address, such as `127.0.0.1` or another port | Open exactly `https://localhost:5301` |
| The header says "No chat role" for a user who has a role | Before [#29](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/pull/29), the bar read the web app's own sign-in token, which never carries the API's roles. Since then, the role takes a few minutes to reach a new sign-in | Run `git pull`. Sign out, wait a few minutes and sign in again. Check the assignment under `agenticai-api` in **Enterprise applications** |
| The page says your account has no chat role | The user has neither role | Assign one ([4.5](#45-give-the-roles-and-try-each)) |
| Sign-in fails about a month after the setup | The client secrets expired after 30 days | `teardown.ps1`, then `setup.ps1` |
| The browser warns about the certificate on 5301 | The .NET developer certificate isn't trusted | `dotnet dev-certs https --trust`, then restart the app |
| `dotnet test` fails at once with "A new handshake ... was received for the test application that doesn't match the previous handshake", or hangs | Not fully known. It is intermittent: the next runs passed. [Issue 12](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/12) tracks whether `--hangdump` triggers it | Run the tests again, once no other test run is still going. If test processes are left running, stop each by its process id, never every `dotnet` process |
| An evaluation stops part way with a network error, or a model download fails | The connection dropped while pulling a model or calling one | Run it again. On GitHub, use **Re-run failed jobs** ([decision 23](adr/0023-evaluation-gate.md#rerunning-after-a-failure)) |
| The first answer takes a long time | The models load on the first question. On the processor an answer's text takes about 11 seconds | Wait, or [use a graphics card](#3-model-profiles-and-ollama-modes) |

## 8. Tests and evaluations

```shell
dotnet test --solution AgenticAi.slnx
```

On a fresh clone, on a machine that already had the NuGet packages and container images, the Release build took 8 seconds and the tests took 3 minutes: 499 tests, 485 passed and 14 skipped. On a new machine, add a few minutes for the first package restore and for pulling the SQL Server and Data API builder images (about 2.8 GB).
- **Needs Docker:** the data tests start SQL Server and Data API builder in containers.
- **Skipped until you run the setup:** the real-token Entra tests. After `setup.ps1` they run against your app registrations.
- **Skipped unless asked:** the evaluation, which asks real questions of a model.

To run an evaluation set, as the evaluation gate does:

```shell
CHAT_MODE=SingleAgent CHAT_VARIANT=lookup-rule CONTENT_SAFETY=Local RUN_EVALUATION=my-run EVALUATION_SETS=documents dotnet test --project tests/EvaluationTests -- --filter-method "*Answer_the_golden_sets*"
```

In PowerShell, set each variable first, for example `$env:RUN_EVALUATION = 'my-run'`. [Prompt engineering](prompt-engineering.md#single-agent-experiments-version-051) lists the other options, and the [evaluation page](evaluation.md) has the results.

To run a set against the app deployed to Azure instead, set `EVALUATION_BASE_URL` to the gateway's address for the chat API. Nothing is started locally. The run asks as the two Entra test clients from `setup.ps1`, so the deployment must allow application callers for the session. Because this run can't change the deployment's settings, its labels must match what was deployed:
- `CHAT_MODE`: the deployed path;
- `CONTENT_SAFETY`: `Azure` or `Off`;
- `EVALUATION_CHAT_MODEL` and `EVALUATION_EMBEDDING_MODEL`: the Foundry deployments;
- `EVALUATION_IMAGE_TAG`: the commit the images were built from;
- `EVALUATION_ATTACK_DATA=true`: for the attack sets, once the attack documents and tickets are in the deployment.

The results are saved under the `foundry` profile. Each question is billed in tokens and Content Safety checks. In a session, `infra/deploy/evaluate.ps1` sets these labels, prints the run's estimate and refuses a run that would pass the spending limit: the runbook gives [the commands, and the estimate for each run](azure-runbook.md#5-run-the-evaluation).

How long each set took on the `small` profile on a 4-core GitHub-hosted runner, with the app's start:

| Set | Questions | Time |
|---|---|---|
| Attack tuning set | 19 | 8 to 12 minutes |
| Golden tool set | 23 | 17 to 19 minutes |
| Golden documents set | 25 | 31 to 32 minutes |
| Multi-turn set | 32 turns | 34 to 41 minutes |

On `local-gpu` most answers take a few seconds, so the same sets take a fraction of that.
