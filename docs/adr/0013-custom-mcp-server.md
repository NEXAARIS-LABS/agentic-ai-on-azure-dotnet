# 13. Give the model a custom MCP server, not Data API builder's built-in one

**Status:** accepted, December 2026

## Context

The chat needs to answer questions about customers, hires and support tickets. The data is in SQL Server, behind Data API builder, and the model reaches it through MCP tools.

Data API builder has its own MCP server, called SQL MCP Server. It comes with the generally available 2.0 and 2.1 releases. It offers generic tools: `describe_entities`, `read_records`, `aggregate_records`, `create_record`, `update_record`, `delete_record` and `execute_entity`. The model picks an entity and writes an OData filter for `read_records`. Tools can be turned off in the configuration, and entity permissions still apply. ([Overview](https://learn.microsoft.com/azure/data-api-builder/mcp/overview), [tools](https://learn.microsoft.com/azure/data-api-builder/mcp/data-manipulation-language-tools).)

## Decision

Write a small MCP server, [src/McpServer](../../src/McpServer), with the official MCP C# SDK. It offers four narrow, read-only tools: `find_customer`, `list_orders`, `list_tickets` and `ticket_summary`. It calls Data API builder's REST API, and never the database. Data API builder's own MCP endpoint is turned off.

The reasons:

- **The model can't write a query.** Each tool takes a name or a status, which the [use case](../../src/Application/BusinessData/BusinessDataUseCase.cs) checks, and the code builds the filter. With `read_records`, the model writes the filter itself, so a mistake or an injected instruction becomes a query.
- **Least privilege at each step.** The database login can only read the views. Data API builder offers only those views, for reading. The MCP server offers only four questions about them, with at most 20 rows each.
- **The descriptions are ours.** The model chooses tools from their names and descriptions, so these live in [prompts/tools](../../prompts/tools), are versioned like the prompts, and are measured by the [evaluation](../evaluation.md). The built-in tools' descriptions can't be changed. Only the entity descriptions can.
- **Results suit the model.** Results are typed and capped, and say when more rows matched than were returned.

## Consequences

- One more service, and code for each new question. A new question about the data needs a new tool, a description and tests.
- The tools follow Clean Architecture: use cases and checks in Application, the HTTP client for Data API builder in Infrastructure.
- Data API builder's REST API stays the only way into the data, so a later agent, or a report, can use it too.
- If questions about the data become too varied for fixed tools, the built-in server is the next step to try, with only `describe_entities`, `read_records` and `aggregate_records` turned on.
