# Cloud Adoption Framework order: type, workload, environment, region, instance.
terraform {
  required_version = "~> 1.17"
}

variable "workload" {
  description = "Short workload name."
  type        = string
}

variable "environment" {
  description = "Environment or deployment profile."
  type        = string
}

variable "region" {
  description = "Azure region name, for example uksouth."
  type        = string
}

variable "instance" {
  description = "Instance number, padded to three digits."
  type        = number
  default     = 1
}

locals {
  suffix = join("-", [var.workload, var.environment, var.region, format("%03d", var.instance)])
}

output "resource_group" {
  description = "Resource group name."
  value       = "rg-${local.suffix}"
}
