# Cloud Adoption Framework order: type, workload, environment, region, instance.
terraform {
  required_version = "~> 1.17"
}

variable "workload" {
  description = "Short workload name."
  type        = string
}

variable "environment" {
  description = "Environment or deployment profile."
  type        = string
}

variable "region" {
  description = "Azure region name, for example uksouth."
  type        = string
}

variable "instance" {
  description = "Instance number, padded to three digits."
  type        = number
  default     = 1
}

variable "unique_seed" {
  description = "Any value that differs between deployments, such as the subscription id. Some names must be unique across Azure."
  type        = string
}

locals {
  suffix = join("-", [var.workload, var.environment, var.region, format("%03d", var.instance)])
  unique = substr(sha256("${var.unique_seed}-${local.suffix}"), 0, 4)
}

output "resource_group" {
  description = "Resource group name."
  value       = "rg-${local.suffix}"
}

output "managed_identity" {
  description = "Start of a managed identity name. Add what it is for."
  value       = "id-${local.suffix}"
}

output "search_service" {
  description = "Azure AI Search name."
  value       = "srch-${local.suffix}-${local.unique}"
}

output "document_intelligence" {
  description = "Azure Document Intelligence name."
  value       = "di-${local.suffix}-${local.unique}"

  precondition {
    condition     = length("di-${local.suffix}-${local.unique}") >= 2 && length("di-${local.suffix}-${local.unique}") <= 64
    error_message = "Azure AI services account names allow 2 to 64 characters, and this one has ${length("di-${local.suffix}-${local.unique}")}. Choose a region with a shorter name."
  }
}

output "sql_server" {
  description = "Logical SQL server name. It must be unique across Azure."
  value       = "sql-${local.suffix}-${local.unique}"
}

output "sql_database" {
  description = "SQL database name."
  value       = "sqldb-${local.suffix}"
}

output "cosmos_account" {
  description = "Cosmos DB account name. It must be unique across Azure."
  value       = "cosmos-${local.suffix}-${local.unique}"

  precondition {
    condition     = length("cosmos-${local.suffix}-${local.unique}") >= 3 && length("cosmos-${local.suffix}-${local.unique}") <= 44
    error_message = "Cosmos DB account names allow 3 to 44 characters, and this one has ${length("cosmos-${local.suffix}-${local.unique}")}. Choose a region with a shorter name."
  }
}

output "storage_account" {
  description = "Storage account name. It allows 24 letters and digits, so the region and instance are left out."
  value       = "st${var.workload}${var.environment}${local.unique}"

  precondition {
    condition     = can(regex("^[a-z0-9]{3,24}$", "st${var.workload}${var.environment}${local.unique}"))
    error_message = "The storage account name must be 3 to 24 lower-case letters and digits. Use a shorter workload name."
  }
}

output "key_vault" {
  description = "Key Vault name: 24 characters at most, so no hyphens."
  value       = "kv${var.workload}${var.environment}${local.unique}"
}

output "content_safety" {
  description = "Azure AI Content Safety account name, also its subdomain."
  value       = "cs-${local.suffix}-${local.unique}"

  precondition {
    condition     = length("cs-${local.suffix}-${local.unique}") >= 2 && length("cs-${local.suffix}-${local.unique}") <= 64
    error_message = "Azure AI services account names allow 2 to 64 characters, and this one has ${length("cs-${local.suffix}-${local.unique}")}. Choose a region with a shorter name."
  }
}

output "log_analytics" {
  description = "Log Analytics workspace name."
  value       = "log-${local.suffix}"
}

output "application_insights" {
  description = "Application Insights name."
  value       = "appi-${local.suffix}"

  precondition {
    condition     = length("appi-${local.suffix}") >= 1 && length("appi-${local.suffix}") <= 260
    error_message = "Application Insights names allow 1 to 260 characters, and this one has ${length("appi-${local.suffix}")}. Choose a region with a shorter name."
  }
}

output "foundry" {
  description = "Foundry (Azure AI services) account name, also its subdomain, so it must be unique across Azure."
  value       = "aif-${local.suffix}-${local.unique}"

  precondition {
    condition     = length("aif-${local.suffix}-${local.unique}") >= 2 && length("aif-${local.suffix}-${local.unique}") <= 64
    error_message = "Azure AI services account names allow 2 to 64 characters, and this one has ${length("aif-${local.suffix}-${local.unique}")}. Choose a region with a shorter name."
  }
}

output "api_management" {
  description = "API Management name, also its host name, so it must be unique across Azure."
  value       = "apim-${local.suffix}-${local.unique}"

  precondition {
    condition     = length("apim-${local.suffix}-${local.unique}") >= 1 && length("apim-${local.suffix}-${local.unique}") <= 50
    error_message = "API Management names allow 1 to 50 characters, and this one has ${length("apim-${local.suffix}-${local.unique}")}. Choose a region with a shorter name."
  }
}

output "container_app_environment" {
  description = "Container Apps environment name."
  value       = "cae-${local.suffix}"
}

output "container_app" {
  description = "Start of a container app name. Add what it is for. Names allow 32 characters, so the region and instance are left out."
  value       = "ca-${var.workload}-${var.environment}"
}

output "container_app_job" {
  description = "Start of a container app job name. Add what it is for. Names allow 32 characters, so the region and instance are left out."
  value       = "caj-${var.workload}-${var.environment}"
}

output "budget" {
  description = "Budget name."
  value       = "budget-${local.suffix}"

  precondition {
    condition     = length("budget-${local.suffix}") >= 1 && length("budget-${local.suffix}") <= 63
    error_message = "Budget names allow 1 to 63 characters, and this one has ${length("budget-${local.suffix}")}. Choose a region with a shorter name."
  }
}
