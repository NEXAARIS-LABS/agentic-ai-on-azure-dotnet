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
