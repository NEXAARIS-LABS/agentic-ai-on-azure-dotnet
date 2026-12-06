# Each app signs in as its own managed identity, with only the roles it needs. Data API builder's identity gets no
# Azure role: infra/sql/managed-identity-user.sql makes it a database user that can only read the views. In stage 6 the
# web, API and MCP identities also replace the local client secrets: each gets a federated credential on its Entra app
# registration, and the services call each other with the app roles of decision 21. Key Vault and Content Safety
# grant their roles in their modules.
resource "azurerm_user_assigned_identity" "app" {
  for_each = toset(["web", "api", "mcp", "dab", "indexer"])

  name                = "${module.naming.managed_identity}-${each.key}"
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  tags                = module.tags.tags
}

locals {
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
  principal_id         = azurerm_user_assigned_identity.app[each.value.app].principal_id
  principal_type       = "ServicePrincipal"
}
