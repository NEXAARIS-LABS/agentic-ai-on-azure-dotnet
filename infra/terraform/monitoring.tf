# Logs and metrics to Log Analytics for every resource type that the policy initiative audits (infra/policy). The
# workspace's daily cap bounds what they cost. The SQL server's audit events, the Container Apps environment's logs
# and API Management's Application Insights logger are set up in their modules.
locals {
  diagnosed = {
    gateway               = module.gateway.id
    foundry               = module.foundry.id
    content-safety        = module.content_safety.id
    document-intelligence = module.document_intelligence.id
    cosmos                = module.cosmos.id
    key-vault             = module.key_vault.id
    search                = module.search.id
    database              = module.sql.database_id
  }
}

resource "azurerm_monitor_diagnostic_setting" "main" {
  for_each = local.diagnosed

  name                       = "to-log-analytics"
  target_resource_id         = each.value
  log_analytics_workspace_id = module.monitoring.workspace_id

  enabled_log {
    category_group = "allLogs"
  }

  enabled_metric {
    category = "AllMetrics"
  }
}
