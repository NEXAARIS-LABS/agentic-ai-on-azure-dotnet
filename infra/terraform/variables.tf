variable "subscription_id" {
  description = "The subscription to deploy to. infra/deploy/deploy.ps1 sets it from the git-ignored infra/entra/tenant.local.json, so the provider never falls back to the Azure CLI's default."
  type        = string
  nullable    = false

  validation {
    condition     = can(regex("^[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}$", var.subscription_id))
    error_message = "The subscription id must be a GUID."
  }
}

variable "profile" {
  description = "Deployment profile: demo (free and consumption tiers) or secure (paid tiers and no public network access, validate-only: its private networking is not built)."
  type        = string

  validation {
    condition     = contains(["demo", "secure"], var.profile)
    error_message = "The profile must be demo or secure."
  }
}

variable "location" {
  description = "Azure region for every resource, as Azure Resource Manager names it, such as uksouth or swedencentral. The deploy scripts set it from location in infra/entra/tenant.local.json (uksouth if it names none), and the policy allows only this region in the workload's resource group."
  type        = string

  validation {
    condition     = can(regex("^[a-z][a-z0-9]{1,39}$", var.location))
    error_message = "The location must be an Azure region's name in lower case with no spaces, such as uksouth or swedencentral."
  }
}

variable "criticality" {
  description = "Value of the criticality tag."
  type        = string
}

variable "cost_center" {
  description = "Value of the costcenter tag."
  type        = string
}

variable "ops_team" {
  description = "Value of the opsteam tag."
  type        = string
}

variable "search_sku" {
  description = "Azure AI Search tier: free or basic."
  type        = string
}

variable "document_intelligence_sku" {
  description = "Azure Document Intelligence tier: F0 (free) or S0."
  type        = string
}

variable "content_safety_sku" {
  description = "Azure AI Content Safety tier: F0 (free) or S0."
  type        = string
}

variable "storage_replication" {
  description = "How the documents are copied, such as LRS or GRS."
  type        = string
}

variable "public_network_access" {
  description = "Whether the services can be reached from the internet. They always need an Entra ID role."
  type        = bool
}

variable "sql_use_free_offer" {
  description = "Whether the database uses the Azure SQL free offer. Each subscription can have a limited number of free databases."
  type        = bool
}

variable "cosmos_free_tier" {
  description = "Use the Cosmos DB free tier. Only one account in each subscription can have it."
  type        = bool
}

variable "image_registry" {
  description = "Where the app images are, without a trailing slash. .github/workflows/images.yml publishes them there."
  type        = string
  default     = "ghcr.io/nexaaris-labs/agentic-ai-on-azure-dotnet"
}

variable "image_tag" {
  description = "The image tag to deploy: the commit that the images workflow built, from TF_VAR_image_tag."
  type        = string

  validation {
    condition     = can(regex("^[0-9a-f]{7,40}$", var.image_tag))
    error_message = "The image tag must be a commit id, as the images workflow tags them."
  }
}

variable "entra_client_ids" {
  description = "Client ids of the Entra app registrations that infra/entra/setup.ps1 created, from TF_VAR_entra_client_ids. Never committed."
  type = object({
    web = string
    api = string
    mcp = string
    dab = string
  })

  validation {
    condition     = alltrue([for id in values(var.entra_client_ids) : can(regex("^[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}$", id))])
    error_message = "Each client id must be a GUID."
  }
}

variable "chat_model" {
  description = "The chat model's deployment: its name in Foundry, the model, the version, and the quota in thousands of tokens a minute."
  type = object({
    deployment = string
    name       = string
    version    = string
    capacity   = number
  })
  default = {
    deployment = "chat"
    name       = "gpt-5.4-nano"
    version    = "2026-03-17"
    capacity   = 100
  }
}

variable "embedding_model" {
  description = "The embedding model's deployment, as for chat_model. infra/deploy/preflight.ps1 lists the versions on offer."
  type = object({
    deployment = string
    name       = string
    version    = string
    capacity   = number
  })
  default = {
    deployment = "embedding"
    name       = "text-embedding-3-small"
    version    = "1"
    capacity   = 50
  }
}

