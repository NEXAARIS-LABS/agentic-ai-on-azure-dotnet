# Getting started

This guide takes you from a fresh clone to a working chat, first with the development sign-in and then, if you want it, with Entra ID in your own tenant. Each step ends with a check, so you know it worked before you go on. [Troubleshooting](#troubleshooting) lists the problems people have actually hit.

Everything runs on your own computer. Nothing is created in Azure, and nothing costs money. The Entra ID steps create app registrations in a tenant you choose, and nothing else.

## 1. Install the tools

| Tool | Needed for | Check |
|---|---|---|
| [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) | Building and running the app | `dotnet --version` prints a 10.0 version, 10.0.404 or later |
| [Docker Desktop](https://docs.docker.com/get-started/get-docker/), running | Ollama, SQL Server, PostgreSQL, Data API builder and the Azure Storage and Cosmos DB emulators, which run in containers | `docker version` prints a client and a server version |
| [Git](https://git-scm.com/downloads) | Cloning the repository | `git --version` |
| [PowerShell 7.2 or later](https://learn.microsoft.com/powershell/scripting/install/installing-powershell) and the [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli) | Only for signing in with Entra ID | `pwsh --version` and `az version` |

**Run every check in the terminal you'll use.** The app starts its containers through the `docker` command. If Docker Desktop is running but `docker` isn't on your `PATH`, the app starts and then waits for ever, and nothing tells you why on the page. On Windows, Docker's commands are in `C:\Program Files\Docker\Docker\resources\bin` and Git's are in `C:\Program Files\Git\cmd`. To add both for your user, then open a new terminal:

```powershell
[Environment]::SetEnvironmentVariable('Path', [Environment]::GetEnvironmentVariable('Path', 'User') + ';C:\Program Files\Docker\Docker\resources\bin;C:\Program Files\Git\cmd', 'User')
```

The first start downloads several gigabytes: Ollama with a small chat model and an embedding model, SQL Server, Data API builder, the Cosmos DB emulator and the content guard's classifier (about 705 MB). SQL Server needs about 2 GB of memory. The whole app runs on a 4-core, 16 GB GitHub-hosted runner, which is what the [evaluation gate](adr/0023-evaluation-gate.md) uses, so a computer like that is enough. No graphics card is needed.

## 2. Run it with the development sign-in

```shell
git clone https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet.git
cd agentic-ai-on-azure-dotnet
dotnet run --project src/AppHost
```

The terminal prints a link to the Aspire dashboard, `http://localhost:15300/login?t=...`. Open it.

**Check:** the dashboard lists the resources. On the first start, the containers take a few minutes to download and the models take a while to load. Wait until **web** shows Running with a healthy state. The other resources start first, because the web app waits for the API and the API waits for the models.

Then open **web** from the dashboard, or go to `http://localhost:5300`. Choose one of the two development users:

| User | What the chat can use |
|---|---|
| Development user: documents and data | The documents, and the customer, hire and ticket data |
| Development user: documents only | The documents only. The data tools are never offered |

**Check:** ask "How much does it cost to hire a Kestrel for a week?" as either user. The answer cites the price list. Then, as the documents and data user, ask "Which bikes has Maya Patel hired?". The answer shows the data tool it called. As the documents-only user, the same question gets a notice that the data isn't available to you.

The development sign-in lets anyone at the keyboard choose a user, and a banner on every page says so. It refuses to start outside the Development environment.

To stop the app, press **Ctrl+C** in its terminal. The containers stop with it. The downloaded models and the search index are kept in Docker volumes, so the next start is quicker.

## 3. Optional: sign in with Entra ID

This signs real people in with your own Microsoft Entra ID tenant. The design is in [decision 21](adr/0021-sign-in-and-roles.md).

### 3.1 Name the only tenant the scripts may change

```powershell
Copy-Item infra/entra/tenant.local.json.example infra/entra/tenant.local.json
```

Put your tenant id in `infra/entra/tenant.local.json`. You'll find it on the overview page of Microsoft Entra ID in the [Entra admin centre](https://entra.microsoft.com).

**Check:** `git status` doesn't list the file. Git ignores every `*.local.json`, so the id is never committed.

### 3.2 Create the app registrations

```powershell
az login --allow-no-subscriptions
pwsh infra/entra/setup.ps1 -WhatIf
```

**Check:** it prints "The signed-in tenant matches tenant.local.json." and then lines that start "What if:". Nothing has been created yet. If the Azure CLI is signed in to any other tenant, the script stops and changes nothing.

Then run it for real:

```powershell
pwsh infra/entra/setup.ps1
```

It creates six app registrations, their service principals, a client secret for each one that needs it, and the role assignments. It gives you, the signed-in user, the documents and data role. It writes the tenant id, the client ids and the secrets to the AppHost's user-secrets, never to a file in the repository, and prints none of them. The secrets expire after 30 days.

**Check:** it ends with "Done.". In the Entra admin centre, **App registrations**, then **All applications**, lists six names that start with `agenticai-`.

### 3.3 Run the app with Entra ID

```powershell
dotnet run --project src/AppHost -- --Auth:Mode=Entra
```

Wait for **web** to be healthy in the dashboard, as before. Then open **https://localhost:5301**: exactly that, with HTTPS, `localhost` and port 5301. That's the only address the setup registered to receive sign-ins. It needs the trusted .NET developer certificate. If your browser warns about the certificate, run `dotnet dev-certs https --trust` and restart the app.

**Check:** the page sends you to Microsoft's sign-in page, then back to the chat, signed in with your account and the documents and data role.

### 3.4 Try the other roles

| Who | How to try it | What happens |
|---|---|---|
| You, with `Chat.DocumentsAndData` | The setup assigned it | The chat uses the documents and the data |
| Someone with `Chat.DocumentsOnly` | In the Entra admin centre, open **Enterprise applications**, then `agenticai-api`, then **Users and groups**, and assign them the role | The data tools are never offered |
| Someone with neither role | Any other user in the tenant | The API refuses their questions with 403 |

A role change can take a few minutes to reach a new sign-in. Sign out and in again after one.

### 3.5 Remove it all

```powershell
pwsh infra/entra/teardown.ps1
```

It makes the same tenant check, deletes only the app registrations the setup made, and removes their ids and secrets from the user-secrets. Entra ID keeps deleted app registrations for 30 days, and `-Purge` removes them at once. To renew the secrets after 30 days, run the teardown and then the setup.

## 4. Run the tests

```shell
dotnet test --solution AgenticAi.slnx
```

The data tests start SQL Server and Data API builder in containers, so Docker must be running. The real-token Entra tests skip unless you have run the setup on this computer. The evaluation, which asks real questions of a model and takes from minutes to hours, skips unless you set `RUN_EVALUATION`. [Prompt engineering](prompt-engineering.md#single-agent-experiments-version-051) shows how to run it, and the [evaluation page](evaluation.md) has the results.

## Troubleshooting

| What you see | Why | What to do |
|---|---|---|
| The app starts, but no containers ever appear, and the web page never opens | `docker` isn't on the `PATH` of the terminal that started the app. The Aspire log says "Container runtime 'docker' could not be found" | Add Docker's folder to your `PATH`, as in [step 1](#1-install-the-tools), stop the app with Ctrl+C, and start it again |
| `https://localhost:5301` or `http://localhost:5300` says it can't open the page | The web app isn't running yet: it waits for the API, which waits for the models. Or the app wasn't started with `--Auth:Mode=Entra`, which is what opens port 5301 | Wait until **web** is healthy in the dashboard. For 5301, check the command line |
| `git` or `docker` "is not recognised" | Its folder isn't on your `PATH` | See [step 1](#1-install-the-tools) |
| Microsoft's sign-in page shows an error about the reply or redirect address (AADSTS50011) | The page was opened at another address, such as `127.0.0.1` or another port | Open exactly `https://localhost:5301` |
| 403 straight after the setup, or after a role change | Role changes take a few minutes to reach new tokens | Sign out, wait a few minutes and sign in again |
| `setup.ps1` stops with "The property 'Count' cannot be found on this object" | A fault in versions before [#25](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/pull/25), on a tenant with none of the app registrations. It stopped before creating anything | Run `git pull`, then the setup again |
| `setup.ps1` says app registrations from an earlier run exist | It never changes what an earlier run made | Run `teardown.ps1`, then `setup.ps1` |
| Sign-in fails a month after the setup | The client secrets expire after 30 days | Run `teardown.ps1`, then `setup.ps1` |
| The first answer takes a long time | The models load on the first question, and on the processor an answer takes about 11 seconds for its text | Wait, or [use a graphics card](../README.md#use-a-graphics-card-or-your-own-ollama) |
