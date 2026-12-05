# Cloud Adoption Framework alignment

This page shows how the Terraform follows Microsoft's [Cloud Adoption Framework](https://learn.microsoft.com/azure/cloud-adoption-framework/). CI validates it, but nothing has been deployed.

## Naming

Names follow the framework's [recommended components](https://learn.microsoft.com/azure/cloud-adoption-framework/ready/azure-best-practices/resource-naming): type, workload, environment, region and instance. For example, `rg-agenticai-demo-uksouth-001`. The deployment profile takes the place of the environment. Names that must be unique across Azure end with a short code, and storage accounts leave out the region because they allow only 24 characters. The [naming module](../infra/terraform/modules/naming/main.tf) builds the names.

## Tags

Every resource needs five tags, chosen from the framework's [tagging categories](https://learn.microsoft.com/azure/cloud-adoption-framework/ready/azure-best-practices/resource-tagging).

| Tag | Category | Example |
|---|---|---|
| `app` | Functional | `agenticai` |
| `env` | Functional | `demo` |
| `criticality` | Classification | `low` |
| `costcenter` | Accounting | `55332` |
| `opsteam` | Ownership | `cloud operations` |

The [list of tag names](../infra/terraform/modules/tags/mandatory-tags.json) is kept in one file. The tags module rejects a missing tag before deployment, and Azure Policy rejects it at deployment.

## Resource organisation

- Each profile has its own resource group and its own Terraform state.
- **demo** is for free and consumption tiers. **secure** is for private endpoints and a virtual network. The demo profile uses the free tiers of AI Search and Document Intelligence. The secure profile uses paid tiers and turns off public access, so it needs the private endpoints that stage 6 adds.
- Policy applies to the whole subscription, so it is a separate Terraform configuration with its own state.

## Access

Each app has its own managed identity, with [only the roles it needs](../infra/terraform/access.tf). The API can only read the search index. The indexer can read the documents, fill the index and extract text. Keys are turned off on every service.

Cosmos DB has key-based access turned off, and account keys can't change its metadata. The API's identity has the built-in Data Contributor role on the `agents` database only, which lets it read and write items but not change the account. The demo profile uses the [free tier](adr/0019-cosmos-db-memory.md), with the account's throughput capped so it can't cost more.

The SQL server accepts Entra ID sign-in only, and an Entra ID group administers it. Data API builder's identity has no Azure role. [This script](../infra/sql/managed-identity-user.sql) makes it a database user that can only read the reporting views. The demo profile uses the [free Azure SQL offer](adr/0015-free-azure-sql.md).

## Policy

The [policy initiative](../infra/policy/main.tf) uses Azure's built-in definitions.

| Rule | Effect |
|---|---|
| Resources and resource groups have every mandatory tag | Deny |
| Resources and resource groups are in UK South or UK West | Deny |
| Storage accounts do not allow public blob access | Deny |
| Storage accounts do not allow shared key access | Deny |
| SQL servers have Microsoft Entra-only authentication | Deny |
| SQL servers are created with Microsoft Entra-only authentication | Deny |
| Cosmos DB accounts have local authentication disabled | Deny |
| SQL servers do not allow public network access | Audit, until stage 6 adds private endpoints |
| Selected resource types have diagnostic settings | Audit |
