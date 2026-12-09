# Azure Key Vault for the few secrets the apps can't avoid. Access is by Entra ID role only (no access policies), and a
# deleted vault or secret is kept for 90 days and can't be purged early.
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
  description = "Vault name, unique across Azure."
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
  description = "Tags for the vault."
  type        = map(string)
}

variable "public_network_access" {
  description = "Whether the vault can be reached from the internet. It always needs an Entra ID role."
  type        = bool
}

variable "secret_readers" {
  description = "Principal ids, by name, that may read secrets."
  type        = map(string)
  default     = {}
}

data "azurerm_client_config" "current" {}

# tflint-ignore: azurerm_resources_missing_prevent_destroy # Purge protection keeps a deleted vault and its secrets for 90 days.
resource "azurerm_key_vault" "main" {
  # checkov:skip=CKV2_AZURE_32: Private endpoints are documented for the secure profile, not built. The secure profile turns public access off.
  # checkov:skip=CKV_AZURE_189: The demo profile allows public access, with an Entra ID role still required. The secure profile turns it off.
  name                = var.name
  resource_group_name = var.resource_group_name
  location            = var.location
  tags                = var.tags
  tenant_id           = data.azurerm_client_config.current.tenant_id

  sku_name                      = "standard"
  rbac_authorization_enabled    = true
  purge_protection_enabled      = true
  soft_delete_retention_days    = 90
  public_network_access_enabled = var.public_network_access

  network_acls {
    default_action = var.public_network_access ? "Allow" : "Deny"
    bypass         = "None"
  }
}

resource "azurerm_role_assignment" "secret_reader" {
  for_each = var.secret_readers

  scope                = azurerm_key_vault.main.id
  role_definition_name = "Key Vault Secrets User"
  principal_id         = each.value
  principal_type       = "ServicePrincipal"
}

output "id" {
  description = "Resource id of the vault."
  value       = azurerm_key_vault.main.id
}

output "uri" {
  description = "Address of the vault, for KeyVault:Uri."
  value       = azurerm_key_vault.main.vault_uri
}
