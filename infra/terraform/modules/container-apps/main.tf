# A consumption-only Container Apps environment, which has no fee of its own, with the apps and the jobs. Every app
# scales to zero. Logs go to Azure Monitor through a diagnostic setting, because the workspace accepts no keys.
terraform {
  required_version = "~> 1.17"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 5.16"
    }
  }
}

variable "environment_name" {
  description = "Container Apps environment name."
  type        = string
}

variable "resource_group_name" {
  description = "Resource group name."
  type        = string
}

variable "location" {
  description = "Azure region."
  type        = string
}

variable "tags" {
  description = "Tags for every resource."
  type        = map(string)
}

variable "log_analytics_workspace_id" {
  description = "Log Analytics workspace that the environment's logs go to."
  type        = string
}

variable "application_insights_connection_string" {
  description = "Given to every app and job. Kept apart from the maps, which can't hold a sensitive value and still be looped over."
  type        = string
  sensitive   = true
}

variable "apps" {
  description = <<-EOT
    Apps by name. In an environment variable's value, {domain} is replaced with the environment's domain, so an app's
    address can be given before it exists: https://NAME.{domain} outside, https://NAME.internal.{domain} inside.
  EOT
  type = map(object({
    image        = string
    identity_id  = string
    external     = bool
    target_port  = number
    max_replicas = number
    env          = map(string)
    cpu          = optional(number, 0.5)
    memory       = optional(string, "1Gi")
    # The port the health endpoints answer on, if the app has them, and the Host header the probes send.
    health_port = optional(number)
    probe_host  = optional(string)
  }))
}

variable "jobs" {
  description = "Jobs by name, started by hand. {domain} is replaced as for the apps."
  type = map(object({
    image           = string
    identity_id     = string
    timeout_seconds = number
    env             = map(string)
    cpu             = optional(number, 0.5)
    memory          = optional(string, "1Gi")
  }))
}

resource "azurerm_container_app_environment" "main" {
  name                = var.environment_name
  resource_group_name = var.resource_group_name
  location            = var.location
  tags                = var.tags

  logs_destination = "azure-monitor"
}

resource "azurerm_monitor_diagnostic_setting" "environment" {
  name                       = "to-log-analytics"
  target_resource_id         = azurerm_container_app_environment.main.id
  log_analytics_workspace_id = var.log_analytics_workspace_id

  enabled_log {
    category_group = "allLogs"
  }
}

locals {
  domain = azurerm_container_app_environment.main.default_domain
}

resource "azurerm_container_app" "app" {
  for_each = var.apps

  name                         = each.key
  resource_group_name          = var.resource_group_name
  container_app_environment_id = azurerm_container_app_environment.main.id
  tags                         = var.tags
  revision_mode                = "Single"

  identity {
    type         = "UserAssigned"
    identity_ids = [each.value.identity_id]
  }

  ingress {
    external_enabled           = each.value.external
    target_port                = each.value.target_port
    transport                  = "auto"
    allow_insecure_connections = false

    traffic_weight {
      latest_revision = true
      percentage      = 100
    }
  }

  template {
    min_replicas = 0
    max_replicas = each.value.max_replicas

    container {
      name   = "app"
      image  = each.value.image
      cpu    = each.value.cpu
      memory = each.value.memory

      env {
        name  = "APPLICATIONINSIGHTS_CONNECTION_STRING"
        value = var.application_insights_connection_string
      }

      dynamic "env" {
        for_each = each.value.env
        content {
          name  = env.key
          value = replace(env.value, "{domain}", local.domain)
        }
      }

      dynamic "liveness_probe" {
        for_each = each.value.health_port == null ? [] : [each.value]
        content {
          transport = "HTTP"
          port      = liveness_probe.value.health_port
          path      = "/alive"

          dynamic "header" {
            for_each = liveness_probe.value.probe_host == null ? [] : [liveness_probe.value.probe_host]
            content {
              name  = "Host"
              value = replace(header.value, "{domain}", local.domain)
            }
          }
        }
      }

      dynamic "readiness_probe" {
        for_each = each.value.health_port == null ? [] : [each.value]
        content {
          transport = "HTTP"
          port      = readiness_probe.value.health_port
          path      = "/health"

          dynamic "header" {
            for_each = readiness_probe.value.probe_host == null ? [] : [readiness_probe.value.probe_host]
            content {
              name  = "Host"
              value = replace(header.value, "{domain}", local.domain)
            }
          }
        }
      }
    }
  }
}

resource "azurerm_container_app_job" "job" {
  for_each = var.jobs

  name                         = each.key
  resource_group_name          = var.resource_group_name
  location                     = var.location
  container_app_environment_id = azurerm_container_app_environment.main.id
  tags                         = var.tags

  replica_timeout_in_seconds = each.value.timeout_seconds
  replica_retry_limit        = 0

  manual_trigger_config {
    parallelism              = 1
    replica_completion_count = 1
  }

  identity {
    type         = "UserAssigned"
    identity_ids = [each.value.identity_id]
  }

  template {
    container {
      name   = "job"
      image  = each.value.image
      cpu    = each.value.cpu
      memory = each.value.memory

      env {
        name  = "APPLICATIONINSIGHTS_CONNECTION_STRING"
        value = var.application_insights_connection_string
      }

      dynamic "env" {
        for_each = each.value.env
        content {
          name  = env.key
          value = replace(env.value, "{domain}", local.domain)
        }
      }
    }
  }
}

output "default_domain" {
  description = "The environment's domain."
  value       = local.domain
}

output "app_urls" {
  description = "Each app's address: public for apps with external ingress, inside the environment for the others."
  value = {
    for name, app in var.apps : name => app.external ? "https://${name}.${local.domain}" : "https://${name}.internal.${local.domain}"
  }
}
