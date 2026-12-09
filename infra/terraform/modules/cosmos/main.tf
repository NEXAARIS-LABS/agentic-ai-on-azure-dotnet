# Azure Cosmos DB for the conversation memory and the agents' checkpoints. Only Entra ID can sign in: key-based access
# is off, so the API uses its managed identity with a data-plane role. See decision 19.
terraform {
  required_version = "~> 1.17"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 5.16"
    }
  }
}

variable "account_name" {
  description = "Cosmos DB account name. It must be unique across Azure."
  type        = string
}

variable "resource_group_name" {
  description = "Resource group name."
  type        = string
}

variable "location" {
  description = "Azure region."
  type        = string
}

variable "tags" {
  description = "Tags for the account."
  type        = map(string)
}

variable "free_tier" {
  description = "Use the free tier, which one account in each subscription can have. Its first 1000 RU/s and 25 GB cost nothing."
  type        = bool
}

variable "throughput" {
  description = "RU/s shared by the database's containers. The account is capped at this, so it can't cost more by surprise."
  type        = number
  default     = 1000
}

variable "public_network_access" {
  description = "Whether the account can be reached from the internet. Entra ID is still needed to read or write anything."
  type        = bool
}

variable "data_contributors" {
  description = "Principal ids, such as the API's managed identity, that may read and write items in the database."
  type        = map(string)
}

# tflint-ignore: azurerm_resources_missing_prevent_destroy # It only holds conversations and checkpoints that expire.
resource "azurerm_cosmosdb_account" "main" {
  # checkov:skip=CKV_AZURE_99: The demo profile allows public access, with Entra ID still required. The secure profile turns it off.
  # checkov:skip=CKV_AZURE_100: Customer-managed keys are out of scope. Microsoft-managed keys encrypt the data at rest.
  # checkov:skip=CKV2_AZURE_57: Private endpoints are documented for the secure profile, not built.
  # checkov:skip=CKV_AZURE_140: A false positive. Checkov looks for local_authentication_disabled, which azurerm 5 renamed to local_authentication_enabled. It is false here.
  name                = var.account_name
  resource_group_name = var.resource_group_name
  location            = var.location
  tags                = var.tags

  offer_type                         = "Standard"
  kind                               = "GlobalDocumentDB"
  free_tier_enabled                  = var.free_tier
  local_authentication_enabled       = false
  access_key_metadata_writes_enabled = false
  public_network_access_enabled      = var.public_network_access
  minimal_tls_version                = "Tls12"

  consistency_policy {
    consistency_level = "Session"
  }

  geo_location {
    location          = var.location
    failover_priority = 0
  }

  capacity {
    total_throughput_limit = var.throughput
  }
}

# tflint-ignore: azurerm_resources_missing_prevent_destroy # As above: everything in it expires.
resource "azurerm_cosmosdb_sql_database" "agents" {
  name                = "agents"
  resource_group_name = var.resource_group_name
  account_name        = azurerm_cosmosdb_account.main.name
  throughput          = var.throughput
}

# One partition per conversation, one per run, and one per user for the daily token budget and the questions-a-minute
# limit. Items expire on their own: conversations a day after the latest turn, checkpoints after an hour if their run
# never completes, token counts after two days and request counts after two minutes. The same as src/AppHost/Memory.cs.
# tflint-ignore: azurerm_resources_missing_prevent_destroy # As above: everything in it expires.
resource "azurerm_cosmosdb_sql_container" "store" {
  for_each = {
    conversations = { partition_key = "/sessionId", ttl = 86400 }
    checkpoints   = { partition_key = "/runId", ttl = 3600 }
    usage         = { partition_key = "/userId", ttl = 172800 }
    limits        = { partition_key = "/userId", ttl = 120 }
  }

  name                = each.key
  resource_group_name = var.resource_group_name
  account_name        = azurerm_cosmosdb_account.main.name
  database_name       = azurerm_cosmosdb_sql_database.agents.name
  partition_key_paths = [each.value.partition_key]
  default_ttl         = each.value.ttl
}

# Cosmos DB Built-in Data Contributor, scoped to the database: items only, not the account or its keys.
resource "azurerm_cosmosdb_sql_role_assignment" "data_contributor" {
  for_each = var.data_contributors

  resource_group_name = var.resource_group_name
  account_name        = azurerm_cosmosdb_account.main.name
  role_definition_id  = "${azurerm_cosmosdb_account.main.id}/sqlRoleDefinitions/00000000-0000-0000-0000-000000000002"
  principal_id        = each.value
  scope               = "${azurerm_cosmosdb_account.main.id}/dbs/${azurerm_cosmosdb_sql_database.agents.name}"
}

output "id" {
  description = "Resource id of the account."
  value       = azurerm_cosmosdb_account.main.id
}

output "endpoint" {
  description = "Address of the account. Not a secret: the API signs in with Entra ID."
  value       = azurerm_cosmosdb_account.main.endpoint
}
