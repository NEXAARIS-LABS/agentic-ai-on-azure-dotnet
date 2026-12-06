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
  features {}
}

data "azurerm_subscription" "current" {}

locals {
  built_in          = "/providers/Microsoft.Authorization/policyDefinitions"
  mandatory_tags    = jsondecode(file("${path.module}/../terraform/modules/tags/mandatory-tags.json"))
  allowed_locations = { listOfAllowedLocations = { value = ["uksouth", "ukwest"] } }

  tag_policies = merge([
    for tag in local.mandatory_tags : {
      "require-${tag}-on-resource-groups" = {
        id         = "96670d01-0a4d-4649-9c89-2d3abc0a5025"
        parameters = { tagName = { value = tag } }
      }
      "require-${tag}-on-resources" = {
        id         = "871b6d14-10aa-478d-b590-94f262ecfa99"
        parameters = { tagName = { value = tag } }
      }
    }
  ]...)

  other_policies = {
    allowed-locations = {
      id         = "e56962a6-4747-49cd-b67b-bf8b01975c4c"
      parameters = local.allowed_locations
    }
    allowed-resource-group-locations = {
      id         = "e765b5de-1225-4ba3-bd56-1ac6695af988"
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
    # Audit, not deny, because the demo profile allows public access until stage 6 adds private endpoints.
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
  description  = "Mandatory tags, UK regions, no public blob access, no storage keys, Entra-only SQL sign-in, and audits for public SQL access and missing diagnostic settings."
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

resource "azurerm_subscription_policy_assignment" "baseline" {
  name                 = "agenticai-baseline"
  display_name         = azurerm_policy_set_definition.baseline.display_name
  subscription_id      = data.azurerm_subscription.current.id
  policy_definition_id = azurerm_policy_set_definition.baseline.id
}
