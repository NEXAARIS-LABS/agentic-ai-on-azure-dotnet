# 21. Sign in with Entra ID, enforce roles in code, and give each service its own identity

**Status:** accepted. Version 0.6.0. December 2026.

## In short

A fresh clone signs in with two clearly labelled development users, so it still runs with one command and no tenant. Setting `Auth:Mode` to `Entra` switches every service to Entra ID. Users have one of two app roles, and the API decides from the role which tools are offered: a user who may not use the data tools is never offered them, and each data tool checks the role again before it runs. No prompt is involved. After the API, each service calls the next with its own identity and an app role only it holds, rather than passing the user's token on.

## Context

Up to version 0.5.1 anyone who could reach the page could use every tool, read any conversation whose session id they held, resume any run, and spend any number of tokens. Every service listened only on loopback, which kept other computers out but not other users.

The brief for stage 5 asks for:

- a fresh clone that still runs with one command and no tenant;
- Entra ID switched on by configuration;
- tokens required by the MCP server and Data API builder when it is on;
- two roles, enforced in code and configuration, never in a prompt;
- conversations and checkpoints owned by their user;
- a rate limit, a daily token budget and an audit record for every tool call.

The only cloud objects allowed are Entra app registrations in the owner's tenant, created by a script the owner runs.

## Decision

### Two ways to sign in, one way to check a token

- **`Development`, the default.** The web app offers two users, "Development user: documents and data" and "Development user: documents only", and a banner on every page says the sign-in is not for production. The web app signs a token for the chosen user with a key that Aspire generates for each run, as it does the SQL passwords. The tokens have the same claims as Entra ID's: `oid`, `name`, `roles` and `scp`. The services refuse to start in this mode outside the Development environment.
- **`Entra`.** The web app signs people in with Microsoft.Identity.Web, using OpenID Connect and the authorisation code flow, and gets a token for the API's `access_as_user` scope. It listens on `https://localhost:5301`, the redirect URI that the setup script registers. Its token cache is held in memory, so it is empty each time the web app starts: after a restart locally, and in Azure after the app scales to zero. The sign-in cookie outlives that, so the web app accepts the cookie only while the cache can still give a token for the API. Otherwise it sends the browser to sign in again, which Entra ID usually completes without asking. The web app runs as one replica, because a second would have a cache of its own.
- **The page shows the role the API grants.** With Entra ID the web app's own sign-in token doesn't carry the user roles, which are defined on the API's app registration. So the page asks the API, at `GET /account`, which role it grants, and shows that. Any signed-in caller may ask, and it doesn't count towards the rate limit. A user with neither role is told so, instead of seeing a bare 403.
- **The API and the MCP server check both kinds of token with the same JWT bearer code.** Only the issuer and the signing key differ. Version 2 tokens are asked for, so the audience is always the service's client id. The API uses ASP.NET Core's JWT bearer handler rather than Microsoft.Identity.Web, because it only checks tokens and the handler covers both modes.

### Roles, enforced in the API

| Role | Who holds it | What it allows |
|---|---|---|
| `Chat.DocumentsAndData` | Users, and one test client | The document search and the four data tools |
| `Chat.DocumentsOnly` | Users, and the other test client | The document search only |
| `Tools.Call` | The API only | Calling the MCP server |
| `Data.Read` | The MCP server only | Reading the four views through Data API builder |

- A token with neither chat role gets 403. So does a user's token without the `access_as_user` scope.
- `ChatUser` carries the user's id and their `ToolAccess`. `ChatUseCase` and `AgentChatUseCase` ask the MCP server for its tools only when the user may use them, so a documents-only user's question never reaches it. The model is not told about the data tools, and the reply carries a `data-not-permitted` notice.
- `RecordedTool`, which wraps every data tool, checks the role again before the call. A tool call that the model makes up is refused and recorded as refused.
- On the multi-agent path the data agent's steps are skipped with the detail "not permitted".
- An application's own token, which has roles but no scope, is refused unless `Auth:AllowApplicationCallers` is true. Only the real-token tests set it.

[`AccessTests`](../../tests/IntegrationTests/AccessTests.cs) checks that a documents-only user gets no data, including when the model is told to call `find_customer` and asks for the tool by name.

