# Claims and evidence

Each row is a statement from the LinkedIn post. **Proven** means the linked code or test demonstrates it. **Planned** means it belongs to a later stage.

| Claim | Stage | Status | Evidence |
|---|---|---|---|
| Someone asks a question in a Blazor app | 1 | Proven | [Chat page](../src/Web/Components/Pages/Home.razor) |
| Someone asks a question in a Teams app | None | Not planned | |
| Entra ID signs them in | 5 | Planned | |
| API Management is the AI gateway for auth, quotas and token limits | 6 | Planned | |
| An orchestrator agent, built on Microsoft Agent Framework, works out a plan and hands the job to three specialists | 4 | Proven: locally. The plan is made before anything is read, and each specialist has only its own tools. Since version 0.5.1 it is chosen with `Chat:Mode`, because a single agent with a lookup rule matched it on this workload at fewer model calls ([decision 20](adr/0020-default-chat-path.md)). | [Workflow](../src/Application/Agents/AgentWorkflow.cs), [agents](../src/Application/Agents/AgentTeam.cs), [test](../tests/UnitTests/AgentChatUseCaseTests.cs), [decision 18](adr/0018-orchestrator-and-verifier.md) |
| The retriever searches Foundry IQ | 2, 4 | Planned: the search adapter is built, but not tested against Azure | [Azure AI Search adapter](../src/Infrastructure/Knowledge/AzureSearchKnowledgeSearch.cs) |
| A .NET pipeline chunks the documents and stores their embeddings | 2 | Proven: locally | [Indexing use case](../src/Application/Knowledge/IndexingUseCase.cs), [test](../tests/UnitTests/IndexingUseCaseTests.cs) |
| The data agent gets to Azure SQL through MCP tools and Data API builder, never directly | 3, 4 | Proven: locally, with SQL Server in a container. On the multi-agent path only the data agent has the tools. | [MCP server](../src/McpServer/DataTools.cs), [Data API builder client](../src/Infrastructure/BusinessData/DataApiBuilderClient.cs), [data agent](../src/Application/Agents/AgentTeam.cs), [test](../tests/DataTests/DataToolTests.cs) |
| The verifier checks that the answer is backed by its sources | 4 | Proven: locally. On `local-gpu` it caught 19 of 20 answers with a known error and rejected none of 10 good ones. On `small` it caught 15 of 20, below the 80% bar, and rejected 2. On the real sets in version 0.5.1, after the single agent with the lookup rule, it found no wrong answers, because there were none, and wrongly flagged 2 correct ones. It is another call to the same model, so it can be wrong. Chosen with `Chat:Mode` ([decision 20](adr/0020-default-chat-path.md)). | [Verifier](../src/Application/Agents/AnswerVerifier.cs), [verifier set](../tests/EvaluationTests/verifier-set.json), [evaluation](evaluation.md) |
| Conversation memory and checkpoints sit in Cosmos DB | 4 | Proven: locally and in CI, with the emulator. The Terraform is validated, not deployed. | [Adapters](../src/Infrastructure/Memory), [test](../tests/DataTests/CosmosMemoryTests.cs), [Terraform](../infra/terraform/modules/cosmos/main.tf), [decision 19](adr/0019-cosmos-db-memory.md) |
| Foundry Models write the answer | 1 | Planned: the client is built, but not tested against Azure | [Model registration](../src/Infrastructure/Models/ModelRegistration.cs) |
| Content Safety and evaluations watch over the answer | 5 | Planned | |
| Private endpoints | 6 | Planned | |
| Managed identity, so there are no secrets in code | 5 | Planned | |
| Key Vault | 5 | Planned | |
| Policy as code | 0 | Proven: validated in CI, not deployed | [Policy](../infra/policy/main.tf) |
| Tracing | 1 | Proven: locally | [Telemetry set-up](../src/ServiceDefaults/ServiceDefaultsExtensions.cs) |
| Token budgets | 4, 6 | Planned: at the gateway in stage 6. Each question on the multi-agent path has one already, and so does the chat history. | [Agent options](../src/Application/Agents/AgentOptions.cs) |
| Built with .NET 10 | 1 | Proven | [Build settings](../Directory.Build.props) |
| Built with ASP.NET Core | 1 | Proven | [Chat endpoint](../src/ApiService/ChatEndpoint.cs), [test](../tests/IntegrationTests/ChatTests.cs) |
| Built with Blazor | 1 | Proven | [Chat page](../src/Web/Components/Pages/Home.razor) |
| Built with Microsoft Agent Framework | 4 | Proven | [Agents](../src/Application/Agents/AgentTeam.cs), [workflow](../src/Application/Agents/AgentWorkflow.cs), [decision 17](adr/0017-agents-in-process.md) |
| Built with Microsoft.Extensions.AI | 1 | Proven | [Chat use case](../src/Application/ChatUseCase.cs), [test](../tests/UnitTests/ChatUseCaseTests.cs) |
| Built with the MCP C# SDK | 3 | Proven | [MCP server](../src/McpServer/Program.cs), [MCP client](../src/Infrastructure/BusinessData/McpDataTools.cs), [test](../tests/DataTests/McpServerTests.cs) |

