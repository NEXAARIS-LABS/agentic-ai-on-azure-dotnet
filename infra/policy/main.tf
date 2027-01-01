terraform {
  required_version = "~> 1.17"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 5.16"
    }
  }

  # Settings come from a backend.hcl. See ../terraform/backend.hcl.example.
  backend "azurerm" {}
}

provider "azurerm" {
  # Always named, never the Azure CLI's default.
  subscription_id = var.subscription_id

  features {}
}

# Assigned to the workload's resource group, so it can be tried without rights over the whole subscription. A real
# landing zone assigns its policies at management group level instead: see docs/caf-alignment.md.
data "azurerm_resource_group" "workload" {
  name = var.resource_group_name
}

locals {
  built_in       = "/providers/Microsoft.Authorization/policyDefinitions"
  mandatory_tags = jsondecode(file("${path.module}/../terraform/modules/tags/mandatory-tags.json"))

  # Only the region the workload was deployed to, which is its resource group's. The built-in policy leaves out
  # resources whose location is global.
  allowed_locations = { listOfAllowedLocations = { value = [data.azurerm_resource_group.workload.location] } }

  # Policies for resource groups themselves, such as their tags and locations, have no effect inside one. They belong
  # to the management group assignment.
  tag_policies = {
    for tag in local.mandatory_tags : "require-${tag}-on-resources" => {
      id         = "871b6d14-10aa-478d-b590-94f262ecfa99"
      parameters = { tagName = { value = tag } }
    }
  }

  other_policies = {
    allowed-locations = {
      id         = "e56962a6-4747-49cd-b67b-bf8b01975c4c"
      parameters = local.allowed_locations
    }
    deny-public-blob-access = {
      id         = "4fa4b6c0-31ca-4c0d-b10d-24b96f62a751"
      parameters = { effect = { value = "Deny" } }
    }
    deny-storage-shared-keys = {
      id         = "8c6a50c6-9ffd-4ae7-986f-5fa6111f9a54"
      parameters = { effect = { value = "Deny" } }
    }
    # SQL servers sign in with Entra ID only, from the moment they are created.
    deny-sql-without-entra-only-auth = {
      id         = "b3a22bc9-66de-45fb-98fa-00f5df42f41a"
      parameters = { effect = { value = "Deny" } }
    }
    deny-sql-created-without-entra-only-auth = {
      id         = "abda6d70-9778-44e7-84a8-06713e6db027"
      parameters = { effect = { value = "Deny" } }
    }
    # Cosmos DB accounts can't be signed in to with keys, only with Entra ID.
    deny-cosmos-local-authentication = {
      id         = "5450f5bd-9c72-4390-a9c4-a7aba4edfdd2"
      parameters = { effect = { value = "Deny" } }
    }
    # Key Vault grants access by Entra ID role only, and a deleted vault can't be purged before its retention ends.
    deny-key-vault-access-policies = {
      id         = "12d4fa5e-1f9f-4c21-97a9-b99b3c6611b5"
      parameters = { effect = { value = "Deny" } }
    }
    deny-key-vault-without-purge-protection = {
      id         = "0b60c0b2-2dc2-4e1c-b5c9-abbed971de53"
      parameters = { effect = { value = "Deny" } }
    }
    # Azure AI services, including Document Intelligence and Content Safety, can't be called with keys.
    deny-ai-services-local-authentication = {
      id         = "71ef260a-8f18-47b7-abcb-62d0673d94dc"
      parameters = { effect = { value = "Deny" } }
    }
    # AI Search answers only Entra ID roles, never its API keys. Microsoft documents this for every tier, Free included.
    deny-search-local-authentication = {
      id         = "6300012e-e9a4-4649-b41f-a85f5c43be91"
      parameters = { effect = { value = "Deny" } }
    }
    # Audit, not deny, because the demo profile allows public access. Private endpoints are documented for the secure profile, not built.
    audit-sql-public-network-access = {
      id         = "1b8ca024-1d5c-4dec-8995-b1a932b41780"
      parameters = { effect = { value = "Audit" } }
    }
    audit-diagnostic-settings = {
      id = "7f89b1eb-583c-429a-8828-af049802c1d9"
      parameters = {
        listOfResourceTypes = { value = var.audited_resource_types }
        logsEnabled         = { value = true }
        metricsEnabled      = { value = true }
      }
    }
  }
}

resource "azurerm_policy_set_definition" "baseline" {
  name         = "agenticai-baseline"
  display_name = "Agentic AI baseline"
  description  = "Mandatory tags, the workload's own region only, no public blob access, no storage, Cosmos DB or AI services keys, Entra-only SQL sign-in, Key Vault with RBAC and purge protection, and audits for public SQL access and missing diagnostic settings."
  policy_type  = "Custom"

  # for_each over maps of different shapes needs JSON-encoded parameters.
  dynamic "policy_definition_reference" {
    for_each = merge(
      { for name, policy in local.tag_policies : name => { id = policy.id, parameters = jsonencode(policy.parameters) } },
      { for name, policy in local.other_policies : name => { id = policy.id, parameters = jsonencode(policy.parameters) } },
    )

    content {
      reference_id         = policy_definition_reference.key
      policy_definition_id = "${local.built_in}/${policy_definition_reference.value.id}"
      parameter_values     = policy_definition_reference.value.parameters
    }
  }
}

resource "azurerm_resource_group_policy_assignment" "baseline" {
  name                 = "agenticai-baseline"
  display_name         = azurerm_policy_set_definition.baseline.display_name
  resource_group_id    = data.azurerm_resource_group.workload.id
  policy_definition_id = azurerm_policy_set_definition.baseline.id
}
