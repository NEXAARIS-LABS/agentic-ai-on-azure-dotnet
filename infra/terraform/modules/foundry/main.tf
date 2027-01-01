# Foundry (an Azure AI services account) with the chat and embedding deployments. Global Standard: the account is in
# the chosen region, but prompts may be processed in any Azure region (see decision 27). Each deployment's quota, in
# thousands of tokens a minute, is set low, so that a mistake within a session is cut off by Azure itself.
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
  description = "Account name. Also its subdomain, which Entra ID sign-in needs."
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

variable "public_network_access" {
  description = "Whether the account can be reached from the internet."
  type        = bool
}

variable "deployments" {
  description = "Model deployments by name: the model, its version and the quota in thousands of tokens a minute."
  type = map(object({
    model    = string
    version  = string
    capacity = number
  }))

  validation {
    condition     = alltrue([for deployment in values(var.deployments) : deployment.capacity >= 1 && deployment.capacity <= 200])
    error_message = "Each quota must be between 1 and 200 thousand tokens a minute, to keep a session's cost bounded."
  }
}

variable "users" {
  description = "Principal ids, by name, that may call the models."
  type        = map(string)
  default     = {}
}

resource "azurerm_cognitive_account" "main" {
  # checkov:skip=CKV_AZURE_238: The account only serves the two deployments and calls no other service, so it needs no identity.
  # checkov:skip=CKV2_AZURE_22: Customer-managed keys are documented, not deployed (see docs/caf-alignment.md).
  # checkov:skip=CKV_AZURE_247: Private endpoints are documented for the secure profile, not built.
  name                = var.name
  resource_group_name = var.resource_group_name
  location            = var.location
  tags                = var.tags

  kind                          = "AIServices"
  sku_name                      = "S0"
  custom_subdomain_name         = var.name
  local_auth_enabled            = false
  public_network_access_enabled = var.public_network_access
}

resource "azurerm_cognitive_deployment" "model" {
  for_each = var.deployments

  name                 = each.key
  cognitive_account_id = azurerm_cognitive_account.main.id

  model {
    format  = "OpenAI"
    name    = each.value.model
    version = each.value.version
  }

  sku {
    name     = "GlobalStandard"
    capacity = each.value.capacity
  }

  # The version stays as tested until Microsoft retires it.
  version_upgrade_option = "OnceCurrentVersionExpired"
}

resource "azurerm_role_assignment" "user" {
  for_each = var.users

  scope                = azurerm_cognitive_account.main.id
  role_definition_name = "Cognitive Services OpenAI User"
  principal_id         = each.value
  principal_type       = "ServicePrincipal"
}

output "id" {
  description = "Resource id of the account."
  value       = azurerm_cognitive_account.main.id
}

output "endpoint" {
  description = "The account's OpenAI v1 address, which ends in /openai/v1/."
  value       = "https://${var.name}.openai.azure.com/openai/v1/"
}

output "host" {
  description = "The account's OpenAI host, for the gateway's backend."
  value       = "https://${var.name}.openai.azure.com"
}
