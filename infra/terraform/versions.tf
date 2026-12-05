terraform {
  required_version = "~> 1.17"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 5.16"
    }
    # For the free SQL offer, which azurerm has no setting for.
    azapi = {
      source  = "Azure/azapi"
      version = "~> 2.14"
    }
  }

  # Settings come from backend.hcl. See backend.hcl.example.
  backend "azurerm" {}
}

provider "azurerm" {
  # The storage account has no keys, so Terraform signs in with Entra ID too.
  storage_use_azuread = true

  features {}
}

provider "azapi" {}
