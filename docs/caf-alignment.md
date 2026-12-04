# Cloud Adoption Framework alignment

This page shows how the Terraform follows Microsoft's [Cloud Adoption Framework](https://learn.microsoft.com/azure/cloud-adoption-framework/). CI validates it, but nothing has been deployed.

## Naming

Names follow the framework's [recommended components](https://learn.microsoft.com/azure/cloud-adoption-framework/ready/azure-best-practices/resource-naming): type, workload, environment, region and instance. For example, `rg-agenticai-demo-uksouth-001`. The deployment profile takes the place of the environment. The [naming module](../infra/terraform/modules/naming/main.tf) builds the names.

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
- **demo** is for free and consumption tiers. **secure** is for private endpoints and a virtual network. Until later stages add resources, the two differ only in names and tags.
- Policy applies to the whole subscription, so it is a separate Terraform configuration with its own state.

## Policy

The [policy initiative](../infra/policy/main.tf) uses Azure's built-in definitions.

| Rule | Effect |
|---|---|
| Resources and resource groups have every mandatory tag | Deny |
| Resources and resource groups are in UK South or UK West | Deny |
| Storage accounts do not allow public blob access | Deny |
| Selected resource types have diagnostic settings | Audit |
