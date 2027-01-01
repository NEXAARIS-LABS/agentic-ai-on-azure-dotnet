# The chat page's branding variables: what reaches the web app, and what is refused. The providers are mocked, so the
# tests reach no subscription and need no sign-in. Every id here is made up.
mock_provider "azurerm" {
  # The configuration checks that Terraform is signed in to the subscription it was given.
  mock_data "azurerm_client_config" {
    defaults = {
      subscription_id = "00000000-0000-0000-0000-000000000000"
      tenant_id       = "00000000-0000-0000-0000-000000000000"
      object_id       = "00000000-0000-0000-0000-000000000005"
    }
  }

  # Role assignments need ids that look like ids.
  mock_resource "azurerm_user_assigned_identity" {
    defaults = {
      principal_id = "00000000-0000-0000-0000-000000000006"
      client_id    = "00000000-0000-0000-0000-000000000007"
      tenant_id    = "00000000-0000-0000-0000-000000000000"
    }
  }
}
mock_provider "azapi" {}

variables {
  subscription_id           = "00000000-0000-0000-0000-000000000000"
  location                  = "uksouth"
  profile                   = "demo"
  criticality               = "low"
  cost_center               = "test"
  ops_team                  = "test"
  search_sku                = "free"
  document_intelligence_sku = "F0"
  content_safety_sku        = "S0"
  storage_replication       = "LRS"
  public_network_access     = true
  sql_use_free_offer        = true
  cosmos_free_tier          = true
  image_tag                 = "0000000"
  entra_client_ids = {
    web = "00000000-0000-0000-0000-000000000001"
    api = "00000000-0000-0000-0000-000000000002"
    mcp = "00000000-0000-0000-0000-000000000003"
    dab = "00000000-0000-0000-0000-000000000004"
  }
}

run "passes_the_defaults_to_the_web_app" {
  command = plan

  assert {
    condition = alltrue([
      local.apps[local.app_names["web"]].env["Branding__Name"] == "Agentic AI on Azure",
      local.apps[local.app_names["web"]].env["Branding__FooterText"] == "Source on GitHub",
      local.apps[local.app_names["web"]].env["Branding__FooterUrl"] == "https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet",
    ])
    error_message = "The web app should get the default name and footer link."
  }
}

run "passes_empty_settings_for_no_footer_link" {
  command = plan

  variables {
    branding_name        = "Example Help Desk"
    branding_footer_text = ""
    branding_footer_url  = ""
  }

  assert {
    condition = alltrue([
      local.apps[local.app_names["web"]].env["Branding__Name"] == "Example Help Desk",
      local.apps[local.app_names["web"]].env["Branding__FooterText"] == "",
      local.apps[local.app_names["web"]].env["Branding__FooterUrl"] == "",
    ])
    error_message = "With no footer link, the web app should get empty footer settings, which replace its defaults."
  }
}

run "refuses_an_empty_name" {
  command = plan
  variables { branding_name = " " }
  expect_failures = [var.branding_name]
}

run "refuses_a_name_too_long_for_the_header" {
  command = plan
  variables { branding_name = "A name that is far too long to fit in the header of the page at all" }
  expect_failures = [var.branding_name]
}

run "refuses_a_footer_link_that_isnt_https" {
  command = plan
  variables { branding_footer_url = "http://example.com/" }
  expect_failures = [var.branding_footer_url]
}

run "refuses_a_footer_link_with_a_user_name" {
  command = plan
  variables { branding_footer_url = "https://user:secret@example.com/" }
  expect_failures = [var.branding_footer_url]
}

run "refuses_a_script_address" {
  command = plan
  variables { branding_footer_url = "javascript:alert(1)" }
  expect_failures = [var.branding_footer_url]
}

run "refuses_a_footer_link_without_text" {
  command = plan
  variables { branding_footer_text = "" }
  expect_failures = [var.branding_footer_url]
}
