# 14. Put Data API builder 2.1.7 in front of the database

**Status:** accepted, December 2026

## Context

The MCP server needs to read the business data without holding a database connection or writing SQL. The data should be reachable only through read-only views, by a login that can do nothing else.

## Decision

- **Data API builder 2.1.7**, the newest stable release, runs as a container under Aspire. The Aspire toolkit package defaults to 2.0.12, so [the AppHost](../../src/AppHost/BusinessData.cs) sets the version.
- **Its [configuration](../../src/AppHost/dab-config.json) is versioned.** It offers the four views in the `reporting` schema, for anonymous reading only, with pages of 25 rows and at most 100. REST is on. GraphQL and the built-in MCP endpoint are off. Its health check is wired into Aspire.
- **The views leave out contact details.** Email addresses and phone numbers stay in the base tables, which Data API builder can't read.
- **Two logins, generated passwords.** The [migrator](../../src/DatabaseMigrator) creates them as the server administrator. `migrator` owns the database and applies the versioned scripts. `data_api_reader` is only in the `reporting_reader` role, which has `SELECT` on the `reporting` schema. Aspire generates both passwords each run, and nothing stores them. In Azure there are no logins: Data API builder signs in as its managed identity, which the migrator makes a contained user in the same role (see [decision 15](0015-free-azure-sql.md)).
- **Anonymous is safe only because nothing outside the computer can reach it.** Data API builder listens on `localhost`, and only the MCP server calls it. Stage 5 adds sign-in.

## Traces

Data API builder's own tracing is off. Version 2.1.7 records each request's query string on its spans ([`http.querystring`](https://github.com/Azure/data-api-builder/blob/v2.1.7/src/Core/Telemetry/TelemetryTracesHelper.cs#L45-L48)), and the query string holds the filter, such as a customer's name. Tool arguments must stay out of the traces, so the trace ends at the MCP server's HTTP call to Data API builder, whose query string .NET leaves out. The SQL query isn't traced.

Version 2.1.7 also doesn't continue an incoming trace. [The fix](https://github.com/Azure/data-api-builder/pull/3823) is merged and is in the 2.2.0 release candidate. Tracing can come back when a stable release has that fix and can leave out the query string.

## Consequences

- The [data tests](../../tests/DataTests) start SQL Server, the migrator, Data API builder and the MCP server in containers, as the app does. They prove that the reader login can read the views and nothing else, and that Data API builder rejects writes.
- SQL Server's container is the Developer edition, which needs about 2 GB of memory. Starting it accepts Microsoft's licence. It runs under emulation on ARM computers, which hasn't been tested.
- `Microsoft.Data.SqlClient` is pinned to 8.0.0, because the version `dbup-sqlserver` asks for depends on a vulnerable package.
