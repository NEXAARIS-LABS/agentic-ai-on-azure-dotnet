# Each app signs in as its own managed identity, with only the roles it needs. Data API builder's identity gets no
# Azure role: the migrator, the SQL server's Entra administrator, makes it a database user that can only read the
# views. The web, API and MCP identities also replace the local client secrets: infra/entra/setup.ps1 -Azure gives the
# web app's identity a federated credential on its app registration, and the API's and MCP server's identities the
# app roles of decision 21. Key Vault, Content Safety, Foundry, Cosmos DB and Application Insights grant their roles in
# their modules.
resource "azurerm_user_assigned_identity" "app" {
  for_each = toset(["web", "api", "mcp", "dab", "indexer", "migrator", "gateway"])

  name                = "${module.naming.managed_identity}-${each.key}"
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  tags                = module.tags.tags
}

locals {
  identity = azurerm_user_assigned_identity.app

  roles = {
    api-searches-the-index          = { app = "api", scope = module.search.id, role = "Search Index Data Reader" }
    indexer-creates-the-index       = { app = "indexer", scope = module.search.id, role = "Search Service Contributor" }
    indexer-fills-the-index         = { app = "indexer", scope = module.search.id, role = "Search Index Data Contributor" }
    indexer-reads-the-documents     = { app = "indexer", scope = module.storage.id, role = "Storage Blob Data Reader" }
    indexer-extracts-text-from-them = { app = "indexer", scope = module.document_intelligence.id, role = "Cognitive Services User" }
  }
}

resource "azurerm_role_assignment" "app" {
  for_each = local.roles

  scope                = each.value.scope
  role_definition_name = each.value.role
  principal_id         = local.identity[each.value.app].principal_id
  principal_type       = "ServicePrincipal"
}

# Whoever runs the deployment uploads the sample documents, so they may write blobs, and nothing else. The principal
# type is left out, because it may be a person or a pipeline.
resource "azurerm_role_assignment" "deployer_uploads_the_documents" {
  scope                = module.storage.id
  role_definition_name = "Storage Blob Data Contributor"
  principal_id         = data.azurerm_client_config.current.object_id
}
