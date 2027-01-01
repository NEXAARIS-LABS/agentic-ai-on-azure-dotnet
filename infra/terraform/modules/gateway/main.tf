# API Management Basic v2 in front of the API and the models (decision 28). It is billed by the hour for as long as it
# exists, about £3.76 a day in UK South, whatever the traffic. Two APIs:
# - chat, in front of the API: a token for the API from Entra ID, a limit per user, and replies streamed as they come;
# - models, in front of Foundry: only the API's and the indexer's managed identities, and the gateway's own managed
#   identity to call Foundry. Chat completions have a token limit per minute, a daily token quota and a metric of the
#   tokens used. The LLM policies don't support embeddings, so they have a limit on calls a minute instead, and the
#   embedding deployment's own quota bounds their tokens. Only those two operations exist.
# Request and response bodies are never logged, so prompts and replies stay out of Application Insights.
terraform {
  required_version = "~> 1.17"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 5.16"
    }
    azapi = {
      source  = "Azure/azapi"
      version = "~> 2.14"
    }
  }
}

variable "name" {
  description = "API Management name, also its host name."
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
  description = "Tags for the service."
  type        = map(string)
}

variable "publisher_email" {
  description = "Where API Management sends service notifications. Not a person's address in the repository: set it with TF_VAR_gateway_publisher_email if you want them."
  type        = string
}

variable "identity" {
  description = "The gateway's user-assigned managed identity, with which it calls Foundry and sends telemetry."
  type = object({
    id        = string
    client_id = string
  })
}

variable "tenant_id" {
  description = "Entra tenant whose tokens the gateway accepts."
  type        = string
  sensitive   = true
}

variable "api_url" {
  description = "The API's address, which the chat API forwards to."
  type        = string
}

variable "api_audiences" {
  description = "Audiences that a token for the API may carry: its app registration's client id and its api:// form."
  type        = list(string)
}

variable "questions_per_minute" {
  description = "The most chat requests a user may make in a minute at the gateway. The API keeps its own limit too."
  type        = number
}

variable "foundry_host" {
  description = "Foundry's OpenAI host, which the models API forwards to."
  type        = string
}

variable "model_callers" {
  description = "Client ids of the managed identities that may call the models through the gateway."
  type        = list(string)
}

variable "tokens_per_minute" {
  description = "The most model tokens a caller may use in a minute."
  type        = number
}

variable "embedding_calls_per_minute" {
  description = "The most embedding calls a caller may make in a minute."
  type        = number
}

variable "tokens_per_day" {
  description = "The most model tokens a caller may use in a day: a hard stop for a session's model cost."
  type        = number
}

variable "application_insights" {
  description = "Application Insights that the gateway logs to and sends its token metric to."
  type = object({
    id                = string
    connection_string = string
  })
  sensitive = true
}

resource "azurerm_api_management" "main" {
  # checkov:skip=CKV_AZURE_107: The public endpoint is the way in. Neither profile builds a virtual network: the secure profile documents one, and is validate-only.
  # checkov:skip=CKV_AZURE_174: As above.
  name                = var.name
  resource_group_name = var.resource_group_name
  location            = var.location
  tags                = var.tags

  publisher_name  = "Agentic AI on Azure"
  publisher_email = var.publisher_email
  sku_name        = "BasicV2_1"

  identity {
    type         = "UserAssigned"
    identity_ids = [var.identity.id]
  }
}

# The logger and diagnostic use the Azure API directly: they sign in with the gateway's identity, because
# Application Insights accepts no keys, and the diagnostic turns on custom metrics, which azurerm has no setting for.
resource "azapi_resource" "logger" {
  type      = "Microsoft.ApiManagement/service/loggers@2024-05-01"
  name      = "application-insights"
  parent_id = azurerm_api_management.main.id

  body = {
    properties = {
      loggerType = "applicationInsights"
      resourceId = var.application_insights.id
      credentials = {
        connectionString = var.application_insights.connection_string
        identityClientId = var.identity.client_id
      }
    }
  }

  response_export_values = []
}

