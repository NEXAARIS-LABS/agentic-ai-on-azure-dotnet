# Each app signs in as its own managed identity, with only the roles it needs. Data API builder's identity gets no
# Azure role: infra/sql/managed-identity-user.sql makes it a database user that can only read the views.
resource "azurerm_user_assigned_identity" "app" {
  for_each = toset(["api", "indexer", "dab"])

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
