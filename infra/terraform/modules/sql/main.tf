# Azure SQL Database for the business data. Only Entra ID can sign in: there is no SQL login or password.
# Data API builder connects as its managed identity, which infra/sql/managed-identity-user.sql makes a reader.
terraform {
  required_version = "~> 1.17"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 5.16"
    }
    azapi = {
      source  = "Azure/azapi"
      version = "~> 2.14"
    }
  }
}

variable "server_name" {
  description = "Logical SQL server name. It must be unique across Azure."
  type        = string
}

variable "database_name" {
  description = "Database name."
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
  description = "Tags for the server and the database."
  type        = map(string)
}

variable "administrator" {
  description = "The Entra ID group that administers the server. Use a group, not a person."
  type = object({
    name      = string
    object_id = string
  })
}

variable "use_free_offer" {
  description = "Use the free monthly allowance, which a limited number of databases in each subscription can have. It pauses when the allowance runs out."
  type        = bool
}

variable "public_network_access" {
  description = "Whether the server can be reached from the internet. No firewall rule is created, so nothing can connect until one is."
  type        = bool
}

# tflint-ignore: azurerm_resources_missing_prevent_destroy # The data is synthetic, and the migrator creates it again.
resource "azurerm_mssql_server" "main" {
  # checkov:skip=CKV2_AZURE_45: Private endpoints come in stage 6.
  # checkov:skip=CKV_AZURE_23: Auditing to a storage account or Log Analytics arrives with monitoring in stage 6.
  # checkov:skip=CKV_AZURE_24: As above.
  # checkov:skip=CKV2_AZURE_2: The express vulnerability assessment is on, which needs no storage account.
  # checkov:skip=CKV_AZURE_113: The demo profile allows public access with no firewall rule. The secure profile turns it off.
  name                = var.server_name
  resource_group_name = var.resource_group_name
  location            = var.location
  tags                = var.tags

  version                                  = "12.0"
  minimum_tls_version                      = "1.2"
  public_network_access_enabled            = var.public_network_access
  outbound_network_restriction_enabled     = true
  express_vulnerability_assessment_enabled = true

  azuread_administrator {
    login_username              = var.administrator.name
    object_id                   = var.administrator.object_id
    azuread_authentication_only = true
  }
}

# azurerm 5.16 has no setting for the free offer, so the database uses the Azure API directly.
resource "azapi_resource" "database" {
  type      = "Microsoft.Sql/servers/databases@2025-01-01"
  name      = var.database_name
  parent_id = azurerm_mssql_server.main.id
  location  = var.location
  tags      = var.tags

  body = {
    # Serverless General Purpose with up to 2 vCores, which is what the free offer allows.
    sku = {
      name     = "GP_S_Gen5"
      tier     = "GeneralPurpose"
      family   = "Gen5"
      capacity = 2
    }
    properties = merge(
      {
        createMode                       = "Default"
        maxSizeBytes                     = 34359738368 # 32 GB, the free allowance.
        requestedBackupStorageRedundancy = "Local"
        useFreeLimit                     = var.use_free_offer
      },
      # The free offer pauses after 15 minutes without use, and that can't be changed.
      var.use_free_offer
      ? { freeLimitExhaustionBehavior = "AutoPause" }
      : { autoPauseDelay = 60, minCapacity = 0.5 },
    )
  }

  response_export_values = []
}

output "server_id" {
  description = "Resource id of the logical server."
  value       = azurerm_mssql_server.main.id
}

output "server_host" {
  description = "Host name of the server."
  value       = azurerm_mssql_server.main.fully_qualified_domain_name
}

output "database_name" {
  description = "Name of the database."
  value       = azapi_resource.database.name
}
