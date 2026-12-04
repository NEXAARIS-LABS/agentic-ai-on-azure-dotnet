# 7. Replace renamed and deprecated packages

**Status:** accepted, December 2026

## Context

Some well-known package names are deprecated, or have no stable release.

## Decision

Use these packages instead:

| Instead of | Use | Reason |
|---|---|---|
| `xunit` | `xunit.v3` | `xunit` is deprecated. |
| `Azure.AI.OpenAI` | `OpenAI` | [Microsoft's migration guide](https://github.com/Azure/azure-sdk-for-net/blob/main/sdk/openai/Azure.AI.OpenAI/migration-guidance.md) recommends the `OpenAI` package. |
| `Microsoft.SemanticKernel.Connectors.PgVector` and `.AzureAISearch` | `CommunityToolkit.VectorData.PgVector` and `.AzureAISearch` | The Semantic Kernel connectors are deprecated. |
| `Microsoft.Extensions.AI.Ollama` | `OllamaSharp` | The Microsoft package has no stable release. |

## Consequences

Signing in to Foundry with Entra ID uses a constructor that the `OpenAI` package still marks as experimental, so a later version may change it. Packages that need .NET 11 stay on their latest 10.0 release.
