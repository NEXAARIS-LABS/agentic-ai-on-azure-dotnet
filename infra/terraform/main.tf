data "azurerm_client_config" "current" {}

module "naming" {
  source = "./modules/naming"

  workload    = "agenticai"
  environment = var.profile
  region      = var.location
  unique_seed = data.azurerm_client_config.current.subscription_id
}

module "tags" {
  source = "./modules/tags"

  tags = {
    app         = "agenticai"
    env         = var.profile
    criticality = var.criticality
    costcenter  = var.cost_center
    opsteam     = var.ops_team
  }
}

resource "azurerm_resource_group" "main" {
  name     = module.naming.resource_group
  location = var.location
  tags     = module.tags.tags

  lifecycle {
    precondition {
      condition     = lower(data.azurerm_client_config.current.subscription_id) == lower(var.subscription_id)
      error_message = "Terraform is signed in to a subscription other than the one in subscription_id."
    }
  }
}

module "storage" {
  source = "./modules/storage"

  name                  = module.naming.storage_account
  resource_group_name   = azurerm_resource_group.main.name
  location              = azurerm_resource_group.main.location
  tags                  = module.tags.tags
  replication           = var.storage_replication
  public_network_access = var.public_network_access
}

module "search" {
  source = "./modules/search"

  name                  = module.naming.search_service
  resource_group_name   = azurerm_resource_group.main.name
  location              = azurerm_resource_group.main.location
  tags                  = module.tags.tags
  sku                   = var.search_sku
  public_network_access = var.public_network_access
}

module "document_intelligence" {
  source = "./modules/document-intelligence"

  name                  = module.naming.document_intelligence
  resource_group_name   = azurerm_resource_group.main.name
  location              = azurerm_resource_group.main.location
  tags                  = module.tags.tags
  sku                   = var.document_intelligence_sku
  public_network_access = var.public_network_access
}

module "sql" {
  source = "./modules/sql"

  server_name           = module.naming.sql_server
  database_name         = module.naming.sql_database
  resource_group_name   = azurerm_resource_group.main.name
  location              = azurerm_resource_group.main.location
  tags                  = module.tags.tags
  administrator         = var.sql_administrator
  use_free_offer        = var.sql_use_free_offer
  public_network_access = var.public_network_access
}

module "cosmos" {
  source = "./modules/cosmos"

  account_name          = module.naming.cosmos_account
  resource_group_name   = azurerm_resource_group.main.name
  location              = azurerm_resource_group.main.location
  tags                  = module.tags.tags
  free_tier             = var.cosmos_free_tier
  public_network_access = var.public_network_access

  # The API keeps the conversation memory and the checkpoints there. Nothing else needs it.
  data_contributors = { api = azurerm_user_assigned_identity.app["api"].principal_id }
}

module "key_vault" {
  source = "./modules/key-vault"

  name                  = module.naming.key_vault
  resource_group_name   = azurerm_resource_group.main.name
  location              = azurerm_resource_group.main.location
  tags                  = module.tags.tags
  public_network_access = var.public_network_access

  # The three that may hold a secret in Azure: the web app's sign-in, and any the API or MCP server is given.
  secret_readers = { for app in ["web", "api", "mcp"] : app => azurerm_user_assigned_identity.app[app].principal_id }
}

module "content_safety" {
  source = "./modules/content-safety"

  name                  = module.naming.content_safety
  resource_group_name   = azurerm_resource_group.main.name
  location              = azurerm_resource_group.main.location
  tags                  = module.tags.tags
  sku                   = var.content_safety_sku
  public_network_access = var.public_network_access

  # Only the API checks text.
  users = { api = azurerm_user_assigned_identity.app["api"].principal_id }
}
