variable "subscription_id" {
  description = "The subscription to deploy to. infra/deploy/deploy.ps1 sets it from the git-ignored infra/entra/tenant.local.json, so the provider never falls back to the Azure CLI's default."
  type        = string
  nullable    = false

  validation {
    condition     = can(regex("^[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}$", var.subscription_id))
    error_message = "The subscription id must be a GUID."
  }
}

variable "resource_group_name" {
  description = "The workload's resource group, as the terraform folder's resource_group_name output gives it."
  type        = string
}

variable "audited_resource_types" {
  description = "Resource types that should send logs and metrics to a diagnostic setting."
  type        = list(string)
  default = [
    "Microsoft.ApiManagement/service",
    "Microsoft.CognitiveServices/accounts",
    "Microsoft.DocumentDB/databaseAccounts",
    "Microsoft.KeyVault/vaults",
    "Microsoft.Search/searchServices",
    "Microsoft.Sql/servers/databases",
  ]
}
