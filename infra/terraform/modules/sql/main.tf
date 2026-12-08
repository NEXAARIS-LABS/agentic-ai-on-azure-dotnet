# Azure SQL Database for the business data. Only Entra ID can sign in: there is no SQL login or password. The
# migrator's managed identity is the server's Entra administrator. It creates the tables and views, and makes Data API
# builder's managed identity a database user that can only read the views (decision 15). Audit events go to Log
# Analytics.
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
  description = "The managed identity that administers the server, the migrator's: its name and object (principal) id, which is what the server's administrator sid holds."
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
  description = "Whether the server can be reached from the internet. If so, the one firewall rule lets in Azure services, as Container Apps without a virtual network needs. Entra ID is still required."
  type        = bool
}

variable "log_analytics_workspace_id" {
  description = "Log Analytics workspace that the audit events go to."
  type        = string
}

# tflint-ignore: azurerm_resources_missing_prevent_destroy # The data is synthetic, and the migrator creates it again.
resource "azurerm_mssql_server" "main" {
  # checkov:skip=CKV2_AZURE_45: Private endpoints belong to the secure profile, which is validate-only.
  # checkov:skip=CKV_AZURE_23: Auditing is on, to Log Analytics, through azurerm_mssql_server_extended_auditing_policy, which Checkov doesn't follow.
  # checkov:skip=CKV_AZURE_24: As above. Log Analytics keeps the events for 30 days, the most that costs nothing extra.
  # checkov:skip=CKV2_AZURE_2: The express vulnerability assessment is on, which needs no storage account.
  # checkov:skip=CKV_AZURE_113: The demo profile allows public access, with Entra ID required. The secure profile turns it off.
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

# Container Apps without a virtual network connects from Azure's shared addresses, so the demo profile lets in Azure
# services: 0.0.0.0 is Azure's own marker for that, not every address. Entra ID is still required, and the secure
# profile, with no public access, creates no rule.
resource "azurerm_mssql_firewall_rule" "azure_services" {
  # checkov:skip=CKV2_AZURE_34: 0.0.0.0 to 0.0.0.0 admits Azure services only, which Container Apps without a virtual network needs. Entra ID is still required, and the secure profile creates no rule.
  count = var.public_network_access ? 1 : 0

  name             = "AllowAllWindowsAzureIps"
  server_id        = azurerm_mssql_server.main.id
  start_ip_address = "0.0.0.0"
  end_ip_address   = "0.0.0.0"
}

# Audit events go to Azure Monitor, through the diagnostic setting on the master database below.
resource "azurerm_mssql_server_extended_auditing_policy" "main" {
  server_id              = azurerm_mssql_server.main.id
  log_monitoring_enabled = true
}

resource "azurerm_monitor_diagnostic_setting" "audit" {
  name                       = "to-log-analytics"
  target_resource_id         = "${azurerm_mssql_server.main.id}/databases/master"
  log_analytics_workspace_id = var.log_analytics_workspace_id

  enabled_log {
    category_group = "audit"
  }

  enabled_metric {
    category = "AllMetrics"
  }

  depends_on = [azurerm_mssql_server_extended_auditing_policy.main]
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

output "database_id" {
  description = "Resource id of the database."
  value       = azapi_resource.database.id
}

output "database_name" {
  description = "Name of the database."
  value       = azapi_resource.database.name
}
