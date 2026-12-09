# 15. Use the free Azure SQL offer through AzAPI

**Status:** accepted, December 2026

## Context

The demo profile should cost nothing. Azure SQL Database has a [free offer](https://learn.microsoft.com/azure/azure-sql/database/free-offer): each month, a serverless General Purpose database gets 100,000 vCore seconds, 32 GB of data and 32 GB of backups. The `azurerm` provider 5.16 has no setting for it.

## Decision

- **The server** uses `azurerm_mssql_server`, with Entra ID sign-in only, TLS 1.2, outbound traffic restricted, and the express vulnerability assessment on. Since version 1.0.0 the migrator's managed identity administers it, so that the migrator can create Data API builder's database user in Azure. It was an Entra ID group before.
- **The database** uses `azapi_resource` with `Microsoft.Sql/servers/databases@2025-01-01`, the newest stable API version, and the `azapi` provider 2.14. It sets `useFreeLimit`, and `freeLimitExhaustionBehavior = "AutoPause"`, so it pauses when the allowance runs out instead of billing.
- **The secure profile** doesn't use the free offer. Its database is serverless, pausing after an hour.
- **Policy:** the two built-in policies that require Entra-only sign-in deny servers without it. Another audits servers with public network access, because the demo profile allows it. The secure profile turns public access off. Its private endpoints are documented, not built ([issue 58](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/58)).

## Consequences

- Each subscription has a limited number of free databases, so a second deployment in the same subscription may need `sql_use_free_offer = false`.
- The demo server is reachable from the internet. Since stage 6 its one firewall rule, `AllowAllWindowsAzureIps`, lets in any Azure service, in any tenant, because Container Apps without a virtual network connects from Azure's shared addresses ([decision 27](0027-deployment-and-region.md)). Entra ID sign-in is still required. Before stage 6 it had no firewall rule.
- Since stage 6 the [migrator](../../src/DatabaseMigrator/Migrator.cs) runs the migrations in Azure too, with `Migration:SignIn=Entra`. It signs in as its own managed identity, which the stage 6 Terraform makes the server's Entra administrator. It then makes Data API builder's managed identity a contained user in `reporting_reader`. The user is created from the identity's client id (`CREATE USER ... WITH SID = ..., TYPE = E`), so the server needs no Microsoft Graph permission, such as Directory Readers, to look the identity up. The statements are [tested](../../tests/DataTests/EntraMigrationTests.cs) against SQL Server in a container, which has no Entra ID, so only Azure proves that they run.
- Nothing has been deployed. CI runs `terraform validate`, tflint and Checkov.
