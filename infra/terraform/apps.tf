# The apps and jobs, from the images that .github/workflows/images.yml publishes. Every app scales to zero. The web
# app and the API have external ingress: the web app for people, the API so that API Management Basic v2, which has
# no way into an environment without a virtual network, can reach it. The web app calls the API through the gateway's
# chat API, as any other caller does. The API still needs a user's token, and keeps its own limits. The MCP server and
# Data API builder are reachable only inside the environment. Closing the API's public ingress needs the virtual
# network that the secure profile documents but doesn't build, so both profiles have it.
locals {
  app_names = { for app in ["web", "api", "mcp", "dab"] : app => "${module.naming.container_app}-${app}" }
  job_names = { for job in ["indexer", "migrator"] : job => "${module.naming.container_app_job}-${job}" }
  images    = { for name in ["web", "api", "mcp", "dab", "indexer", "migrator"] : name => "${var.image_registry}/${name}:${var.image_tag}" }

  # Addresses inside the environment. The module replaces {domain} with the environment's domain.
  mcp_host    = "${local.app_names["mcp"]}.internal.{domain}"
  dab_address = "https://${local.app_names["dab"]}.internal.{domain}"

  tenant_id = data.azurerm_client_config.current.tenant_id

  # Every .NET app and job: its own managed identity for every Azure SDK credential, and no other credential tried.
  dotnet = {
    for name in ["web", "api", "mcp", "indexer", "migrator"] : name => {
      AZURE_CLIENT_ID                       = local.identity[name].client_id
      AZURE_TOKEN_CREDENTIALS               = "ManagedIdentityCredential"
      OTEL_SERVICE_NAME                     = name
      APPLICATIONINSIGHTS_SDKSTATS_DISABLED = "true"
    }
  }

  # The apps with health endpoints answer them on a second port, which ingress never exposes.
  health = {
    ASPNETCORE_HTTP_PORTS = "8080;8081"
    Health__Port          = "8081"
  }

  # Each service accepts tokens for its own app registration and asks for tokens for the one it calls. See decision 21.
  entra = {
    for service, downstream in { web = "api", api = "mcp", mcp = "dab" } : service => {
      Auth__Mode                     = "Entra"
      Auth__TenantId                 = local.tenant_id
      Auth__ClientId                 = var.entra_client_ids[service]
      Auth__DownstreamClientId       = var.entra_client_ids[downstream]
      Auth__ManagedIdentityClientId  = local.identity[service].client_id
      KeyVault__Uri                  = module.key_vault.uri
    }
  }

  # The API and the indexer call the models through the gateway's models API.
  models = {
    ModelProvider__Provider   = "Foundry"
    ModelProvider__Endpoint   = "${local.gateway_url}/models/"
    Embedding__Model          = var.embedding_model.deployment
    Embedding__DocumentPrefix = ""
    Embedding__QueryPrefix    = ""
    KnowledgeStore__Store     = "AzureAISearch"
    KnowledgeStore__Endpoint  = module.search.endpoint
  }

  sql_connection = "Server=tcp:${module.sql.server_host},1433;Database=${module.sql.database_name};Encrypt=True;Authentication=Active Directory Managed Identity"

  apps = {
    # One web replica: the users' tokens for the API are cached in its memory, and a second replica wouldn't have them.
    (local.app_names["web"]) = {
      image        = local.images["web"]
      identity_id  = local.identity["web"].id
      external     = true
      target_port  = 8080
      max_replicas = 1
      health_port  = 8081
      env = merge(local.dotnet["web"], local.health, local.entra["web"], {
        # Container Apps ends TLS in front of the app, so the sign-in addresses must come from the forwarded headers.
        ASPNETCORE_FORWARDEDHEADERS_ENABLED = "true"
        ChatApi__BaseAddress                = "${local.gateway_url}/agents/"
        # Shown as plain text. The app checks them again when it starts.
        Branding__Name       = var.branding_name
        Branding__FooterText = var.branding_footer_text
        Branding__FooterUrl  = var.branding_footer_url
      })
    }

    (local.app_names["api"]) = {
      image        = local.images["api"]
      identity_id  = local.identity["api"].id
      external     = true
      target_port  = 8080
      max_replicas = 2
      health_port  = 8081
      env = merge(local.dotnet["api"], local.health, local.entra["api"], local.models, {
        Model__Name                            = var.chat_model.deployment
        Model__AcceptsSampling                 = "false"
        Model__ReasoningEffort                 = var.reasoning_effort
        Chat__Mode                             = var.chat_mode
        Chat__LookupRule                       = tostring(var.lookup_rule)
        ContentSafety__Provider                = "Azure"
        ContentSafety__Endpoint                = module.content_safety.endpoint
        ContentSafety__ManagedIdentityClientId = local.identity["api"].client_id
        ContentSafety__ReportChecks            = tostring(var.evaluation_session)
        Auth__AllowApplicationCallers          = tostring(var.evaluation_session)
        Limits__QuestionsPerMinute             = tostring(local.questions_per_minute)
        Limits__DailyTokens                    = tostring(var.evaluation_session ? 10000000 : var.daily_tokens)
        ConnectionStrings__cosmos              = module.cosmos.endpoint
        services__mcp__http__0                 = "https://${local.mcp_host}"
      })
    }

    (local.app_names["mcp"]) = {
      image        = local.images["mcp"]
      identity_id  = local.identity["mcp"].id
      external     = false
      target_port  = 8080
      max_replicas = 1
      health_port  = 8081
      probe_host   = local.mcp_host
      env = merge(local.dotnet["mcp"], local.health, local.entra["mcp"], {
        AllowedHosts           = local.mcp_host
        services__dab__http__0 = local.dab_address
      })
    }

    (local.app_names["dab"]) = {
      image        = local.images["dab"]
      identity_id  = local.identity["dab"].id
      external     = false
      target_port  = 5000
      max_replicas = 1
      env = {
        DAB_CONNECTION_STRING = "${local.sql_connection};User Id=${local.identity["dab"].client_id}"
        DAB_JWT_ISSUER        = "https://login.microsoftonline.com/${local.tenant_id}/v2.0"
        DAB_JWT_AUDIENCE      = var.entra_client_ids.dab
      }
    }
  }

  jobs = {
    (local.job_names["indexer"]) = {
      image           = local.images["indexer"]
      identity_id     = local.identity["indexer"].id
      timeout_seconds = 1800
      env = merge(local.dotnet["indexer"], local.models, {
        ConnectionStrings__blobs = module.storage.blob_endpoint
        Documents__Extractor     = "DocumentIntelligence"
        Documents__Endpoint      = module.document_intelligence.endpoint
      })
    }

    (local.job_names["migrator"]) = {
      image           = local.images["migrator"]
      identity_id     = local.identity["migrator"].id
      timeout_seconds = 600
      env = merge(local.dotnet["migrator"], {
        ConnectionStrings__business = "${local.sql_connection};User Id=${local.identity["migrator"].client_id}"
        Migration__SignIn           = "Entra"
        Migration__ReaderName       = local.identity["dab"].name
        Migration__ReaderClientId   = local.identity["dab"].client_id
        Migration__AttackData       = tostring(var.attack_data)
      })
    }
  }
}

module "container_apps" {
  source = "./modules/container-apps"

  environment_name           = module.naming.container_app_environment
  resource_group_name        = azurerm_resource_group.main.name
  location                   = azurerm_resource_group.main.location
  tags                       = module.tags.tags
  log_analytics_workspace_id = module.monitoring.workspace_id

  application_insights_connection_string = module.monitoring.connection_string

  apps = local.apps
  jobs = local.jobs

  # The roles first, so that an app doesn't start before it may read what it needs.
  depends_on = [azurerm_role_assignment.app, module.monitoring, module.cosmos, module.key_vault, module.content_safety]
}
