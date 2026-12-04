# Patterns

Only patterns that exist in the code are listed here.

| Pattern | Why it is used | Code |
|---|---|---|
| Clean Architecture | Business rules stay independent of models, databases and web frameworks. | [Dependency tests](../tests/ArchitectureTests/DependencyRuleTests.cs) |
| Application host | One command starts every service with its connections configured. | [AppHost](../src/AppHost/AppHost.cs) |
| Shared service defaults | Every service gets the same telemetry, health checks and service discovery. | [Service defaults](../src/ServiceDefaults/ServiceDefaultsExtensions.cs) |
| Health endpoint monitoring | Aspire can tell when a service is ready for traffic. | [Service defaults](../src/ServiceDefaults/ServiceDefaultsExtensions.cs) |
| Ports and adapters | The chat use case works with any model provider behind `IChatClient`. | [Use case](../src/Application/ChatUseCase.cs), [adapters](../src/Infrastructure/Models/ModelRegistration.cs) |
| Decorator | Timeouts and retries work the same way for every provider. | [Resilient client](../src/Infrastructure/Models/ResilientChatClient.cs) |
| Retry with backoff | A brief model failure doesn't reach the user. | [Resilient client](../src/Infrastructure/Models/ResilientChatClient.cs) |
| Options | Settings are typed, and invalid ones stop the app at start-up. | [Model options](../src/Application/ModelOptions.cs) |
| Prompts as versioned files | A prompt can be reviewed, traced and changed without touching the code. | [Prompts](../prompts), [provider](../src/Infrastructure/Prompts/PromptProvider.cs) |
| Structured output with validation | The rest of the app gets a typed record, not free text. | [Summary use case](../src/Application/SummaryUseCase.cs) |
| Sliding window | Long conversations stay within the model's limit. | [Token budget](../src/Application/TokenBudget.cs) |
| Golden set | A prompt change that breaks known behaviour is noticed. | [Golden set](../tests/IntegrationTests/golden-set.json) |
| Policy as code | Azure rules are reviewed and versioned like any other code. | [Policy](../infra/policy/main.tf) |
