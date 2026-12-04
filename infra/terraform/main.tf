module "naming" {
  source = "./modules/naming"

  workload    = "agenticai"
  environment = var.profile
  region      = var.location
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
}