resource "azapi_resource" "diagnostic" {
  type      = "Microsoft.ApiManagement/service/diagnostics@2024-05-01"
  name      = "applicationinsights"
  parent_id = azurerm_api_management.main.id

  body = {
    properties = {
      loggerId                = azapi_resource.logger.id
      metrics                 = true
      alwaysLog               = "allErrors"
      logClientIp             = false
      httpCorrelationProtocol = "W3C"
      verbosity               = "information"
      sampling = {
        samplingType = "fixed"
        percentage   = 100
      }
      # No headers and no body bytes, so no tokens, prompts or replies are logged.
      frontend = {
        request  = { headers = [], body = { bytes = 0 } }
        response = { headers = [], body = { bytes = 0 } }
      }
      backend = {
        request  = { headers = [], body = { bytes = 0 } }
        response = { headers = [], body = { bytes = 0 } }
      }
    }
  }

  response_export_values = []
}

locals {
  methods = ["GET", "POST", "PUT", "DELETE"]

  apis = {
    chat = {
      display_name = "Chat"
      path         = "agents"
      service_url  = trimsuffix(var.api_url, "/")
      policy = templatefile("${path.module}/policies/chat.xml", {
        tenant_id            = var.tenant_id
        audiences            = var.api_audiences
        questions_per_minute = var.questions_per_minute
      })
    }
    models = {
      display_name = "Models"
      path         = "models"
      service_url  = "${trimsuffix(var.foundry_host, "/")}/openai/v1"
      policy = templatefile("${path.module}/policies/models.xml", {
        tenant_id         = var.tenant_id
        callers           = var.model_callers
        gateway_client_id = var.identity.client_id
      })
    }
  }

  # The chat API passes on every path and method: the API decides what exists. The models API has only the two
  # operations the apps use, each with its own limits.
  operations = merge(
    { for method in local.methods : "chat-${lower(method)}" => { api = "chat", method = method, url = "/*", display = "${method} anything", policy = null } },
    {
      models-chat-completions = {
        api     = "models"
        method  = "POST"
        url     = "/chat/completions"
        display = "Chat completions"
        policy = templatefile("${path.module}/policies/models-chat.xml", {
          tokens_per_minute = var.tokens_per_minute
          tokens_per_day    = var.tokens_per_day
        })
      }
      models-embeddings = {
        api     = "models"
        method  = "POST"
        url     = "/embeddings"
        display = "Embeddings"
        policy = templatefile("${path.module}/policies/models-embeddings.xml", {
          calls_per_minute = var.embedding_calls_per_minute
        })
      }
    },
  )
}

# Looped over by name, because the policies hold the tenant id, which is sensitive.
resource "azurerm_api_management_api" "api" {
  for_each = toset(keys(local.apis))

  name                  = each.key
  api_management_name   = azurerm_api_management.main.name
  resource_group_name   = var.resource_group_name
  revision              = "1"
  display_name          = local.apis[each.key].display_name
  path                  = local.apis[each.key].path
  protocols             = ["https"]
  service_url           = local.apis[each.key].service_url
  subscription_required = false
}

resource "azurerm_api_management_api_operation" "operation" {
  for_each = local.operations

  operation_id        = each.key
  api_name            = azurerm_api_management_api.api[each.value.api].name
  api_management_name = azurerm_api_management.main.name
  resource_group_name = var.resource_group_name
  display_name        = each.value.display
  method              = each.value.method
  url_template        = each.value.url
}

resource "azurerm_api_management_api_operation_policy" "operation" {
  for_each = { for name, operation in local.operations : name => operation if operation.policy != null }

  api_name            = azurerm_api_management_api_operation.operation[each.key].api_name
  operation_id        = azurerm_api_management_api_operation.operation[each.key].operation_id
  api_management_name = azurerm_api_management.main.name
  resource_group_name = var.resource_group_name
  xml_content         = each.value.policy

  depends_on = [azurerm_api_management_api_policy.api]
}

resource "azurerm_api_management_api_policy" "api" {
  for_each = toset(keys(local.apis))

  api_name            = azurerm_api_management_api.api[each.key].name
  api_management_name = azurerm_api_management.main.name
  resource_group_name = var.resource_group_name
  xml_content         = local.apis[each.key].policy
}

output "id" {
  description = "Resource id of the service."
  value       = azurerm_api_management.main.id
}

output "chat_url" {
  description = "The address of the chat API, for the web app and EVALUATION_BASE_URL."
  value       = "${azurerm_api_management.main.gateway_url}/agents/"
}

output "models_url" {
  description = "The address of the models API, for ModelProvider:Endpoint."
  value       = "${azurerm_api_management.main.gateway_url}/models/"
}
