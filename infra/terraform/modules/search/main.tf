# Azure AI Search. Keys are turned off, so access needs an Entra ID role.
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
  description = "Search service name."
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
  description = "Tags for the service."
  type        = map(string)
}

variable "sku" {
  description = "Service tier: free or basic. A subscription can have only one free service."
  type        = string

  validation {
    condition     = contains(["free", "basic"], var.sku)
    error_message = "The tier must be free or basic."
  }
}

variable "public_network_access" {
  description = "Whether the service can be reached from the internet. The free tier has no private endpoints."
  type        = bool
}

resource "azurerm_search_service" "main" {
  # checkov:skip=CKV_AZURE_207: The service calls no other service. The free tier can't have an identity.
  # checkov:skip=CKV_AZURE_208: An SLA needs three replicas, which cost more than a reference implementation should.
  # checkov:skip=CKV_AZURE_209: An SLA needs two replicas, which cost more than a reference implementation should.
  name                = var.name
  resource_group_name = var.resource_group_name
  location            = var.location
  tags                = var.tags

  sku                           = var.sku
  local_authentication_enabled  = false
  public_network_access_enabled = var.public_network_access
}

output "id" {
  description = "Resource id of the search service."
  value       = azurerm_search_service.main.id
}

output "endpoint" {
  description = "Address of the search service."
  value       = "https://${azurerm_search_service.main.name}.search.windows.net"
}
