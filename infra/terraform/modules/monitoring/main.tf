# Log Analytics and Application Insights, both with a daily cap on what they take in, so a mistake can't run up a bill
# within a session. Neither accepts keys: the apps and API Management send telemetry with their managed identities.
terraform {
  required_version = "~> 1.17"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 5.16"
    }
  }
}

variable "workspace_name" {
  description = "Log Analytics workspace name."
  type        = string
}

variable "application_insights_name" {
  description = "Application Insights name."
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
  description = "Tags for both resources."
  type        = map(string)
}

variable "daily_cap_gb" {
  description = "The most each of them takes in a day, in GB. The first 5 GB a month is free."
  type        = number

  validation {
    condition     = var.daily_cap_gb > 0 && var.daily_cap_gb <= 5
    error_message = "The daily cap must be more than 0 and at most 5 GB."
  }
}

variable "retention_days" {
  description = "Days to keep logs. 30 is the most that costs nothing extra."
  type        = number
  default     = 30
}

variable "publishers" {
  description = "Principal ids, by name, that may send telemetry to Application Insights."
  type        = map(string)
  default     = {}
}

resource "azurerm_log_analytics_workspace" "main" {
  name                = var.workspace_name
  resource_group_name = var.resource_group_name
  location            = var.location
  tags                = var.tags

  sku                          = "PerGB2018"
  retention_in_days            = var.retention_days
  daily_quota_gb               = var.daily_cap_gb
  local_authentication_enabled = false
}

resource "azurerm_application_insights" "main" {
  name                = var.application_insights_name
  resource_group_name = var.resource_group_name
  location            = var.location
  tags                = var.tags

  workspace_id                 = azurerm_log_analytics_workspace.main.id
  application_type             = "web"
  daily_data_cap_in_gb         = var.daily_cap_gb
  local_authentication_enabled = false
  # The apps decide what to sample. API Management sends every request it logs.
  sampling_percentage = 100
}

resource "azurerm_role_assignment" "publisher" {
  for_each = var.publishers

  scope                = azurerm_application_insights.main.id
  role_definition_name = "Monitoring Metrics Publisher"
  principal_id         = each.value
  principal_type       = "ServicePrincipal"
}

output "workspace_id" {
  description = "Resource id of the Log Analytics workspace."
  value       = azurerm_log_analytics_workspace.main.id
}

output "application_insights_id" {
  description = "Resource id of Application Insights."
  value       = azurerm_application_insights.main.id
}

output "connection_string" {
  description = "Application Insights' connection string. It names the resource and holds an instrumentation key, which works for nothing while local auth is off."
  value       = azurerm_application_insights.main.connection_string
  sensitive   = true
}
