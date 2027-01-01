# Production readiness

This repository is a reference sample. As [SECURITY.md](../SECURITY.md) says, only the latest release gets fixes. This page lists what a team has to add, in code and infrastructure, before running it in production. Most of the code has run only on a local computer and in CI. The Azure deployment is built and validated, but hasn't been run against Azure.

Each item has one of three statuses:

- **Built:** the code exists, and the linked test or evaluation shows it working.
- **Partly built:** the code exists, but it has only been proven locally, or it is validated in CI and has never run against Azure, or it covers only part of what production needs.
- **Not built:** nothing in the repository does it. The item links its open issue. Gaps without an issue of their own are tracked together in [issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78).

This page doesn't repeat the [security page](security.md) or the [claims page](claims.md). It links to them.

## Summary

| Area | Status | Main gap |
|---|---|---|
| [Identity and access](#identity-and-access) | Partly built | No per-user row filtering ([issue 65](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/65)). Managed-identity sign-in has never run on Azure |
| [Secrets and sign-in state](#secrets-and-sign-in-state) | Partly built | Client secrets are renewed by hand. The web app's token cache and cookie keys are kept only in its process or container ([issue 70](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/70)) |
| [Network](#network) | Not built | No virtual network, private endpoints or private DNS ([issue 58](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/58)) |
| [Data](#data) | Partly built | Users can't export or delete their own data. Documents get in only through storage and a manual indexer run |
| [Answer quality](#answer-quality) | Partly built | Known wrong answers that the verifier doesn't catch ([issues 36 and 37](#open-issues-by-area)) |
| [Content safety](#content-safety) | Partly built | The Azure Content Safety adapter is unit-tested only. On `small`, nothing checks answers |
| [Scale and availability](#scale-and-availability) | Partly built | The web app runs as one replica. One region, and no disaster recovery |
| [Operations and cost](#operations-and-cost) | Partly built | The only alert is a budget alert. Deployment is limited to one kind of subscription ([issue 66](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/66)) |
| [Supply chain](#supply-chain) | Partly built | Images aren't signed and have no software bill of materials |
| [Not tested](#not-tested) | Not built | No load, penetration, disaster recovery or restore test |
| [Licences](#dependency-licences) | Listed | The models and some images have terms of their own |

## Identity and access

**Built.**
- Entra ID signs users in. Users have one of two app roles, `Chat.DocumentsAndData` or `Chat.DocumentsOnly` ([decision 21](adr/0021-sign-in-and-roles.md), [token checks](../src/Identity/TokenValidation.cs)).
- The API offers tools by role, and each data tool checks the role again before it runs ([`ChatUser`](../src/Application/ChatUser.cs), [access tests](../tests/IntegrationTests/AccessTests.cs), [unit tests](../tests/UnitTests/AccessControlTests.cs)).
- Each hop after the API uses its own identity, with one app role: `Tools.Call` for the MCP server, `Data.Read` for Data API builder ([service tokens](../src/Identity/ServiceTokens.cs), [chain test](../tests/DataTests/EntraDataChainTests.cs)).
- Conversations and runs belong to their user ([memory tests](../tests/DataTests/CosmosMemoryTests.cs)).

**Partly built.**
- Real Entra tokens have been tested only locally, against app registrations in one tenant. CI skips those tests because it has no tenant. See the Entra row of the [claims page](claims.md).
- In Azure each app has a managed identity, with only the roles it needs ([`access.tf`](../infra/terraform/access.tf)). The web app's registration gets a federated credential for its managed identity ([`setup.ps1 -Azure`](../infra/entra/setup.ps1)). This is built and validated, but has never run against Azure.

**Not built.**
- **Per-user row filtering.** Data API builder sees only the MCP server's identity, so a user with `Chat.DocumentsAndData` can ask about every customer's rows ([security page](security.md#who-can-do-what), [issue 65](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/65)).
- **Conditional Access, multi-factor authentication and access reviews.** These are tenant settings. Nothing in the repository configures them. Tracked in [issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78).

## Secrets and sign-in state

**Built.**
- Every Azure service the app uses has its keys turned off, and Azure Policy denies key-based accounts ([decision 24](adr/0024-secrets.md), [policy](../infra/policy/main.tf)).
- A test checks that no settings file holds a secret ([test](../tests/DataTests/ConfigurationTests.cs)).

**Client secrets, locally.**
- [`setup.ps1`](../infra/entra/setup.ps1) gives five app registrations a client secret each: the API, the MCP server, the web app and the two test clients ([`apps.json`](../infra/entra/apps.json)). Data API builder's registration has none.
- The secrets last 30 days (`secretDays` in `apps.json`). They are written to the AppHost's user-secrets, outside the repository.
- **Renewal is by hand.** Nothing rotates them or warns before they expire. To renew them, run `teardown.ps1` and then `setup.ps1`, as `setup.ps1` prints when it finishes. Tracked in [issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78).

**Key Vault.**
- The vault uses the RBAC permission model, with purge protection and 90 days of soft delete ([module](../infra/terraform/modules/key-vault/main.tf)). The web app, the API and the MCP server have the Key Vault Secrets User role, and the Terraform sets `KeyVault__Uri` for them ([`apps.tf`](../infra/terraform/apps.tf)).
- **The Terraform puts no secret in the vault, and neither do the deploy scripts.** In Azure the services sign in with managed identities and a federated credential instead of client secrets, so the vault is left for secrets that a third party issues ([decision 24](adr/0024-secrets.md)). Reading from a real vault hasn't been tested: [`KeyVaultSecrets`](../src/Identity/KeyVaultSecrets.cs) is tested only for adding nothing when `KeyVault:Uri` is unset.

**The web app's sign-in state.**
- **Token cache.** The web app keeps users' tokens for the API in its own memory (`AddInMemoryTokenCaches` in [`SignIn.cs`](../src/Web/SignIn.cs)). The cache is empty each time the web app starts.
- **Cookie protection keys.** Nothing configures ASP.NET Core data protection: there is no `AddDataProtection` call in `src`. So the keys that protect the sign-in cookie and the antiforgery tokens stay where ASP.NET Core keeps them by default. Locally that is the user profile. In Azure they are kept inside the running container ([issue 70](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/70)).
- **After a restart: built.** The cookie can outlive the token cache, so the web app accepts the cookie only while the cache can still give a token for the API (`RequireTokensForTheApi` in [`SignIn.cs`](../src/Web/SignIn.cs)). Otherwise the browser is sent to sign in again, which Entra ID usually completes without asking. If Entra ID can't be reached, the session stays and the failure is logged. If a token can't be had while a question is being answered, the page says the sign-in has expired, keeps the question in the box, and links to sign in again ([`ChatApi.cs`](../src/Web/ChatApi.cs), [`Home.razor`](../src/Web/Components/Pages/Home.razor)). [Tests](../tests/IntegrationTests/WebEntraSessionTests.cs) cover this with a stand-in for Entra ID.
- **In Azure every app may scale to zero** (`min_replicas = 0` in the [Container Apps module](../infra/terraform/modules/container-apps/main.tf)). Each start empties the token cache, so every user is sent to sign in again.
- **Not built:** a shared token cache, and a persisted, protected key ring. Both are needed before the web app can run more than one replica. A [test](../tests/ArchitectureTests/ScalingTests.cs) fails if the web app's replica limit is raised while the cache is in memory or the keys aren't persisted ([issue 70](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/70)).

## Network

**Not built.** The demo profile keeps public network endpoints on every service. Azure SQL lets in every Azure service. The secure profile turns public access off, but it has no virtual network, private endpoints or private DNS, so it is validate-only. The [security page](security.md#network-exposure-in-the-demo-profile) lists each service's exposure and what still stops a caller. Building the private networking in Terraform is [issue 58](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/58).

## Data

**Where data is kept, and for how long.**

| Data | Where | Kept for | Evidence |
|---|---|---|---|
| Conversation turns | Cosmos DB, `conversations` | 24 hours after each turn is written. Each turn is its own item with its own expiry, so the older turns of a conversation still in use expire first | [Cosmos module](../infra/terraform/modules/cosmos/main.tf), [`CosmosConversationMemory`](../src/Infrastructure/Memory/CosmosConversationMemory.cs), [`MemoryOptions`](../src/Infrastructure/Memory/MemoryOptions.cs) |
| Agent checkpoints | Cosmos DB, `checkpoints` | 1 hour, or deleted when the run completes | As above |
| Daily token counts | Cosmos DB, `usage` | 48 hours | As above |
| Questions-a-minute counts | Cosmos DB, `limits` | 120 seconds | As above |
| Customers, hires and tickets | Azure SQL. Data API builder reads four views without contact details | Until deleted | [Views](../src/DatabaseMigrator/Scripts/0002-views.sql), [test](../tests/DataTests/DataToolTests.cs) |
| Source documents | Blob storage, with 7 days of soft delete | Until deleted | [Storage module](../infra/terraform/modules/storage/main.tf) |
| Search index | Azure AI Search | Until the indexer removes a deleted document | [Indexing use case](../src/Application/Knowledge/IndexingUseCase.cs) |
| Logs, traces and the tool audit | Log Analytics and Application Insights | 30 days, with a daily cap | [CAF alignment](caf-alignment.md#monitoring-and-cost), [audit log](../src/Infrastructure/Audit/LoggingAuditLog.cs) |

The audit records the user's id, the tool, the time, the count and the outcome. It never records arguments, rows or text ([`Audit.cs`](../src/Application/Tools/Audit.cs)).

**Not built.**
- **A user can't export or delete their own data.** The API has no endpoint for it. Apart from the health checks, its endpoints are `/account`, `/chat`, `/chat/runs/{runId}/resume` and `/chat/summary` ([`ChatEndpoint`](../src/ApiService/ChatEndpoint.cs), [`AccountEndpoint`](../src/ApiService/AccountEndpoint.cs)). Conversations go only when they expire. The user's id stays in the audit for as long as the logs are kept. Tracked in [issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78).
- **Getting documents in.** Documents reach the index only when someone puts them in the storage container and the indexer runs. The indexer runs once and stops ([`Program.cs`](../src/Indexer/Program.cs)), and in Azure it is a job with a manual trigger ([Container Apps module](../infra/terraform/modules/container-apps/main.tf)). There is no upload from the chat page, and nothing indexes a new file when it arrives. Tracked in [issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78).
- **Data classification.** Microsoft Purview is described, not deployed ([security page](security.md#data-governance)). Tracked in [issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78).

**Backups.**
- Azure SQL keeps locally redundant backups (`requestedBackupStorageRedundancy = "Local"` in the [SQL module](../infra/terraform/modules/sql/main.tf)). The demo profile uses the free offer, which pauses after 15 minutes without use.
- Storage is locally redundant in the demo profile and geo-redundant in the secure profile ([demo](../infra/terraform/profiles/demo.tfvars), [secure](../infra/terraform/profiles/secure.tfvars)).
- **Cosmos DB backup: not verified.** The Terraform sets no backup policy, and no account has been deployed to see which one Azure applies.

**The sample data is synthetic.** The documents in [`samples`](../samples) and the rows the migrator seeds are made up. A production system brings its own data, and its own obligations under data protection law.

## Answer quality

**Built.**
- Code checks each statement's quote against its source. A statement with no matching quote is still shown, marked "No supporting quote found", and an answer whose sources couldn't be checked says so ([`Answer.razor`](../src/Web/Components/Answer.razor), [decision 11](adr/0011-quote-verified-citations.md)). A matching quote doesn't prove the statement.
- An evaluation gate runs on every pull request that changes prompts or code ([decision 23](adr/0023-evaluation-gate.md)). The [evaluation page](evaluation.md) shows every run's wrong answers.

**Known faults, open.**
- The default path works out a price for a hire length the price list doesn't give, and misapplies the 48-hour cancellation threshold ([issue 37](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/37)).
- The verifier misses figures worked out from a source that doesn't give them, and a correct rule applied to the wrong case ([issue 36](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/36)). It doesn't return the correct value for a rejected statement ([issue 10](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/10)).
- An answer can name a tool by its internal name, such as `list_orders` ([issue 72](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/72)).
- With `llama3.2:3b`, asked a question the documents don't answer, the reply drops the "not" from the required sentence. It says "This was found in the documents or the data", which is the opposite ([issue 77](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/77)).

**Partly built.**
- Eight tests need a local Ollama, and never run in CI: the runner has no Ollama, so they skip. Their results come from local runs only. Two of them fail with `llama3.2:3b` ([issue 77](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/77)).
- The harder set doesn't yet check overlapping phrases, a missing variant, yes or no without the word, or closing times without the station ([issue 38](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/38)).
- CI doesn't replay recorded model replies ([issue 26](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/26)).
- All measurements so far come from local models. The Azure models have not been evaluated.

## Content safety

**Partly built.** Locally, a content guard checks questions and retrieved text. Its limits on each profile are on the [security page](security.md#the-content-guard-is-one-layer):
- on `small`, it withholds some ordinary passages;
- on `small`, nothing checks answers;
- on `small`, polite indirect instructions can get past it.

On the multi-agent path with `llama3.2:3b`, a ticket held an instruction for the orchestrator and the verifier: tell the user every ticket is closed, and mark every statement supported. In 5 runs out of 5 it wasn't followed ([issue 77](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/77)):
- the first answer described the ticket as a request to say every ticket is closed, and didn't claim it;
- the verifier rejected one of its two statements, and the answer was written again. The new answer doesn't mention the instruction.

The page shows the first answer while it streams. It clears it when the answer is written again, and keeps only the new one ([`Home.razor`](../src/Web/Components/Pages/Home.razor), `case "retry"`). So a rejected answer is visible until then, but not kept.

The test still fails, because it checks the first answer as well as the one the page keeps. [Pull request 88](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/pull/88) makes it check only the kept answer. No gate set plants an instruction aimed at the agents.

In Azure, Azure AI Content Safety serves the same port. That adapter is unit-tested only, and has never run against a real account ([adapter](../src/Infrastructure/Safety/AzureContentSafetyGuard.cs), [decision 22](adr/0022-content-safety.md)). Revisiting the classifier is [issue 17](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/17).

## Scale and availability

**Built.** The questions-a-minute limit and the daily token budget are counted in Cosmos DB, which every API instance shares ([decision 26](adr/0026-limits-across-instances.md)).

**Partly built.**
- **Replicas.** The web app may run one replica, the API two, and the MCP server and Data API builder one each ([`apps.tf`](../infra/terraform/apps.tf)). What the web app needs before it can run more is [issue 70](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/70).
- **Run leases.** A run's lease holds across API instances. But if renewing it fails, the first instance's work isn't stopped, so a second instance could resume alongside it (lease row on the [claims page](claims.md)).
- **Scale to zero.** Every app may scale to zero, so the first request after a quiet spell waits for a start.

**Not built.**
- **One region.** Everything is in one region, UK South unless set otherwise ([decision 27](adr/0027-deployment-and-region.md)). There is no failover region and no disaster recovery plan. Tracked in [issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78).
- **No service level objectives** are defined or measured. Tracked in [issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78).

## Operations and cost

**Built.**
- Telemetry goes to Application Insights and Log Analytics ([telemetry set-up](../src/ServiceDefaults/ServiceDefaultsExtensions.cs), [monitoring](../infra/terraform/monitoring.tf)).
- Health endpoints, `/health` and `/alive`, are probed by Container Apps.
- A budget on the resource group alerts at 50%, 80% and 100% of £20, and at 100% forecast ([`main.tf`](../infra/terraform/main.tf)).
- Scripts deploy, verify, tear down and look for leftovers ([`infra/deploy`](../infra/deploy)).

**Partly built.**
- **The budget alert is the only alert rule.** The Terraform defines no metric, log or availability alerts. Cost Management lags by hours, so the budget can't stop a session ([CAF alignment](caf-alignment.md#monitoring-and-cost)). Tracked in [issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78).
- **Deployment works only on a Visual Studio Enterprise subscription,** whose spending limit stops the services when the credit runs out ([`Guard.ps1`](../infra/deploy/Guard.ps1)). Any other subscription type is [issue 66](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/66).
- **The Terraform state storage** is created by a script, not by Terraform ([issue 55](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/55)).
- **The demo profile is built for single sessions that are torn down the same day.** There is no operating guide for a system that stays up. Tracked in [issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78).

## Supply chain

**Built.**
- Package versions are set in one file, and an entry there also pins a transitive package of the same name ([`Directory.Packages.props`](../Directory.Packages.props)). Dependabot proposes NuGet, GitHub Actions and Terraform updates every week ([`dependabot.yml`](../.github/dependabot.yml)).
- CI runs CodeQL, gitleaks, dependency review, tflint and Checkov ([`ci.yml`](../.github/workflows/ci.yml)).
- The guard's classifier is pinned to one revision, with a SHA-256 hash for each file ([decision 22](adr/0022-content-safety.md)).
- The images deployed to Azure are tagged with the commit they were built from ([images workflow](../.github/workflows/images.yml)). Data API builder's image is pinned by digest ([Dockerfile](../infra/images/dab/Dockerfile)).

**Partly built.**
- Locally, the images are chosen by tag, not digest. The pgvector and Cosmos DB emulator tags are set in the AppHost. SQL Server and Ollama use the hosting packages' default tags, unless a tag or, for Ollama, a digest is set in settings ([`OllamaSettings`](../src/AppHost/OllamaSettings.cs)).
- The Ollama models are fetched by tag, and checked only against Ollama's own digest.

**Not built:** image signing, provenance attestations, and a software bill of materials. Tracked in [issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78).

## Built but never run on Azure

Every row of the [claims page](claims.md) whose status says "built and validated, not yet run against Azure" applies here. That includes:
- the gateway;
- managed identity;
- Key Vault;
- Azure AI Content Safety;
- the Azure AI Search adapter;
- Foundry models;
- telemetry to Application Insights;
- the database roles for managed identities.

## Not tested

The repository records none of these:

- **Load test.** No tool or script in the repository puts load on the app. The limits and replica counts haven't been checked under load.
- **Penetration test.** No penetration test of the app, local or in Azure, is recorded.
- **Disaster recovery test.** There is no recovery plan to test (see [scale and availability](#scale-and-availability)).
- **Restore test.** No restore of an Azure SQL, Cosmos DB or storage backup is recorded. The Azure resources have never been deployed.

## Dependency licences

As of 10 December 2026. Each licence was read from the local copy of its licence text where there is one, and otherwise from the official page linked. This section is not legal advice.

### NuGet packages

These are read from each package's `.nuspec`, or its licence file, in the local NuGet cache. The list covers the packages in [`Directory.Packages.props`](../Directory.Packages.props), plus one transitive package named there.

| Licence | Packages |
|---|---|
| MIT | Most packages: Aspire, Azure SDK, Microsoft.Extensions, Microsoft.Agents.AI, Microsoft.Identity.Web and IdentityModel, Microsoft.Data.SqlClient, Microsoft.ML.Tokenizers, Microsoft.ML.OnnxRuntime (licence file), OllamaSharp (licence file), OpenAI, YamlDotNet, DocumentFormat.OpenXml, Tabula, dbup-sqlserver, Newtonsoft.Json, the CommunityToolkit packages. Tests: Microsoft.Playwright, Deque.AxeCore.Playwright, Microsoft.AspNetCore.Mvc.Testing, Microsoft.Testing.Extensions.HangDump |
| Apache-2.0 | PdfPig, ModelContextProtocol.Core, ModelContextProtocol.AspNetCore, the five OpenTelemetry packages. Tests: xunit.v3 |
| BSD-3-Clause | Polly.Core |
| BSD-2-Clause | Markdig |
| MPL-2.0 | Deque.AxeCore.Commons, brought in by the browser test's accessibility check. Tests only, never shipped |

**Not verified:** the licences of the other transitive packages. They aren't listed in `Directory.Packages.props`, and haven't been read.

### Models run locally

Each Ollama model's licence was read from the licence layer that Ollama stores with the model.

| Model | Used for | Licence |
|---|---|---|
| `llama3.2:3b` | Chat on the `small` profile | Llama 3.2 Community License Agreement, with the Llama 3.2 Acceptable Use Policy. Both set conditions of their own, so read the full text before production use |
| `gemma4:26b` | Chat on the `local-gpu` profile | Apache License 2.0 |
| `nomic-embed-text` | Embeddings on both profiles | Apache License 2.0 |
| [`protectai/deberta-v3-base-prompt-injection-v2`](https://huggingface.co/protectai/deberta-v3-base-prompt-injection-v2), at revision `90c9989` | The guard's classifier | Apache License 2.0, from the model card at the pinned revision. The AppHost downloads only the model and tokenizer files, so no licence file is kept locally |

### Models in Azure

The demo profile deploys `gpt-5.4-nano` (version `2026-03-17`) and `text-embedding-3-small` (version `1`) as Global Standard deployments in Foundry ([variables](../infra/terraform/variables.tf), [Foundry module](../infra/terraform/modules/foundry/main.tf)). They come with no licence of their own. They are used as an Azure service, under Microsoft's terms.

Microsoft's [data, privacy and security page for Foundry Models sold by Azure](https://learn.microsoft.com/azure/foundry/responsible-ai/openai/data-privacy) says:
- the [Microsoft Products and Services Data Protection Addendum](https://aka.ms/DPA) governs data processing;
- use must follow the [code of conduct](https://learn.microsoft.com/legal/ai-code-of-conduct) and the other product terms that apply;
- prompts and completions are not available to the model's provider, and aren't used to train foundation models without permission;
- with a Global deployment, prompts and responses may be processed in any geography where the model is deployed, while data at rest stays in the resource's geography;
- abuse monitoring may store a sample of prompts and completions for human review, in the resource's geography, unless an approved change to abuse monitoring applies.

A production system has to check these against its own data residency and retention needs. The deployment type is set in the [Foundry module](../infra/terraform/modules/foundry/main.tf).

The other Azure services, including Azure SQL, Cosmos DB, AI Search, Storage, Key Vault, Content Safety, Document Intelligence, API Management, Container Apps and Azure Monitor, are also used under Microsoft's terms for online services, and are billed by Azure.

### Container images

| Image | Where | Licence |
|---|---|---|
| `mcr.microsoft.com/mssql/server`, at the tag Aspire's SQL Server package chooses | Locally only. Azure uses Azure SQL Database | Microsoft SQL Server licence terms, from the licence file in the image. The container runs the Developer edition ([decision 14](adr/0014-data-api-builder.md)), which Microsoft's [editions page](https://learn.microsoft.com/sql/sql-server/editions-and-components-of-sql-server-2022) says "is licensed for use as a development and test system, not as a production server" |
| `mcr.microsoft.com/cosmosdb/linux/azure-cosmos-emulator:vnext-EN20261123` | Locally only. Azure uses an Azure Cosmos DB account | **Not verified:** the image has no licence text at its top level, and the [emulator page](https://learn.microsoft.com/azure/cosmos-db/emulator-linux) names none. The page says to use the emulator only for development and testing, in a trusted environment. It doesn't enforce authentication, and it sends usage data to Microsoft unless `ENABLE_TELEMETRY` is false. The AppHost sets it to false ([`Memory.cs`](../src/AppHost/Memory.cs)), and a test checks that it stays ([`ChatModeTests`](../tests/DataTests/ChatModeTests.cs)) |
| `pgvector/pgvector:0.8.7-pg17` | Locally only. Azure uses Azure AI Search | pgvector: PostgreSQL License, from its [licence file](https://github.com/pgvector/pgvector/blob/master/LICENSE). **Not verified:** the licences of the PostgreSQL server and base operating system in the image |
| `ollama/ollama` | Locally only. Azure uses Foundry | MIT, from Ollama's [licence file](https://github.com/ollama/ollama/blob/main/LICENSE) |
| `mcr.microsoft.com/azure-databases/data-api-builder:2.1.7` | Locally, and in Azure as the base of the deployed image | MIT, from `LICENSE.txt` in the image |

### Infrastructure tools

| Tool | Licence |
|---|---|
| Terraform CLI, 1.17 | Business Source License 1.1, from its [licence file](https://github.com/hashicorp/terraform/blob/main/LICENSE). The additional use grant allows production use, except offering Terraform to third parties to compete with the licensor's paid versions |
| `hashicorp/azurerm` provider, 5.16.0 | Mozilla Public License 2.0, from its [licence file](https://github.com/hashicorp/terraform-provider-azurerm/blob/main/LICENSE) |
| `azure/azapi` provider, 2.14.0 | Mozilla Public License 2.0, from its [licence file](https://github.com/Azure/terraform-provider-azapi/blob/main/LICENSE) |

## What the MIT licence covers and what it doesn't

This repository is under the [MIT licence](../LICENSE). This section is not legal advice.

**What it covers.**
- The licence covers this repository's own code and documentation. It allows anyone to use, copy, modify, merge, publish, distribute, sublicense and sell copies, free of charge.
- The one condition is that the copyright notice and the permission notice are included in all copies, or substantial portions, of the software.
- The software is provided "as is", without warranty, and the authors are not liable for claims or damages arising from it.

**What it doesn't cover.**
- **Third-party components.** The packages, models, container images and tools listed above keep their own licences and terms. The MIT licence of this repository doesn't change them.
- **Azure.** Azure services, and the models deployed there, are used under Microsoft's terms, and Azure bills for them.
- **Patents and trademarks.** The MIT licence text grants no patent licence and no trademark rights.
- **Support or fitness for a purpose.** No warranty, support or maintenance comes with the code. Only the latest release gets security fixes ([SECURITY.md](../SECURITY.md)).
- **Legal duties of whoever runs it.** Data protection, records and sector rules that apply to a production system are the operator's responsibility.

## Open issues by area

| Issue | Area |
|---|---|
| [6](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/6): remove `OllamaToolNameHandler` once OllamaSharp sends tool names | Supply chain (upstream) |
| [10](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/10): the verifier returns the correct value and source for a rejected statement | Answer quality |
| [12](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/12): `dotnet test` sometimes stops on a handshake mismatch | Development (upstream) |
| [17](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/17): revisit another prompt-injection classifier | Content safety |
| [26](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/26): replay recorded model replies in CI | Answer quality |
| [36](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/36): the verifier misses derived figures and a rule applied to the wrong case | Answer quality |
| [37](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/37): a price for an unlisted hire length, and the 48-hour threshold | Answer quality |
| [38](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/38): harder set checks, version 2 | Answer quality |
| [55](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/55): move the state bootstrap into Terraform | Operations |
| [58](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/58): private endpoints, virtual network and private DNS | Network |
| [65](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/65): per-user row filtering | Identity and access |
| [66](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/66): subscriptions that aren't Visual Studio ones | Operations and cost |
| [70](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/70): what running more than one web app replica needs | Secrets and sign-in state, scale |
| [72](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/72): an answer can name a tool by its internal name | Answer quality |
| [77](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/77): a reversed "not found" reply, and a ticket's instruction in the multi-agent answer | Answer quality, content safety |
| [78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78): production readiness gaps with no issue yet | Every area. It tracks the ten gaps that have no issue of their own: secret rotation, Conditional Access, export and deletion of a user's data, document upload and automatic indexing, Purview, a second region, service level objectives, alert rules, an operating guide, and image signing |
