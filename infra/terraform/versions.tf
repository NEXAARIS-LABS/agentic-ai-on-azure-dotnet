terraform {
  required_version = "~> 1.17"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 5.16"
    }
    # For the free SQL offer and API Management's logger, which azurerm has no setting for.
    azapi = {
      source  = "Azure/azapi"
      version = "~> 2.14"
    }
  }

  # Settings come from backend.hcl. See backend.hcl.example.
  backend "azurerm" {}
}

provider "azurerm" {
  # Always named, never the Azure CLI's default.
  subscription_id = var.subscription_id

  # The storage account has no keys, so Terraform signs in with Entra ID too.
  storage_use_azuread = true

  # What a teardown leaves behind. See infra/deploy/leftovers.ps1.
  features {
    # Foundry, Content Safety and Document Intelligence accounts are purged, so their names are free again at once.
    cognitive_account {
      purge_soft_delete_on_destroy = true
    }

    # API Management is purged on destroy, and one deleted in the last 48 hours is recovered rather than refused.
    api_management {
      purge_soft_delete_on_destroy = true
      recover_soft_deleted         = true
    }

    # Purge protection keeps a deleted vault for 90 days and can't be overridden. It costs nothing, and the next
    # deploy recovers it.
    key_vault {
      purge_soft_delete_on_destroy    = false
      recover_soft_deleted_key_vaults = true
    }

    # Deleted for good, rather than kept for 14 days under the same name.
    log_analytics_workspace {
      permanently_delete_on_destroy = true
    }
  }
}

provider "azapi" {}
