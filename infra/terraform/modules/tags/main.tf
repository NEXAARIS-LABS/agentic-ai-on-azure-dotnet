# The same list drives the Azure Policy in infra/policy.
terraform {
  required_version = "~> 1.17"
}

locals {
  mandatory = jsondecode(file("${path.module}/mandatory-tags.json"))
}

variable "tags" {
  description = "Tags for every resource. Must include each name in mandatory-tags.json, with a value."
  type        = map(string)

  validation {
    condition     = alltrue([for name in local.mandatory : try(trimspace(var.tags[name]) != "", false)])
    error_message = "Each of these tags needs a value: ${join(", ", local.mandatory)}."
  }
}

output "tags" {
  description = "The validated tags."
  value       = var.tags
}
