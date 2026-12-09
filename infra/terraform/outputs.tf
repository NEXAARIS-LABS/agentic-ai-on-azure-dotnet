output "resource_group_name" {
  description = "Name of the resource group that holds the workload."
  value       = azurerm_resource_group.main.name
}

output "settings" {
  description = "Addresses that the apps and the scripts need. None of them is a secret."
  value = {
    blobs                 = module.storage.blob_endpoint
    search                = module.search.endpoint
    document_intelligence = module.document_intelligence.endpoint
    sql_server            = module.sql.server_host
    sql_database          = module.sql.database_name
    cosmos                = module.cosmos.endpoint
    key_vault             = module.key_vault.uri
    content_safety        = module.content_safety.endpoint
    foundry               = module.foundry.endpoint
  }
}

output "addresses" {
  description = "Where to reach the app: the web app for people, and the gateway's chat API for the evaluation's EVALUATION_BASE_URL."
  value = {
    web     = module.container_apps.app_urls[local.app_names["web"]]
    chat    = module.gateway.chat_url
    models  = module.gateway.models_url
    gateway = local.gateway_url
  }
}

output "names" {
  description = "Names the scripts need: the storage account and container for the documents, and the jobs to start."
  value = {
    storage_account = module.naming.storage_account
    documents       = "documents"
    jobs            = local.job_names
    apps            = local.app_names
  }
}

output "identity_client_ids" {
  description = "Client id of each managed identity, for AZURE_CLIENT_ID."
  value       = { for name, identity in local.identity : name => identity.client_id }
}

output "identity_principal_ids" {
  description = "Object id of each managed identity, for infra/entra/setup.ps1 -Azure: the web app's federated credential and the app roles."
  value       = { for name, identity in local.identity : name => identity.principal_id }
}

output "entra_client_ids" {
  description = "Client ids of the app registrations the apps were deployed with, so infra/entra/setup.ps1 -Azure can check that they are still the ones in the tenant."
  value       = var.entra_client_ids
}
