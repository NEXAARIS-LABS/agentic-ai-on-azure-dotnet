# Azure Document Intelligence. Keys are turned off, so access needs an Entra ID role.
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
  description = "Account name. Also used as the subdomain, which Entra ID sign-in needs."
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

variable "sku" {
  description = "Account tier: F0 (free) or S0."
  type        = string

  validation {
    condition     = contains(["F0", "S0"], var.sku)
    error_message = "The tier must be F0 or S0."
  }
}

variable "public_network_access" {
  description = "Whether the account can be reached from the internet."
  type        = bool
}

resource "azurerm_cognitive_account" "main" {
  # checkov:skip=CKV_AZURE_238: The account calls no other service, so it needs no identity.
  # checkov:skip=CKV2_AZURE_22: The account keeps no documents, so Microsoft-managed keys are enough.
  name                = var.name
  resource_group_name = var.resource_group_name
  location            = var.location
  tags                = var.tags

  kind                          = "FormRecognizer"
  sku_name                      = var.sku
  custom_subdomain_name         = var.name
  local_auth_enabled            = false
  public_network_access_enabled = var.public_network_access
}

output "id" {
  description = "Resource id of the account."
  value       = azurerm_cognitive_account.main.id
}

output "endpoint" {
  description = "Address of the account."
  value       = azurerm_cognitive_account.main.endpoint
}
