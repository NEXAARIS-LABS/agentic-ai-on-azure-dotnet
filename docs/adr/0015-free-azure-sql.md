# 15. Use the free Azure SQL offer through AzAPI

**Status:** accepted, December 2026

## Context

The demo profile should cost nothing. Azure SQL Database has a [free offer](https://learn.microsoft.com/azure/azure-sql/database/free-offer): each month, a serverless General Purpose database gets 100,000 vCore seconds, 32 GB of data and 32 GB of backups. The `azurerm` provider 5.16 has no setting for it.

## Decision

- **The server** uses `azurerm_mssql_server`, with Entra ID sign-in only, TLS 1.2, outbound traffic restricted, and the express vulnerability assessment on. An Entra ID group administers it.
- **The database** uses `azapi_resource` with `Microsoft.Sql/servers/databases@2025-01-01`, the newest stable API version, and the `azapi` provider 2.14. It sets `useFreeLimit`, and `freeLimitExhaustionBehavior = "AutoPause"`, so it pauses when the allowance runs out instead of billing.
- **The secure profile** doesn't use the free offer. Its database is serverless, pausing after an hour.
- **Policy:** the two built-in policies that require Entra-only sign-in deny servers without it. Another audits servers with public network access, because the demo profile allows it until private endpoints arrive in stage 6.

## Consequences

- Each subscription has a limited number of free databases, so a second deployment in the same subscription may need `sql_use_free_offer = false`.
- The demo server is reachable from the internet, but has no firewall rule, so nothing can connect until one is added.
- Data API builder's managed identity is created, and [this script](../../infra/sql/managed-identity-user.sql) makes it a reader. The script is run by hand after the migrations. Running the migrations in Azure arrives in stage 6.
- Nothing has been deployed. CI runs `terraform validate`, tflint and Checkov.
