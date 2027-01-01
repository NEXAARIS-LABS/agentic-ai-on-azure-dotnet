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
  use_free_offer        = var.sql_use_free_offer
  public_network_access = var.public_network_access

  administrator = {
    name      = local.identity["migrator"].name
    object_id = local.identity["migrator"].principal_id
  }
  log_analytics_workspace_id = module.monitoring.workspace_id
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
  data_contributors = { api = local.identity["api"].principal_id }
}

module "key_vault" {
  source = "./modules/key-vault"

  name                  = module.naming.key_vault
  resource_group_name   = azurerm_resource_group.main.name
  location              = azurerm_resource_group.main.location
  tags                  = module.tags.tags
  public_network_access = var.public_network_access

  # The three that may hold a secret in Azure: the web app's sign-in, and any the API or MCP server is given.
  secret_readers = { for app in ["web", "api", "mcp"] : app => local.identity[app].principal_id }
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
  users = { api = local.identity["api"].principal_id }
}

module "monitoring" {
  source = "./modules/monitoring"

  workspace_name            = module.naming.log_analytics
  application_insights_name = module.naming.application_insights
  resource_group_name       = azurerm_resource_group.main.name
  location                  = azurerm_resource_group.main.location
  tags                      = module.tags.tags
  daily_cap_gb              = var.log_daily_cap_gb

  # Everything that sends telemetry signs in with Entra ID, because Application Insights accepts no keys.
  publishers = { for app in ["web", "api", "mcp", "indexer", "migrator", "gateway"] : app => local.identity[app].principal_id }
}

# The models, in the chosen region, as Global Standard deployments: Microsoft may process a prompt in any of its regions.
# See decision 27.
module "foundry" {
  source = "./modules/foundry"

  name                  = module.naming.foundry
  resource_group_name   = azurerm_resource_group.main.name
  location              = azurerm_resource_group.main.location
  tags                  = module.tags.tags
  public_network_access = var.public_network_access

  deployments = {
    (var.chat_model.deployment)      = { model = var.chat_model.name, version = var.chat_model.version, capacity = var.chat_model.capacity }
    (var.embedding_model.deployment) = { model = var.embedding_model.name, version = var.embedding_model.version, capacity = var.embedding_model.capacity }
  }

  # Only the gateway calls the models. The API and the indexer go through it, so its token limits always apply.
  users = { gateway = local.identity["gateway"].principal_id }
}

locals {
  # The gateway's address is known from its name, so the apps can be given it before it exists, and the gateway can
  # be given the API's address without a cycle.
  gateway_url = "https://${module.naming.api_management}.azure-api.net"

  # Raised for an evaluation session only, so that a run isn't throttled. The gateway's daily token quota still holds.
  questions_per_minute = var.evaluation_session ? 1000 : var.questions_per_minute
}

module "gateway" {
  source = "./modules/gateway"

  name                = module.naming.api_management
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  tags                = module.tags.tags
  publisher_email     = var.gateway_publisher_email
  tenant_id           = data.azurerm_client_config.current.tenant_id

  identity = {
    id        = local.identity["gateway"].id
    client_id = local.identity["gateway"].client_id
  }

  api_url              = module.container_apps.app_urls[local.app_names["api"]]
  api_audiences        = [var.entra_client_ids.api, "api://${var.entra_client_ids.api}"]
  questions_per_minute = local.questions_per_minute

  foundry_host               = module.foundry.host
  model_callers              = [local.identity["api"].client_id, local.identity["indexer"].client_id]
  tokens_per_minute          = var.gateway_tokens_per_minute
  tokens_per_day             = var.gateway_tokens_per_day
  embedding_calls_per_minute = var.gateway_embedding_calls_per_minute

  application_insights = {
    id                = module.monitoring.application_insights_id
    connection_string = module.monitoring.connection_string
  }

  depends_on = [module.monitoring]
}

# Cost Management data lags by hours, so this warns about a month's spend. It can't stop a session: the model quotas,
# the gateway's token limits, the daily caps and same-day teardown do that. See the README.
resource "azurerm_consumption_budget_resource_group" "main" {
  name              = module.naming.budget
  resource_group_id = azurerm_resource_group.main.id
  amount            = var.budget_amount
  time_grain        = "Monthly"

  time_period {
    start_date = "${formatdate("YYYY-MM", timestamp())}-01T00:00:00Z"
  }

  dynamic "notification" {
    for_each = {
      actual-50    = { threshold = 50, type = "Actual" }
      actual-80    = { threshold = 80, type = "Actual" }
      actual-100   = { threshold = 100, type = "Actual" }
      forecast-100 = { threshold = 100, type = "Forecasted" }
    }

    content {
      enabled        = true
      threshold      = notification.value.threshold
      threshold_type = notification.value.type
      operator       = "GreaterThanOrEqualTo"
      contact_roles  = ["Owner"]
    }
  }

  lifecycle {
    # The start is the first of the month it was created in. Moving it would replace the budget every run.
    ignore_changes = [time_period]
  }
}
