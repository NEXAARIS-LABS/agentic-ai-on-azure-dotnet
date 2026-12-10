# Patterns

Only patterns that exist in the code are listed here.

| Pattern | Why it is used | Code |
|---|---|---|
| Clean Architecture | Business rules stay independent of models, databases and web frameworks. | [Dependency tests](../tests/ArchitectureTests/DependencyRuleTests.cs) |
| Application host | One command starts every service with its connections configured. | [AppHost](../src/AppHost/AppHost.cs) |
| Shared service defaults | Every service gets the same telemetry, health checks and service discovery. Telemetry goes to the Aspire dashboard locally, and to Application Insights as well when its connection string is set. | [Service defaults](../src/ServiceDefaults/ServiceDefaultsExtensions.cs) |
| Health endpoint monitoring | Aspire can tell when a service is ready for traffic. In Azure the endpoints are on a port of their own, which Container Apps' probes call and its ingress never forwards to. | [Service defaults](../src/ServiceDefaults/ServiceDefaultsExtensions.cs), [test](../tests/IntegrationTests/HealthPortTests.cs) |
| Ports and adapters | The use cases work with any model provider, document store and search service. | [Ports](../src/Application/Knowledge/Chunks.cs), [adapters](../src/Infrastructure/Knowledge) |
| Decorator | Timeouts and retries work the same way for every provider. | [Resilient client](../src/Infrastructure/Models/ResilientChatClient.cs) |
| Retry with backoff | A brief model failure doesn't reach the user. | [Resilient client](../src/Infrastructure/Models/ResilientChatClient.cs) |
| Options | Settings are typed, and invalid ones stop the app at start-up. | [Model options](../src/Application/ModelOptions.cs) |
| Prompts as versioned files | A prompt can be reviewed, traced and changed without touching the code. | [Prompts](../prompts), [provider](../src/Infrastructure/Prompts/PromptProvider.cs) |
| Structured output with validation | The rest of the app gets a typed record, not free text. | [Summary use case](../src/Application/SummaryUseCase.cs) |
| Retrieval-augmented generation | The model answers from the documents, not from its training. | [Chat use case](../src/Application/ChatUseCase.cs) |
| Reciprocal rank fusion | A passage that both searches like comes first. | [Fusion](../src/Application/Knowledge/ReciprocalRankFusion.cs) |
| Checked by code, not by the model | The model gives a quote, and code decides which source it came from. | [Quote verifier](../src/Application/Citations/QuoteVerifier.cs) |
| Model profiles | One setting changes the models, so the app suits both a laptop and a graphics card. | [AppHost settings](../src/AppHost/appsettings.json) |
| Strategy | How documents are split can change without touching the rest of the pipeline. | [Chunking](../src/Application/Knowledge/StructuredChunking.cs) |
| Idempotent pipeline | It can run again at any time, and only does the work that is needed. | [Indexing use case](../src/Application/Knowledge/IndexingUseCase.cs) |
| Data in the user message | Retrieved text can't break out of its place and become an instruction. | [Chat use case](../src/Application/ChatUseCase.cs) |
| Sliding window | Long conversations stay within the model's limit. | [Token budget](../src/Application/TokenBudget.cs) |
| Model Context Protocol | Tools are offered by a separate service, so any MCP client can use them. | [MCP server](../src/McpServer/DataTools.cs) |
| Function calling with a round limit | The model chooses the tools, and has to answer after a few rounds. | [Model registration](../src/Infrastructure/Models/ModelRegistration.cs) |
| Least privilege | Each step can do less than the one before: the login reads views, Data API builder offers them read-only, and the tools ask four questions. | [Roles](../src/DatabaseMigrator/Scripts/0004-reader-role.sql), [configuration](../src/AppHost/dab-config.json) |
| Database migrations | Versioned scripts create and seed the database the same way every time. | [Scripts](../src/DatabaseMigrator/Scripts) |
| Graceful degradation | If the data tools are down, document questions still work. After a failed connection, the chat goes without the data tools for 30 seconds, so only one question waits for the 10 second timeout. | [MCP client](../src/Infrastructure/BusinessData/McpDataTools.cs) |
| Golden set | A prompt change that breaks known behaviour is noticed. | [Golden set](../tests/IntegrationTests/golden-set.json) |
| Orchestrator–worker | The orchestrator plans which specialists to use and in what order, and each specialist does one kind of work. The plan is made before any document or row is read, so nothing in them can change it. | [Workflow](../src/Application/Agents/AgentWorkflow.cs), [decision 18](adr/0018-orchestrator-and-verifier.md) |
| Maker–checker | One agent writes the answer and another checks it. A rejected answer is written once more, then shown flagged. | [Verifier](../src/Application/Agents/AnswerVerifier.cs), [workflow](../src/Application/Agents/AgentWorkflow.cs) |
| Least privilege for each agent | The retriever can only search, the data agent can only call the read-only data tools, and the orchestrator and verifier have no tools. | [Agents](../src/Application/Agents/AgentTeam.cs), [test](../tests/UnitTests/AgentChatUseCaseTests.cs) |
| Data, not prose, across handoffs | Only tool results pass from one agent to the next, as JSON. What a specialist writes is dropped. | [Agents](../src/Application/Agents/AgentTeam.cs), [test](../tests/UnitTests/AgentChatUseCaseTests.cs) |
| Checkpoint and resume | The workflow saves its state after each step, so a run that stops carries on without repeating finished steps. | [Checkpoint store](../src/Infrastructure/Memory/CosmosRunStore.cs), [test](../tests/DataTests/CosmosMemoryTests.cs) |
| Budgets and timeouts | Steps, tool rounds, tokens and time are capped, and the answer is still written when a limit is reached. | [Agent options](../src/Application/Agents/AgentOptions.cs), [workflow](../src/Application/Agents/AgentWorkflow.cs) |
| Time-to-live | Conversations and checkpoints delete themselves, so nothing is kept longer than it is needed. | [Containers](../src/AppHost/Memory.cs), [decision 19](adr/0019-cosmos-db-memory.md) |
| Evaluation gate | Each pull request that changes prompts or code asks four sets and the page's example questions on a GitHub-hosted runner, with the image and models pinned by digest. It fails if the answers get worse than a saved baseline, or if any example is answered wrongly. | [Workflow](../.github/workflows/evaluation-gate.yml), [decision 23](adr/0023-evaluation-gate.md) |
| Baseline kept for comparison | The single agent stays selectable, so the multi-agent path is always measured against it. | [Evaluation](evaluation.md) |
| Role-based access, enforced in code | A user's role decides which tools are offered, and each data tool checks it again, so a tool call that the model makes up is refused too. | [Roles](../src/Identity/Roles.cs), [test](../tests/UnitTests/AccessControlTests.cs) |
| A service identity for each hop | The API calls the MCP server, and the MCP server calls Data API builder, each with its own token for its own audience, so the user's token never travels further than the API. | [Service tokens](../src/Identity/ServiceTokens.cs), [test](../tests/DataTests/EntraDataChainTests.cs) |
| Defence in depth | A content guard checks questions and retrieved text, but the controls that don't depend on a model, roles in code, read-only tools and least privilege, apply whatever the guard decides. | [Guard](../src/Application/Safety/LayeredGuard.cs), [security](security.md) |
| Fail closed | If the content guard fails, the question is blocked rather than let through. | [Guard](../src/Application/Safety/ContentGuard.cs), [test](../tests/UnitTests/ContentGuardTests.cs) |
| Rate limiting and quotas | Each user has a limit of questions a minute and a daily token budget, which limit what one user can spend. They aren't a hard cap: tokens are counted when a reply ends, so replies already running can go over the budget; the content guard's checks, the quote check and summaries aren't counted; and the per-minute limit is a fixed window, each minute in UTC. Both are counted across every instance. | [Usage limits](../src/ApiService/UsageLimits.cs), [test](../tests/IntegrationTests/AccessTests.cs) |
| Audit trail | Each tool call is recorded with the user, the tool, the count and the outcome, and never its content. | [Audit](../src/Application/Tools/Audit.cs), [log](../src/Infrastructure/Audit/LoggingAuditLog.cs) |
| Lease | While its lease is held, no other API instance can resume a run, and a lease left by a stopped instance expires. If renewing fails, the lease expires but the first instance's work isn't stopped. | [Lease](../src/Infrastructure/Memory/CosmosRunLeases.cs), [test](../tests/DataTests/CosmosMemoryTests.cs) |
| Ownership checks | Conversations and runs are read only by the user who started them. Another user never sees their turns, and resuming another user's run gets the same 404 as an unknown run. | [Memory tests](../tests/DataTests/CosmosMemoryTests.cs), [agent test](../tests/IntegrationTests/AgentTests.cs) |
| External configuration store | Secrets come from user-secrets locally and from Key Vault in Azure, never from a file in the repository. | [Key Vault secrets](../src/Identity/KeyVaultSecrets.cs), [test](../tests/DataTests/ConfigurationTests.cs) |
| Policy as code | Azure rules are reviewed and versioned like any other code. | [Policy](../infra/policy/main.tf) |
