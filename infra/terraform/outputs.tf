output "resource_group_name" {
  description = "Name of the resource group that holds the workload."
  value       = azurerm_resource_group.main.name
}

output "settings" {
  description = "Addresses that the apps need. None of them is a secret."
  value = {
    blobs                 = module.storage.blob_endpoint
    search                = module.search.endpoint
    document_intelligence = module.document_intelligence.endpoint
    sql_server            = module.sql.server_host
    sql_database          = module.sql.database_name
    cosmos                = module.cosmos.endpoint
    key_vault             = module.key_vault.uri
    content_safety        = module.content_safety.endpoint
  }
}

output "identity_client_ids" {
  description = "Client id of each app's managed identity, for AZURE_CLIENT_ID."
  value       = { for app, identity in azurerm_user_assigned_identity.app : app => identity.client_id }
}