### Each service has its own identity

- **The MCP server** accepts only tokens for its own audience that carry `Tools.Call`. A request without one gets 401 with the protected resource metadata, as the MCP specification asks.
- **Data API builder** accepts only tokens for its audience that carry `Data.Read`, with Entra ID. Its four views allow the `Data.Read` role in place of `anonymous`.
- **The user's token is not passed on.** The MCP specification forbids passing a token through to another service. On-behalf-of would work, but every app registration would then need the user roles again, and the MCP server and Data API builder would make decisions that belong to the API. The user's role is decided once, in the API, where the model and its tools are.
- **Locally the identities are client secrets** on the app registrations, valid for 30 days and kept in user-secrets. **In Azure they are managed identities**, which Terraform declares. The API's and the MCP server's identities are given the app role of the service they call, and get tokens for it themselves. The web app signs users in, so its app registration needs a credential of its own: a federated credential that trusts the web app's identity ([decision 24](0024-secrets.md)).
- **In development, Data API builder stays anonymous.** It gets its signing keys only from an issuer's HTTPS metadata, which a local issuer can't give to a container cleanly. So in development it keeps its stage 4 set-up, listening only on loopback, which [a test](../../tests/DataTests/LocalOnlyTests.cs) checks. With Entra ID it uses [a second config file](../../src/AppHost/entra/dab-config.json), and [a test](../../tests/DataTests/ConfigurationTests.cs) checks that the two files differ only in their authentication and roles.

### Ownership, limits and the audit trail

- **Conversations and runs belong to their user.** Each turn in Cosmos DB carries the user's id and is read only with it. A run has an owner item, and resuming another user's run gives 404, as for a run that doesn't exist. See [decision 19](0019-cosmos-db-memory.md).
- **Rate limit:** 10 questions, resumes and summaries a minute per user. Until version 1.0.0 it was counted on each instance with ASP.NET Core's sliding window limiter; it is now counted in Cosmos DB across every instance ([decision 26](0026-limits-across-instances.md)).
- **Daily token budget:** 500,000 tokens per user per UTC day, kept in a Cosmos DB `usage` container partitioned by user, with one item per day added to with a patch. A question that would start once the budget is spent gets 429. One already going is allowed to finish, and is counted however it ends.
- **Audit:** every tool call writes a structured log record in the `AgenticAi.Audit` category, with the user's id, the tool, the time, the row or passage count, and whether it succeeded, failed or was refused. It holds no arguments, rows or text.

### The app registrations

[`infra/entra/setup.ps1`](../../infra/entra/setup.ps1) creates six app registrations from [a manifest](../../infra/entra/apps.json) that holds no ids: `web`, `api`, `mcp`, `dab` and two test clients, one with each chat role. It also creates their service principals, client secrets, the role assignments in the table above, and one for the person running it. It reads the only tenant it may change from `infra/entra/tenant.local.json`, which git ignores, and stops if the Azure CLI is signed in anywhere else. It writes the ids and secrets to the AppHost's user-secrets and prints none of them. [`teardown.ps1`](../../infra/entra/teardown.ps1) makes the same check and removes everything it made.

In Azure no service uses a client secret. After a deploy, `setup.ps1 -Azure` changes the same app registrations: it adds the web app's deployed redirect URIs, a federated credential that lets the web app's managed identity sign it in, and the `Tools.Call` and `Data.Read` roles for the API's and the MCP server's managed identities. It reads the address and the object ids from the Terraform state at run time. `teardown.ps1 -Azure` removes exactly those, and keeps the app registrations.

## Consequences

- A fresh clone still runs with one command and no tenant, and the development users show what each role sees.
- The role decision is in code, so no prompt injection can widen it. An injection can still misuse the tools a user is allowed.
- Two Data API builder configs must be kept in step. A test fails if they drift.
- The summary endpoint isn't counted towards the token budget, because its model call isn't metered. It is still refused once the budget is spent.
- Until version 1.0.0 the rate limit was per instance, so two instances allowed twice as many questions. [Decision 26](0026-limits-across-instances.md) closes that gap.
- The real-token tests use the two test clients' application tokens, because the brief allows no test users. The browser sign-in itself can only be checked by a person with a password.
