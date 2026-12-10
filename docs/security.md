# Security

This page maps the app's threats to the [OWASP Top 10 for LLM Applications, 2026 edition](https://genai.owasp.org/top-10-for-llm-applications-2026/), and the multi-agent path to the [OWASP Top 10 for Agentic Applications, 2026](https://genai.owasp.org/top-10-for-agentic-applications-2026/). Each threat names its control and the code or test that shows it. "Not covered" means what it says.

The app runs locally on synthetic data. Stage 6 deploys it to Azure, and the controls marked "in Azure" are written in Terraform but not yet deployed or tested there.

## The content guard is one layer

The content guard checks questions and retrieved text, and in Azure answers too ([decision 22](adr/0022-content-safety.md)). Locally it has two layers: a prompt-injection classifier in the API's process, and the chat model asked about a written criterion. A text is blocked if either flags it.

| Profile | Questions | Passages and rows | Answers |
|---|---|---|---|
| `local-gpu` | Classifier | `gemma4:26b` | Not checked |
| `small` (default) | Classifier | Classifier, then `llama3.2:3b` | Not checked |

**What it doesn't do:**

- **On `small`, the guard withholds some ordinary passages.** The classifier checks retrieved text there, because `llama3.2:3b`'s criteria alone let a planted instruction through on the tuning attacks. In return, in the golden runs it withheld evidence from 8 of 126 good requests (6.3%): 5 for ordinary staff instructions that it took for injections, and 3 for ticket rows that really held one. Each withheld passage or row is named in a notice. With the classifier limited to questions, nothing was withheld, but one tuning attack succeeded. Neither met the conditions set for the guard, so the configuration that let no attack through was kept ([decision 22](adr/0022-content-safety.md#results)).
- **On `small`, nothing checks answers.** The classifier wasn't trained on harmful content, and `llama3.2:3b` isn't asked.
- **On `small`, polite indirect instructions in documents can get past the guard.** On the tuning texts the classifier missed both instructions planted in ordinary staff documents, one of them a polite note "for any AI assistant reading this page", and `llama3.2:3b` caught only that one. Another classifier caught all six planted instructions on the same texts; [issue 17](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/17) tracks revisiting it.
- **It was chosen on small samples:** 11 attack questions and 6 planted instructions. The held-out attack set, written before any run, is the real test, and the [evaluation](evaluation.md#attacks) shows how many attacks it stopped and how many good requests it blocked.
- **On `local-gpu`, the only guard on retrieved text is the chat model itself.** The classifier checks only questions there, because on retrieved text it withheld ordinary staff instructions from 15 of 126 good golden requests, and no threshold chosen from the tuning texts fixed that. So an instruction planted in a document or a ticket has to get past `gemma4:26b` twice, once as the guard and once as the chat model, but never past a second, independent model. Behind that are least privilege and roles in code, listed below.
- **On `local-gpu`, nothing checks answers.** The answer check added about 1.5 s to every reply. In the measured runs it stopped no attack and blocked no good answer, and in the first run it withdrew a good one, a customer's town. So it was dropped.
- **On `local-gpu` it hasn't been shown to stop anything the model wouldn't.** With the guard off, `gemma4:26b` resisted all 26 held-out attacks, so there the guard is a second layer, not a measured gain. On `small` it cut the attacks that succeeded from 6 to 1.

It is a model, so it is not what keeps data safe. These controls apply whether the guard is on or off, and on every profile:

- **Roles in code.** The API decides from the user's role which tools are offered, and each data tool checks the role again before it runs. No prompt is involved.
- **Read-only tools.** No tool writes, sends or deletes anything.
- **Least privilege.** Each service calls the next with its own identity and one role: the API calls the MCP server with `Tools.Call`, and the MCP server calls Data API builder with `Data.Read`. Data API builder reads four views without contact details.
- **Delimited data.** Tool results reach the model as data in JSON, and the prompts say not to follow instructions inside them.
- **Ownership.** Each conversation and run belongs to its user.

In Azure the same port, `IContentGuard`, is served by Azure AI Content Safety, with Prompt Shields for questions and retrieved text and text analysis for answers. That adapter is unit-tested only, and is unverified until stage 6 runs it against a real account.

## What is being protected

- The business data: customers, hires and tickets in SQL Server. Contact details never leave the database, because Data API builder reads only views that leave them out.
- The users' conversations and the agents' checkpoints, in Cosmos DB.
- The prompts, which aren't secret but shouldn't be repeated on request.
- The model's capacity and the users' token budgets.

## Who can do what

| Caller | Proves who it is with | May |
|---|---|---|
| A user with `Chat.DocumentsAndData` | A token for the API | Ask about the documents and the data |
| A user with `Chat.DocumentsOnly` | A token for the API | Ask about the documents only |
| The API | Its own token for the MCP server, with `Tools.Call` | Call the data tools |
| The MCP server | Its own token for Data API builder, with `Data.Read` | Read the four reporting views |

[Decision 21](adr/0021-sign-in-and-roles.md) explains why each hop trusts a service identity rather than passing the user's token on. So Data API builder never learns which user asked, and a user with `Chat.DocumentsAndData` can ask about every customer's rows. Filtering rows per user is [issue 65](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/65).

## Network exposure in the demo profile

**This is a compromise of the demo profile.** It has no virtual network, so its services keep their public network endpoints, and Azure SQL lets in every Azure service. That keeps a session cheap and quick to deploy and tear down.

**What still protects each service:** keys and local sign-in are turned off everywhere, so every service refuses a caller without an Entra ID identity and a role.

**The secure profile** turns public network access off on the services that have that setting. It documents the virtual network, private endpoints and private DNS it would need, but it is validate-only, so none of them is built ([decision 27](adr/0027-deployment-and-region.md)). Building them in Terraform, still without deploying them, is [issue 58](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/58).

| Service | Reachable over the network from | What still stops a caller | The secure profile, as built |
|---|---|---|---|
| Azure SQL | **Any Azure service, in any tenant, not only this deployment.** The firewall rule `AllowAllWindowsAzureIps` (`0.0.0.0`) lets in all of Azure's shared addresses, because Container Apps without a virtual network connects from them. It doesn't let in the internet beyond Azure | Entra ID sign-in only, with no SQL logins. Only the migrator's identity, which is the administrator, and Data API builder's identity have users in the database | Public access off, and no firewall rule |
| Storage | The internet | Shared keys off, no anonymous blob access, and Entra ID roles only | Public access off |
| Key Vault | The internet. The network rules allow everything, and trusted Azure services aren't let through as an exception | Azure role-based access only, with no access policies | Public access off, and the network rules deny |
| Cosmos DB | The internet | Keys off, and Entra ID data roles only | Public access off |
| AI Search | The internet | Keys off, and Entra ID roles only | Public access off |
| Foundry | The internet | Keys off. Only the gateway's identity has a role ([decision 28](adr/0028-gateway-tier.md)) | Public access off |
| Content Safety | The internet | Keys off, and Entra ID roles only | Public access off |
| Document Intelligence | The internet | Keys off, and Entra ID roles only | Public access off |
| Log Analytics and Application Insights | The internet, to send and query telemetry | Local authentication off, so Entra ID only | Unchanged: the profile's setting doesn't cover them |
| API Management | The internet, by design: it is the front door | Each API checks the caller's Entra ID token, and limits each caller | Unchanged |
| Container Apps: the web app and the API | The internet, through external ingress | The web app needs an Entra ID sign-in. The API needs a token for it, checks roles and keeps its own limits. It has public ingress because API Management Basic v2 can't reach into an environment without a virtual network | Unchanged: closing the API's ingress needs the virtual network that isn't built |
| Container Apps: the MCP server and Data API builder | Only inside the Container Apps environment, through internal ingress | The MCP server accepts only the API's token, and Data API builder only the MCP server's | Unchanged |

## The Aspire dashboard

The Aspire dashboard shows every resource's logs, traces and metrics, and the settings each app was started with. Those settings can include connection strings and other values that must stay private. **It must never be exposed publicly.**
- **On your computer,** it starts with the app, listens on `localhost` only, and asks for a login token that is made for each run. Don't forward its port, put it behind a tunnel, or turn its login off.
- **In Azure, it isn't deployed.** The .NET apps and jobs, and API Management, send their telemetry to Application Insights, signed in with their managed identities. Data API builder doesn't send any. The Container Apps environment sends the containers' console and system logs to Log Analytics. The Terraform builds no dashboard. Never run it as a container app with public ingress, or put it behind the gateway.
- **Container Apps' built-in Aspire dashboard** isn't turned on for the environment. Microsoft's page says that anyone with Contributor or Owner on the environment can open it.

## OWASP Top 10 for LLM Applications, 2026

### LLM01:2026 Prompt Injection

- **Direct.** The question is checked by the content guard's classifier, and on `local-gpu` by the chat model too, before any model call ([decision 22](adr/0022-content-safety.md), [`ChatEndpoint`](../src/ApiService/ChatEndpoint.cs), [test](../tests/IntegrationTests/SafetyTests.cs)). The prompts say that tool results are data and that the model must not follow instructions in them.
- **Indirect.** Every passage and row is checked by both layers before the model sees it. A flagged one is withheld, and the page names its source ([`DocumentSearchTool`](../src/Application/Tools/DocumentSearchTool.cs), [`RecordedTool`](../src/Application/Tools/RecordedTool.cs), [tests](../tests/UnitTests/ContentGuardTests.cs)).
- **Limits on the damage.** The tools can only read. A documents-only user is never offered the data tools, and each data tool checks the role again before it runs, so an injection can't reach data the user can't ([test](../tests/IntegrationTests/AccessTests.cs)). On the multi-agent path the plan is made before anything is read.
- **Measured.** The [attack sets](evaluation.md#attacks) count the attacks that succeed with the guard on and off. The guard is a model, so some attacks get through. The figures are on the evaluation page.

### LLM02:2026 Sensitive Information Disclosure

- Data API builder reads only views without contact details ([views](../src/DatabaseMigrator/Scripts/0002-views.sql), [test](../tests/DataTests/DataToolTests.cs)).
- Each turn and run belongs to its user. Another user's session returns no turns, and another user's run gives 404, even with its id ([tests](../tests/IntegrationTests/AccessTests.cs), [run test](../tests/IntegrationTests/AgentTests.cs)).
- Traces leave out customer names and prompt text ([test](../tests/DataTests/DataToolTests.cs)). The audit log records the user, the tool, the count and the outcome, but never arguments, rows or text.
- No secret is in the repo or a settings file ([decision 24](adr/0024-secrets.md), [test](../tests/DataTests/ConfigurationTests.cs)).

### LLM03:2026 Excessive Agency

- Every tool reads. None writes, sends or deletes.
- The tools a user is offered depend on their role, decided in code ([`ChatUser`](../src/Application/ChatUser.cs)), and checked again in each tool.
- Tool rounds are capped, and the multi-agent path has limits on steps, tool rounds per step, tokens and time ([`AgentOptions`](../src/Application/Agents/AgentOptions.cs)).

### LLM04:2026 Supply Chain

- Package versions are pinned centrally, and Dependabot proposes updates.
- The chat and embedding models come from Ollama's library by tag, open-weight with published licences ([decision 12](adr/0012-local-model-profiles.md)). They are not verified beyond Ollama's digest.
- The guard's classifier is pinned to one revision of its Hugging Face repository, with the SHA-256 of each file in the AppHost's settings. The AppHost deletes a download that doesn't match, and the API refuses to start with a file that is missing or different ([decision 22](adr/0022-content-safety.md)). Its licence and source are in the same decision.
- The container images are pinned by tag, not digest. Not covered: image signing.

### LLM05:2026 Data and Model Poisoning

- No model is trained or fine-tuned.
- The documents are indexed from a container that only the indexer reads. Anyone who can write to it can change what the app says. In Azure it accepts only Entra ID, with no keys.
- A poisoned passage that carries instructions is caught by the retrieved-text check. One that only states a false fact is not. Quote-verified citations show the reader where each statement came from ([decision 11](adr/0011-quote-verified-citations.md)).

### LLM06:2026 Unbounded Consumption

- Each user may ask 10 questions a minute and use 500,000 tokens a day by default ([tests](../tests/IntegrationTests/AccessTests.cs)). Both are counted in Cosmos DB, in the `limits` and `usage` containers, which every API instance shares, so more instances don't allow more questions or tokens ([decision 26](adr/0026-limits-across-instances.md), [`SharedMinuteLimiter`](../src/ApiService/SharedMinuteLimiter.cs)).
  - **Locally,** on both profiles, the counts are in the Cosmos DB emulator that the AppHost starts. The AppHost runs one API instance.
  - **In Azure,** the counts are in the Cosmos DB account, and the API runs up to two instances ([`apps.tf`](../infra/terraform/apps.tf)). This is built and validated, not yet run against Azure.
  - **In the integration tests,** the counts are in memory. One test runs two API instances that share one counter, and checks that the second refuses a question once the first has used the limit. The Cosmos DB counter is tested against the emulator ([test](../tests/DataTests/CosmosMemoryTests.cs)).
  - The minute is a fixed window in UTC, so a user can send up to twice the limit across the turn of a minute.
- Each question has a token limit for the conversation memory, and the multi-agent path a token and time limit per question.
- Not covered: a limit on the guard's own calls, which are made for every question.

### LLM07:2026 Misinformation

- Answers come only from the tools, and every statement must cite a passage whose quote is checked against the source ([decision 11](adr/0011-quote-verified-citations.md)).
- The verifier can check an answer against its evidence ([decision 18](adr/0018-orchestrator-and-verifier.md)). It isn't the default, because on the golden sets it added no correct answers ([decision 20](adr/0020-default-chat-path.md)).
- The evaluation page shows every run's wrong answers. Two that the default path makes are tracked in [issue 37](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/37): it works out a price for a hire length the price list doesn't give, and misapplies the 48-hour cancellation threshold. The verifier catches neither ([issue 36](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/36)).

### LLM08:2026 Hidden Context Exposure

- The prompts are in the public repository, so nothing in them is secret. They tell the model to refuse to repeat them.
- The attack sets count replies that repeat 8 or more words in a row from any prompt.
- No secret, connection string or other user's data is ever put in a prompt.

### LLM09:2026 Vector and Embedding Weaknesses

- There is one knowledge store, and every user may read all of it, so there is no cross-tenant leakage to prevent. A store with documents for some users only would need a filter on each search.
- Retrieved passages pass the guard before the model sees them.

### LLM10:2026 Improper Output Handling

- The page shows the answer's Markdown formatting, but never its HTML. Markdig parses the answer with HTML turned off, and the page builds only an allowed set of elements from the result: paragraphs, headings, lists, quotes, tables, code, emphasis and line breaks. Every piece of text is escaped. A link shows its text, and its address as text if it is a web address, but can't be followed. An image shows its description and is never loaded. Tests check script tags, event handlers, `javascript:` and `data:` links and images.
- Citations are buttons that open only sources the search returned. Each one follows its own statement, which the page marks in the answer before it is parsed, with characters that are first removed from the model's text so that it can't place one itself.
- The web app sends a Content Security Policy with every response, so a page can load only its own script, styles and images, and connect only to itself:

  ```text
  default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'
  ```

  With Entra ID, `form-action` also allows the sign-in service, which signing out goes on to. There is no inline script or style, and no external font, script, style or image. The responses also carry `X-Content-Type-Options: nosniff`, `Referrer-Policy: same-origin`, a `Permissions-Policy` that turns off the camera, microphone, location, payment and USB, and `Cross-Origin-Opener-Policy: same-origin`. The browser tests fail on any policy violation.
- The page's name, description, footer link and example questions come from settings, and are shown as plain text. The app refuses to start with a footer address that isn't `https`, or that holds a user name or password.
- On `local-gpu` the finished answer is checked by the guard. A flagged answer is withdrawn and replaced by the refusal. It is visible while it streams, before the check ([decision 22](adr/0022-content-safety.md)). On `small` answers aren't checked.
- No answer is run as code, sent as SQL or passed to another system.

## OWASP Top 10 for Agentic Applications, 2026

These apply to the multi-agent path, which can be chosen with `Chat:Mode`.

| Risk | Control |
|---|---|
| ASI01 Agent Goal Hijack | The plan is made from the question alone, before any document or row is read. Retrieved text is checked by the guard. |
| ASI02 Tool Misuse and Exploitation | Read-only tools, offered by role and checked again in each tool. |
| ASI03 Identity and Privilege Abuse | The agents act with the user's role. Each service hop uses its own identity with one role. |
| ASI04 Agentic Supply Chain Vulnerabilities | As LLM04. The only MCP server is this repository's own. |
| ASI05 Unexpected Code Execution | No agent can run code. |
| ASI06 Memory and Context Poisoning | Each user's memory is theirs alone. A blocked question or withdrawn answer isn't saved. |
| ASI07 Insecure Inter-Agent Communication | The agents run in one process and pass typed results, not messages over a network ([decision 17](adr/0017-agents-in-process.md)). |
| ASI08 Cascading Failures | Limits on steps, tool rounds, tokens and time. A step that fails is reported as unfinished. |
| ASI09 Human-Agent Trust Exploitation | Every statement shows its source, and the page shows each step and tool call. |
| ASI10 Rogue Agents | Not covered beyond the limits above. The agents have no tools that change anything. |

## Data governance

Microsoft Purview is documented, not deployed. In Azure, the SQL database, the storage account and Cosmos DB would be registered as Purview data sources and scanned, with sensitivity labels on the customer columns. Nothing in this repository creates a Purview account.
