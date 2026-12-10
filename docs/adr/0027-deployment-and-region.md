# 27. Deploy to Container Apps in UK South, with Global Standard models

**Status:** accepted. Version 1.0.0. December 2026.

## In short

The demo profile runs the apps on a consumption-only Container Apps environment, from images in GitHub Container Registry. Everything is in UK South. The two models are Global Standard deployments on a Foundry resource in UK South, so Microsoft may process a prompt in any of its regions. That is the one exception to keeping data in the UK, and it is narrow: the sample data is synthetic.

## Context

Stage 6 deploys the app for single sessions: deploy, test, capture, tear down. It must cost next to nothing between sessions, and stay inside the UK regions the policy allows.

Microsoft's region table for Foundry lists `gpt-5.4-nano` and `text-embedding-3-small` as Global Standard in UK South. UK West has no Global Standard column for them. Regional Standard deployments in the UK aren't offered for the GPT-5 family, and the data zones are the US, the EU and Asia Pacific: there is no UK data zone.

## Decision

- **UK South for everything**, including the Foundry resource, so the location policy needs no exception.
- **Global Standard for both models.** The Foundry resource and its data at rest stay in UK South. A prompt and its reply may be processed in any Azure region. The README says so, and says that the documents, customers, orders and tickets are synthetic and that real personal data shouldn't be sent.
- **Low quotas.** The chat model has 100,000 tokens a minute and the embedding model 50,000. The Terraform refuses more than 200,000.
- **Container Apps, consumption only.** No fee for the environment. Every app scales to zero. Container Apps has a monthly free grant, which a session stays inside.
- **Ingress.** The web app and the API have external ingress: the web app for people, and the API because API Management Basic v2 can't reach into an environment without a virtual network ([decision 28](0028-gateway-tier.md)). The web app calls the API through the gateway's chat API, like any other caller. The API still needs a user's token and keeps its own limits. The MCP server and Data API builder have internal ingress only. Health checks answer on a second port, which ingress never exposes.
- **Images in GitHub Container Registry**, built by a workflow run by hand and tagged with the commit. No registry to pay for. The packages are public, as the code is, so Container Apps pulls them without a credential.
- **Entra ID everywhere.** Each app has its own user-assigned managed identity and only the roles it needs. Key-based access is off on every service, Application Insights and Log Analytics included. The migrator's identity is the SQL server's Entra administrator, and creates Data API builder's database user ([decision 15](0015-free-azure-sql.md)).
- **SQL from Container Apps.** Without a virtual network, Container Apps connects from Azure's shared addresses, so the demo profile has the one firewall rule that admits Azure services. Entra ID is still required. The secure profile, with no public access, has no rule.
- **The secure profile stays validate-only.** The virtual network, private endpoints and private DNS are documented, not built.

## Consequences

- Between sessions, nothing exists, so nothing costs. A session's cost is API Management by the hour, the model tokens and Content Safety's checks.
- Prompts may leave the UK. That is acceptable for synthetic data, not for real personal data.
- The API can be reached from the internet, with a token. The web app and the evaluation go through the gateway, but a caller with a token could skip it; the API's own limits apply to every call.
- Data API builder can't start until the migrator has created its database user and the views. Every app scales to zero, so a replica that starts before the migrator has run fails, and the next one, started by the first data question after it, succeeds. A session runs the migrator before any data question.
- The web app has one replica at most. Users' tokens for the API are cached in its memory, and its data-protection keys, which protect the sign-in cookie, are kept only inside its container: ASP.NET Core writes them to the container's home folder when it can, and otherwise holds them in memory. Both are lost when the replica stops. The page also keeps a live connection to the replica for each person who has it open. So when the web app scales to zero, restarts or gets a new revision, open conversations end: an open page shows "The connection to the server was lost. Trying to reconnect…", then reloads itself or offers "Reload the page". The reload goes through sign-in again, which Entra ID usually completes without asking, to an empty chat: the answers that were on the page aren't shown again. A persisted key ring would keep the cookie but not the cached tokens, so with one replica it would change nothing a person sees. It becomes necessary with more than one replica, with a shared token cache and sticky sessions: [issue 70](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/70). An architecture test fails if the limit is raised without them.
- A first run needs one manual step: making the packages public in GitHub.
