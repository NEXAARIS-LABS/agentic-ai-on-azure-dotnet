# Claims and evidence

Each row is a statement from the LinkedIn post. **Proven** means the linked code or test demonstrates it. **Planned** means it belongs to a later stage.

| Claim | Stage | Status | Evidence |
|---|---|---|---|
| Someone asks a question in a Blazor app | 1 | Proven | [Chat page](../src/Web/Components/Pages/Home.razor) |
| Someone asks a question in a Teams app | None | Not planned | |
| Entra ID signs them in | 5 | Planned | |
| API Management is the AI gateway for auth, quotas and token limits | 6 | Planned | |
| An orchestrator agent, built on Microsoft Agent Framework, works out a plan and hands the job to three specialists | 4 | Planned | |
| The retriever searches Foundry IQ | 2, 4 | Planned | |
| A .NET pipeline chunks the documents and stores their embeddings | 2 | Planned | |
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
| Token budgets | 6 | Planned | |
| Built with .NET 10 | 1 | Proven | [Build settings](../Directory.Build.props) |
| Built with ASP.NET Core | 1 | Proven | [Chat endpoint](../src/ApiService/ChatEndpoint.cs), [test](../tests/IntegrationTests/ChatTests.cs) |
| Built with Blazor | 1 | Proven | [Chat page](../src/Web/Components/Pages/Home.razor) |
| Built with Microsoft Agent Framework | 4 | Planned | |
| Built with Microsoft.Extensions.AI | 1 | Proven | [Chat use case](../src/Application/ChatUseCase.cs), [test](../tests/UnitTests/ChatUseCaseTests.cs) |
| Built with the MCP C# SDK | 3 | Planned | |
