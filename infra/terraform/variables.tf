variable "subscription_id" {
  description = "The subscription to deploy to. infra/deploy/deploy.ps1 sets it from the git-ignored infra/entra/tenant.local.json, so the provider never falls back to the Azure CLI's default."
  type        = string
  nullable    = false

  validation {
    condition     = can(regex("^[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}$", var.subscription_id))
    error_message = "The subscription id must be a GUID."
  }
}

variable "profile" {
  description = "Deployment profile: demo (free and consumption tiers) or secure (private networking)."
  type        = string

  validation {
    condition     = contains(["demo", "secure"], var.profile)
    error_message = "The profile must be demo or secure."
  }
}

variable "location" {
  description = "Azure region. Policy allows UK South and UK West only."
  type        = string
  default     = "uksouth"

  validation {
    condition     = contains(["uksouth", "ukwest"], var.location)
    error_message = "The location must be uksouth or ukwest."
  }
}

variable "criticality" {
  description = "Value of the criticality tag."
  type        = string
}

variable "cost_center" {
  description = "Value of the costcenter tag."
  type        = string
}

variable "ops_team" {
  description = "Value of the opsteam tag."
  type        = string
}

variable "search_sku" {
  description = "Azure AI Search tier: free or basic."
  type        = string
}

variable "document_intelligence_sku" {
  description = "Azure Document Intelligence tier: F0 (free) or S0."
  type        = string
}

variable "content_safety_sku" {
  description = "Azure AI Content Safety tier: F0 (free) or S0."
  type        = string
}

variable "storage_replication" {
  description = "How the documents are copied, such as LRS or GRS."
  type        = string
}

variable "public_network_access" {
  description = "Whether the services can be reached from the internet. They always need an Entra ID role."
  type        = bool
}

variable "sql_administrator" {
  description = "The Entra ID group that administers the SQL server: its display name and object id."
  type = object({
    name      = string
    object_id = string
  })
}

variable "sql_use_free_offer" {
  description = "Whether the database uses the Azure SQL free offer. Each subscription can have a limited number of free databases."
  type        = bool
}

variable "cosmos_free_tier" {
  description = "Use the Cosmos DB free tier. Only one account in each subscription can have it."
  type        = bool
}
