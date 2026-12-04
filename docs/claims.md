# Claims and evidence

Each row is a statement from the LinkedIn post. **Proven** means the linked code or test demonstrates it. **Planned** means it belongs to a later stage.

| Claim | Stage | Status | Evidence |
|---|---|---|---|
| Someone asks a question in a Blazor app | 1 | Proven | [Chat page](../src/Web/Components/Pages/Home.razor) |
| Someone asks a question in a Teams app | None | Not planned | |
| Entra ID signs them in | 5 | Planned | |
| API Management is the AI gateway for auth, quotas and token limits | 6 | Planned | |
| An orchestrator agent, built on Microsoft Agent Framework, works out a plan and hands the job to three specialists | 4 | Planned | |
| The retriever searches Foundry IQ | 2, 4 | Planned: the search adapter is built, but not tested against Azure | [Azure AI Search adapter](../src/Infrastructure/Knowledge/AzureSearchKnowledgeSearch.cs) |
| A .NET pipeline chunks the documents and stores their embeddings | 2 | Proven: locally | [Indexing use case](../src/Application/Knowledge/IndexingUseCase.cs), [test](../tests/UnitTests/IndexingUseCaseTests.cs) |
| The data agent gets to Azure SQL through MCP tools and Data API builder, never directly | 3, 4 | Planned | |
| The verifier checks that the answer is backed by its sources | 4 | Planned | |
| Conversation memory and checkpoints sit in Cosmos DB | 4 | Planned | |
| Foundry Models write the answer | 1 | Planned: the client is built, but not tested against Azure | [Model registration](../src/Infrastructure/Models/ModelRegistration.cs) |
| Content Safety and evaluations watch over the answer | 5 | Planned | |
| Private endpoints | 6 | Planned | |
| Managed identity, so there are no secrets in code | 5 | Planned | |
| Key Vault | 5 | Planned | |
| Policy as code | 0 | Proven: validated in CI, not deployed | [Policy](../infra/policy/main.tf) |
| Tracing | 1 | Proven: locally | [Telemetry set-up](../src/ServiceDefaults/ServiceDefaultsExtensions.cs) |
| Token budgets | 6 | Planned: at the gateway. Chat history already has one. | |
| Built with .NET 10 | 1 | Proven | [Build settings](../Directory.Build.props) |
| Built with ASP.NET Core | 1 | Proven | [Chat endpoint](../src/ApiService/ChatEndpoint.cs), [test](../tests/IntegrationTests/ChatTests.cs) |
| Built with Blazor | 1 | Proven | [Chat page](../src/Web/Components/Pages/Home.razor) |
| Built with Microsoft Agent Framework | 4 | Planned | |
| Built with Microsoft.Extensions.AI | 1 | Proven | [Chat use case](../src/Application/ChatUseCase.cs), [test](../tests/UnitTests/ChatUseCaseTests.cs) |
| Built with the MCP C# SDK | 3 | Planned | |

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
| Citations are quote-verified: code finds each quote in a source, and marks statements without one | 2 | Proven: locally. A matching quote doesn't prove the statement. | [Quote verifier](../src/Application/Citations/QuoteVerifier.cs), [test](../tests/UnitTests/QuoteVerifierTests.cs) |
| Retrieved text is sent as data, not as instructions | 2 | Proven | [Test](../tests/UnitTests/ChatUseCaseTests.cs) |
| Prompts are tested against a real model | 1 | Proven: locally, skipped in CI | [Golden set](../tests/IntegrationTests/golden-set.json), [test](../tests/IntegrationTests/GoldenSetTests.cs) |
