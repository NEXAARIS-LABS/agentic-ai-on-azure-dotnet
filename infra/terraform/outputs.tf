output "resource_group_name" {
  description = "Name of the resource group that holds the workload."
  value       = azurerm_resource_group.main.name
}
