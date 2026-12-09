# Blob storage for the documents. Keys are turned off, so access needs an Entra ID role.
terraform {
  required_version = "~> 1.17"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 5.16"
    }
  }
}

variable "name" {
  description = "Storage account name."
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

variable "replication" {
  description = "How the data is copied, such as LRS or GRS."
  type        = string
}

variable "public_network_access" {
  description = "Whether the account can be reached from the internet."
  type        = bool
}

variable "container" {
  description = "Name of the container that holds the documents."
  type        = string
  default     = "documents"
}

# tflint-ignore: azurerm_resources_missing_prevent_destroy # These are copies of documents kept elsewhere.
resource "azurerm_storage_account" "main" {
  # checkov:skip=CKV_AZURE_33: The account has no queues.
  # checkov:skip=CKV2_AZURE_1: Microsoft-managed keys are enough for these documents.
  # checkov:skip=CKV2_AZURE_33: Private endpoints are documented for the secure profile, not built.
  # checkov:skip=CKV_AZURE_59: The demo profile allows public network access, with shared keys off and an Entra ID role required. The secure profile turns it off.
  name                = var.name
  resource_group_name = var.resource_group_name
  location            = var.location
  tags                = var.tags

  account_tier                    = "Standard"
  account_replication_type        = var.replication
  shared_access_key_enabled       = false
  allow_nested_items_to_be_public = false
  default_to_oauth_authentication = true
  local_user_enabled              = false
  https_traffic_only_enabled      = true
  min_tls_version                 = "TLS1_2"
  # azurerm 5.x deprecates public_network_access_enabled for storage accounts in favour of this setting.
  public_network_access             = var.public_network_access ? "Enabled" : "Disabled"
  infrastructure_encryption_enabled = true

  blob_properties {
    delete_retention_policy {
      days = 7
    }

    container_delete_retention_policy {
      days = 7
    }
  }
}

# tflint-ignore: azurerm_resources_missing_prevent_destroy # These are copies of documents kept elsewhere.
resource "azurerm_storage_container" "documents" {
  # checkov:skip=CKV2_AZURE_21: There is no Log Analytics workspace yet.
  name                  = var.container
  storage_account_id    = azurerm_storage_account.main.id
  container_access_type = "private"
}

output "id" {
  description = "Resource id of the storage account."
  value       = azurerm_storage_account.main.id
}

output "blob_endpoint" {
  description = "Address of the blob service. Give this to the indexer as the blobs connection string."
  value       = azurerm_storage_account.main.primary_blob_endpoint
}