## Beyond the post

| Claim | Stage | Status | Evidence |
|---|---|---|---|
| Prompts are versioned files, checked at start-up | 1 | Proven | [Prompts](../prompts), [test](../tests/UnitTests/PromptProviderTests.cs) |
| A model reply becomes a typed C# record, with a retry if it is invalid | 1 | Proven | [Summary use case](../src/Application/SummaryUseCase.cs), [test](../tests/UnitTests/SummaryUseCaseTests.cs) |
| Conversation history is trimmed to a token budget | 1 | Proven | [Token budget](../src/Application/TokenBudget.cs), [test](../tests/UnitTests/TokenBudgetTests.cs) |
| Traces show the prompt id and version, never the conversation | 1 | Proven | [Test](../tests/IntegrationTests/PromptTelemetryTests.cs) |
| Search combines meaning and keywords | 2 | Proven: locally | [Postgres search](../src/Infrastructure/Knowledge/PostgresKnowledgeSearch.cs), [fusion test](../tests/UnitTests/ReciprocalRankFusionTests.cs) |
| Only changed documents are indexed again, and deleted ones are removed | 2 | Proven | [Test](../tests/UnitTests/IndexingUseCaseTests.cs) |
| Tables are kept whole | 2 | Proven | [Test](../tests/UnitTests/StructuredChunkingTests.cs) |
| Answers come from the documents | 2 | Proven: locally | [Evaluation](evaluation.md) |
| The model chooses between the documents and the data, with a limit on tool rounds | 3 | Proven | [Chat use case](../src/Application/ChatUseCase.cs), [test](../tests/IntegrationTests/ChatTests.cs), [evaluation](evaluation.md) |
| The data tools are narrow and read-only, check their input and cap their results | 3 | Proven | [Use case](../src/Application/BusinessData/BusinessDataUseCase.cs), [test](../tests/UnitTests/BusinessDataUseCaseTests.cs) |
| Tool names and descriptions are versioned files | 3 | Proven | [Tool descriptions](../prompts/tools), [test](../tests/DataTests/McpServerTests.cs) |
| The MCP server, Data API builder and SQL Server can't be reached from another computer | 3 | Proven: locally and in CI. There is no authentication until stage 5. | [Test](../tests/DataTests/LocalOnlyTests.cs) |
| The database login can read the views and nothing else | 3 | Proven: locally and in CI | [Roles](../src/DatabaseMigrator/Scripts/0004-reader-role.sql), [test](../tests/DataTests/SecurityTests.cs) |
| An answer from the data shows the tool, its arguments and the rows it returned | 3 | Proven | [Tool calls](../src/Web/Components/ToolCalls.razor), [test](../tests/IntegrationTests/ChatTests.cs) |
| Tool results are sent as data, so instructions in a ticket are not followed | 3 | Proven: the rows stay inside a JSON string. Full defences arrive in stage 5. | [Test](../tests/UnitTests/ChatUseCaseTests.cs), [golden set](../tests/IntegrationTests/golden-set.json) |
| When the data is unavailable, document questions still work and the page says so | 3 | Proven | [Test](../tests/IntegrationTests/ChatTests.cs), [retry test](../tests/UnitTests/McpDataToolsTests.cs) |
| Tool arguments and results stay out of the traces | 3 | Proven: Data API builder's tracing is off, so the SQL query isn't traced. | [MCP test](../tests/DataTests/McpServerTests.cs), [Data API builder tests](../tests/DataTests/DataToolTests.cs) and [config check](../tests/DataTests/SecurityTests.cs), [model test](../tests/IntegrationTests/PromptTelemetryTests.cs) |
| Citations are quote-verified: code finds each quote in a source, and marks statements without one | 2 | Proven: locally. A matching quote doesn't prove the statement. | [Quote verifier](../src/Application/Citations/QuoteVerifier.cs), [test](../tests/UnitTests/QuoteVerifierTests.cs) |
| Retrieved text is sent as data, not as instructions | 2 | Proven | [Test](../tests/UnitTests/ChatUseCaseTests.cs) |
| Prompts are tested against a real model | 1 | Proven: locally, skipped in CI | [Golden set](../tests/IntegrationTests/golden-set.json), [test](../tests/IntegrationTests/GoldenSetTests.cs) |
