# 27. Deploy to Container Apps in one region, with Global Standard models

**Status:** accepted. Version 1.0.0, December 2026. Updated in version 1.1.0, December 2026: the region is the reader's setting, UK South by default.

## In short

The demo profile runs the apps on a consumption-only Container Apps environment, from images in GitHub Container Registry. Everything is in one region, set by the reader and UK South by default, and data at rest stays in it. The two models are Global Standard deployments on a Foundry resource in that region, so Microsoft may process a prompt in any of its regions. That is the one exception to keeping data in the chosen region, and it is narrow: the sample data is synthetic.

## Context

Stage 6 deploys the app for single sessions: deploy, test, capture, tear down. It must cost next to nothing between sessions, and keep its data in one region.

Version 1.0.0 fixed that region to UK South and allowed UK South and UK West by policy. In the first session, Azure refused the SQL server there with `ProvisioningDisabled: Subscriptions are restricted from provisioning in this region`. The restriction is on the subscription, not the deployment, and the SQL capabilities API showed it: UK South, UK West, North Europe and West Europe restricted for that subscription, Sweden Central available ([Running on Azure](../azure-run.md#why-the-sql-server-was-refused)). Which regions are open differs between subscriptions and can change, so no fixed region works for every reader.

Microsoft's region table for Foundry lists `gpt-5.4-nano` and `text-embedding-3-small` as Global Standard in UK South. UK West has no Global Standard column for them. Regional Standard deployments in the UK aren't offered for the GPT-5 family, and the data zones are the US, the EU and Asia Pacific: there is no UK data zone.

## Decision

- **One region for everything**, including the Foundry resource. It is `location` in the git-ignored `infra/entra/tenant.local.json`, `uksouth` if it names none. It is set in that one place: the scripts hand it to Terraform, build the names from it and check it, and stop if the workload is already deployed elsewhere.
- **The policy follows it.** The location policy allows only the region of the workload's resource group, so it needs no list and no exception.
- **Checked before anything is created.** The preflight reads `Microsoft.Sql/locations/<region>/capabilities` and passes only `Available`; otherwise it prints Azure's reason and names regions, from a short list, where the server can be created. It also checks the resource types, the AI services SKUs, both models and that the longest name fits.
- **Global Standard for both models.** The Foundry resource and its data at rest stay in the chosen region. A prompt and its reply may be processed in any Azure region. The README says so, and says that the documents, customers, orders and tickets are synthetic and that real personal data shouldn't be sent.
- **Low quotas.** The chat model has 100,000 tokens a minute and the embedding model 50,000. The Terraform refuses more than 200,000.
- **Container Apps, consumption only.** No fee for the environment. Every app scales to zero. Container Apps has a monthly free grant, which a session stays inside.
- **Ingress.** The web app and the API have external ingress: the web app for people, and the API because API Management Basic v2 can't reach into an environment without a virtual network ([decision 28](0028-gateway-tier.md)). The web app calls the API through the gateway's chat API, like any other caller. The API still needs a user's token and keeps its own limits. The MCP server and Data API builder have internal ingress only. Health checks answer on a second port, which ingress never exposes.
- **Images in GitHub Container Registry**, built by a workflow run by hand and tagged with the commit. No registry to pay for. The packages are public, as the code is, so Container Apps pulls them without a credential.
- **Entra ID everywhere.** Each app has its own user-assigned managed identity and only the roles it needs. Key-based access is off on every service, Application Insights and Log Analytics included. The migrator's identity is the SQL server's Entra administrator, and creates Data API builder's database user ([decision 15](0015-free-azure-sql.md)).
- **SQL from Container Apps.** Without a virtual network, Container Apps connects from Azure's shared addresses, so the demo profile has the one firewall rule that admits Azure services. Entra ID is still required. The secure profile, with no public access, has no rule.
- **The secure profile stays validate-only.** The virtual network, private endpoints and private DNS are documented, not built.

## Consequences

- Between sessions, nothing exists, so nothing costs. A session's cost is API Management by the hour, the model tokens and Content Safety's checks.
- Prompts may leave the chosen region, and the UK. That is acceptable for synthetic data, not for real personal data.
- A reader whose subscription is restricted in UK South changes one line and deploys elsewhere. Data at rest is then in that region, not the UK, which matters to a reader whose data must stay in the UK.
- Prices differ between regions. API Management Basic v2 was £0.157 an hour in UK South and £0.206 in Sweden Central when read on 31 December 2026, so the scripts read the price for the chosen region from Azure's public price list.
- The names include the region. Cosmos DB account names allow 44 characters, which rules out a region whose name is longer than 13 characters; the naming module and the preflight refuse it. The limits of a Container Apps environment's name and an AI Search service's name in a longer region have not been checked.
- A redeploy in another region leaves the old region's Key Vault soft-deleted until its retention ends.
- The API can be reached from the internet, with a token. The web app and the evaluation go through the gateway, but a caller with a token could skip it; the API's own limits apply to every call.
- Data API builder can't start until the migrator has created its database user and the views. Every app scales to zero, so a replica that starts before the migrator has run fails, and the next one, started by the first data question after it, succeeds. A session runs the migrator before any data question.
- The web app has one replica at most. Users' tokens for the API are cached in its memory, and its data-protection keys, which protect the sign-in cookie, are kept only inside its container: ASP.NET Core writes them to the container's home folder when it can, and otherwise holds them in memory. Both are lost when the replica stops. The page also keeps a live connection to the replica for each person who has it open. So when the web app scales to zero, restarts or gets a new revision, open conversations end: an open page shows "The connection to the server was lost. Trying to reconnect…", then reloads itself or offers "Reload the page". The reload goes through sign-in again, which Entra ID usually completes without asking, to an empty chat: the answers that were on the page aren't shown again. A persisted key ring would keep the cookie but not the cached tokens, so with one replica it would change nothing a person sees. It becomes necessary with more than one replica, with a shared token cache and sticky sessions: [issue 70](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/70). An architecture test fails if the limit is raised without them.
- A first run needs one manual step: making the packages public in GitHub.
