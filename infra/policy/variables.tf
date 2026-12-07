variable "resource_group_name" {
  description = "The workload's resource group, as the terraform folder's resource_group_name output gives it."
  type        = string
}

variable "audited_resource_types" {
  description = "Resource types that should send logs and metrics to a diagnostic setting."
  type        = list(string)
  default = [
    "Microsoft.ApiManagement/service",
    "Microsoft.CognitiveServices/accounts",
    "Microsoft.DocumentDB/databaseAccounts",
    "Microsoft.KeyVault/vaults",
    "Microsoft.Search/searchServices",
    "Microsoft.Sql/servers/databases",
  ]
}