variable "reasoning_effort" {
  description = "How much the chat model reasons before it answers. Low keeps replies quick and cheap."
  type        = string
  default     = "Low"

  validation {
    condition     = contains(["Low", "Medium", "High"], var.reasoning_effort)
    error_message = "The reasoning effort must be Low, Medium or High."
  }
}

variable "chat_mode" {
  description = "The path the API takes: SingleAgent, SingleAgentVerified or MultiAgent. See decision 20."
  type        = string
  default     = "SingleAgent"

  validation {
    condition     = contains(["SingleAgent", "SingleAgentVerified", "MultiAgent"], var.chat_mode)
    error_message = "The chat mode must be SingleAgent, SingleAgentVerified or MultiAgent."
  }
}

variable "lookup_rule" {
  description = "Whether the single agent has the lookup rule. See decision 20."
  type        = bool
  default     = true
}

variable "questions_per_minute" {
  description = "The most questions a user may ask in a minute, at the API and at the gateway."
  type        = number
  default     = 10
}

variable "daily_tokens" {
  description = "The most model tokens a user may use in a day, counted by the API."
  type        = number
  default     = 500000
}

variable "evaluation_session" {
  description = "For an evaluation run only: lets the two Entra test clients call the API, sends the guard's checks with each reply, and raises the limits per user. The gateway's daily token quota still holds. Turn it off again afterwards."
  type        = bool
  default     = false
}

variable "attack_data" {
  description = "Adds the tickets whose text hides instructions to the assistant, for the attack runs only. See decision 22."
  type        = bool
  default     = false
}

variable "gateway_publisher_email" {
  description = "Where API Management sends its service notifications. Set TF_VAR_gateway_publisher_email to get them; the default goes nowhere."
  type        = string
  default     = "noreply@example.com"
}

variable "gateway_tokens_per_minute" {
  description = "The most model tokens the API or the indexer may use in a minute, at the gateway."
  type        = number
  default     = 100000
}

variable "gateway_embedding_calls_per_minute" {
  description = "The most embedding calls the API or the indexer may make in a minute, at the gateway. The embedding deployment's quota bounds the tokens."
  type        = number
  default     = 120
}

variable "gateway_tokens_per_day" {
  description = "The most model tokens the API or the indexer may use in a day, at the gateway: a hard stop for a session's model cost."
  type        = number
  default     = 6000000
}

variable "log_daily_cap_gb" {
  description = "The most Log Analytics and Application Insights each take in a day, in GB."
  type        = number
  default     = 0.2
}

variable "budget_amount" {
  description = "The monthly budget for the resource group, in the billing currency, with alerts at 50%, 80% and 100%."
  type        = number
  default     = 20
}

variable "branding_name" {
  description = "The chat page's name, in its header, browser tab and sign-in page. Plain text."
  type        = string
  default     = "Agentic AI on Azure"

  validation {
    condition     = length(trimspace(var.branding_name)) > 0 && length(var.branding_name) <= 60
    error_message = "branding_name must be 1 to 60 characters."
  }
}

variable "branding_footer_text" {
  description = "The footer link's text. Empty, with an empty branding_footer_url, for no link. The footer always says that this is a reference sample."
  type        = string
  default     = "Source on GitHub"

  validation {
    condition     = length(var.branding_footer_text) <= 60
    error_message = "branding_footer_text must be at most 60 characters."
  }
}

variable "branding_footer_url" {
  description = "The footer link's address: an absolute https address, without a user name or password. Empty, with an empty branding_footer_text, for no link."
  type        = string
  default     = "https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet"

  validation {
    condition     = var.branding_footer_url == "" || (length(var.branding_footer_url) <= 2048 && can(regex("^https://[^/@[:space:]]+(/[^[:space:]]*)?$", var.branding_footer_url)))
    error_message = "branding_footer_url must be an absolute https address, without a user name or password, or empty."
  }

  validation {
    condition     = (var.branding_footer_text == "") == (var.branding_footer_url == "")
    error_message = "Set both branding_footer_text and branding_footer_url, for a footer link, or leave both empty, for none."
  }
}
