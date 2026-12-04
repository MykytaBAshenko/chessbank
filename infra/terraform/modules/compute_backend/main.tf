variable "name_prefix" { type = string }
variable "location" { type = string }
variable "resource_group_name" { type = string }
variable "environment_name" { type = string }
variable "seed_environment" { type = string }
variable "acr_sku" {
  type    = string
  default = "Basic"
}
variable "image_tag" {
  type    = string
  default = "latest"
}
variable "use_bootstrap_placeholder" {
  type    = bool
  default = true
}
variable "log_analytics_workspace_id" { type = string }
variable "subnet_id" { type = string }
variable "postgres_fqdn" { type = string }
variable "postgres_admin_user" { type = string }
variable "postgres_admin_password" {
  type      = string
  sensitive = true
}
variable "kafka_bootstrap_servers" { type = string }
variable "kafka_sasl_password" {
  type      = string
  sensitive = true
}
variable "storage_connection_string" {
  type      = string
  sensitive = true
}
variable "vision_endpoint" { type = string }
variable "vision_key" {
  type      = string
  sensitive = true
}
variable "aws_ai_verify_endpoint" {
  type    = string
  default = ""
}
variable "aws_ai_verify_api_key" {
  type      = string
  sensitive = true
  default   = ""
}
variable "jwt_signing_key" {
  type      = string
  sensitive = true
}
variable "auth_provider" {
  type    = string
  default = "LocalJwt"
}
variable "okta_authority" {
  type    = string
  default = ""
}
variable "okta_audience" {
  type    = string
  default = "chessbank-api"
}
variable "allowed_origins" {
  type = list(string)
}
variable "use_container_apps_frontend" {
  type    = bool
  default = false
}
variable "tags" { type = map(string) }

resource "random_string" "acr_suffix" {
  length  = 5
  upper   = false
  special = false
}

resource "azurerm_container_registry" "acr" {
  name                = substr("${replace(var.name_prefix, "-", "")}acr${random_string.acr_suffix.result}", 0, 50)
  resource_group_name = var.resource_group_name
  location            = var.location
  sku                 = var.acr_sku
  admin_enabled       = true
  tags                = var.tags
}

resource "azurerm_container_app_environment" "env" {
  name                       = "${var.name_prefix}-cae"
  location                   = var.location
  resource_group_name        = var.resource_group_name
  log_analytics_workspace_id = var.log_analytics_workspace_id
  infrastructure_subnet_id   = var.subnet_id
  tags                       = var.tags
}

locals {
  asp_env   = var.environment_name == "prod" ? "Production" : "Development"
  jwt_iss   = "https://chessbank-${var.environment_name}.azurewebsites.net"
  pg_prefix = "Host=${var.postgres_fqdn};Port=5432;Ssl Mode=Require;Trust Server Certificate=true;Username=${var.postgres_admin_user};Password=${var.postgres_admin_password}"
  effective_origins = var.use_container_apps_frontend ? [
    "https://${var.name_prefix}-bank-app.${azurerm_container_app_environment.env.default_domain}",
    "https://${var.name_prefix}-admin-app.${azurerm_container_app_environment.env.default_domain}"
  ] : var.allowed_origins

  common_env = {
    ASPNETCORE_ENVIRONMENT  = local.asp_env
    SEED_ENVIRONMENT        = var.seed_environment
    Kafka__BootstrapServers = var.kafka_bootstrap_servers
    Kafka__SecurityProtocol = "SaslSsl"
    Kafka__SaslUsername     = "$ConnectionString"
    Kafka__SaslPassword     = var.kafka_sasl_password
    Auth__Provider          = var.auth_provider
    Auth__Issuer            = local.jwt_iss
    Auth__Audience          = var.okta_audience
    Auth__SigningKey        = var.jwt_signing_key
    Auth__Authority         = var.okta_authority
    Cors__AllowedOrigins__0 = local.effective_origins[0]
    Cors__AllowedOrigins__1 = length(local.effective_origins) > 1 ? local.effective_origins[1] : local.effective_origins[0]
  }

  backend_services = {
    "user-management" = {
      image_repo = "chessbank-user-management-service"
      env = merge(local.common_env, {
        ConnectionStrings__UsersDb = "${local.pg_prefix};Database=chessbank_users"
      })
    }
    "notification" = {
      image_repo = "chessbank-notification-service"
      env = merge(local.common_env, {
        ConnectionStrings__NotificationsDb = "${local.pg_prefix};Database=chessbank_notifications"
      })
    }
    "verification" = {
      image_repo = "chessbank-verification-service"
      env = merge(local.common_env, {
        ConnectionStrings__UsersDb     = "${local.pg_prefix};Database=chessbank_users"
        AzureStorage__ConnectionString = var.storage_connection_string
        AzureStorage__ContainerName    = "identity-documents"
        AzureAiVision__Endpoint        = var.vision_endpoint
        AzureAiVision__Key             = var.vision_key
        AwsAiVerify__Endpoint          = var.aws_ai_verify_endpoint
        AwsAiVerify__ApiKey            = var.aws_ai_verify_api_key
      })
    }
    "balance" = {
      image_repo = "chessbank-balance-service"
      env = merge(local.common_env, {
        ConnectionStrings__BalancesDb     = "${local.pg_prefix};Database=chessbank_balances"
        ConnectionStrings__TransactionsDb = "${local.pg_prefix};Database=chessbank_transactions"
        ConnectionStrings__CheatcodesDb   = "${local.pg_prefix};Database=chessbank_cheatcodes"
      })
    }
    "chat" = {
      image_repo = "chessbank-chat-service"
      env = merge(local.common_env, {
        ConnectionStrings__SocialDb = "${local.pg_prefix};Database=chessbank_social"
      })
    }
    "chess-room" = {
      image_repo = "chessbank-chess-room-service"
      env = merge(local.common_env, {
        ConnectionStrings__SocialDb = "${local.pg_prefix};Database=chessbank_social"
        Services__BalanceUrl        = "https://${var.name_prefix}-balance.internal.${azurerm_container_app_environment.env.default_domain}"
      })
    }
    "friendship" = {
      image_repo = "chessbank-friendship-service"
      env = merge(local.common_env, {
        ConnectionStrings__SocialDb = "${local.pg_prefix};Database=chessbank_social"
      })
    }
    "admin-management" = {
      image_repo = "chessbank-admin-management-service"
      env = merge(local.common_env, {
        ConnectionStrings__UsersDb = "${local.pg_prefix};Database=chessbank_users"
        Services__UserUrl          = "https://${var.name_prefix}-user-management.internal.${azurerm_container_app_environment.env.default_domain}"
        Services__BalanceUrl       = "https://${var.name_prefix}-balance.internal.${azurerm_container_app_environment.env.default_domain}"
        Services__VerificationUrl  = "https://${var.name_prefix}-verification.internal.${azurerm_container_app_environment.env.default_domain}"
        Services__NotificationUrl  = "https://${var.name_prefix}-notification.internal.${azurerm_container_app_environment.env.default_domain}"
        Services__ChatUrl          = "https://${var.name_prefix}-chat.internal.${azurerm_container_app_environment.env.default_domain}"
        Services__ChessUrl         = "https://${var.name_prefix}-chess-room.internal.${azurerm_container_app_environment.env.default_domain}"
        Services__FriendshipUrl    = "https://${var.name_prefix}-friendship.internal.${azurerm_container_app_environment.env.default_domain}"
      })
    }
  }
}

resource "azurerm_container_app" "services" {
  for_each                     = local.backend_services
  name                         = "${var.name_prefix}-${each.key}"
  container_app_environment_id = azurerm_container_app_environment.env.id
  resource_group_name          = var.resource_group_name
  revision_mode                = "Single"
  tags                         = var.tags

  dynamic "registry" {
    for_each = var.use_bootstrap_placeholder ? [] : [1]
    content {
      server               = azurerm_container_registry.acr.login_server
      username             = azurerm_container_registry.acr.admin_username
      password_secret_name = "acr-password"
    }
  }

  dynamic "secret" {
    for_each = var.use_bootstrap_placeholder ? [] : [1]
    content {
      name  = "acr-password"
      value = azurerm_container_registry.acr.admin_password
    }
  }

  ingress {
    external_enabled = false
    target_port      = var.use_bootstrap_placeholder ? 80 : 8080
    transport        = "http"
    traffic_weight {
      latest_revision = true
      percentage      = 100
    }
  }

  template {
    min_replicas = 1
    max_replicas = 3

    custom_scale_rule {
      name             = "cpu-80-autoscale"
      custom_rule_type = "cpu"
      metadata = {
        type  = "Utilization"
        value = "80"
      }
    }

    container {
      name   = each.key
      image  = var.use_bootstrap_placeholder ? "mcr.microsoft.com/azuredocs/containerapps-helloworld:latest" : "${azurerm_container_registry.acr.login_server}/${each.value.image_repo}:${var.image_tag}"
      cpu    = 0.25
      memory = "0.5Gi"

      dynamic "env" {
        for_each = each.value.env
        content {
          name  = env.key
          value = env.value
        }
      }

      dynamic "liveness_probe" {
        for_each = var.use_bootstrap_placeholder ? [] : [1]
        content {
          transport = "HTTP"
          port      = 8080
          path      = "/health/live"
        }
      }
    }
  }
}

resource "azurerm_container_app" "gateway" {
  name                         = "${var.name_prefix}-gateway"
  container_app_environment_id = azurerm_container_app_environment.env.id
  resource_group_name          = var.resource_group_name
  revision_mode                = "Single"
  tags                         = var.tags

  dynamic "registry" {
    for_each = var.use_bootstrap_placeholder ? [] : [1]
    content {
      server               = azurerm_container_registry.acr.login_server
      username             = azurerm_container_registry.acr.admin_username
      password_secret_name = "acr-password"
    }
  }

  dynamic "secret" {
    for_each = var.use_bootstrap_placeholder ? [] : [1]
    content {
      name  = "acr-password"
      value = azurerm_container_registry.acr.admin_password
    }
  }

  ingress {
    external_enabled = true
    target_port      = var.use_bootstrap_placeholder ? 80 : 8080
    transport        = "http"
    traffic_weight {
      latest_revision = true
      percentage      = 100
    }
  }

  template {
    min_replicas = 1
    max_replicas = 3

    custom_scale_rule {
      name             = "cpu-80-autoscale"
      custom_rule_type = "cpu"
      metadata = {
        type  = "Utilization"
        value = "80"
      }
    }

    container {
      name   = "gateway"
      image  = var.use_bootstrap_placeholder ? "mcr.microsoft.com/azuredocs/containerapps-helloworld:latest" : "${azurerm_container_registry.acr.login_server}/chessbank-gateway:${var.image_tag}"
      cpu    = 0.25
      memory = "0.5Gi"

      env {
        name  = "NGINX_RESOLVER"
        value = "168.63.129.16"
      }
      env {
        name  = "USER_SVC_URL"
        value = "https://${azurerm_container_app.services["user-management"].ingress[0].fqdn}"
      }
      env {
        name  = "ADMIN_SVC_URL"
        value = "https://${azurerm_container_app.services["admin-management"].ingress[0].fqdn}"
      }
      env {
        name  = "NOTIF_SVC_URL"
        value = "https://${azurerm_container_app.services["notification"].ingress[0].fqdn}"
      }
      env {
        name  = "VERIFY_SVC_URL"
        value = "https://${azurerm_container_app.services["verification"].ingress[0].fqdn}"
      }
      env {
        name  = "BALANCE_SVC_URL"
        value = "https://${azurerm_container_app.services["balance"].ingress[0].fqdn}"
      }
      env {
        name  = "CHAT_SVC_URL"
        value = "https://${azurerm_container_app.services["chat"].ingress[0].fqdn}"
      }
      env {
        name  = "CHESS_SVC_URL"
        value = "https://${azurerm_container_app.services["chess-room"].ingress[0].fqdn}"
      }
      env {
        name  = "FRIENDS_SVC_URL"
        value = "https://${azurerm_container_app.services["friendship"].ingress[0].fqdn}"
      }
    }
  }
}

output "acr_login_server" { value = azurerm_container_registry.acr.login_server }
output "acr_name" { value = azurerm_container_registry.acr.name }
output "acr_admin_username" { value = azurerm_container_registry.acr.admin_username }
output "acr_admin_password" {
  value     = azurerm_container_registry.acr.admin_password
  sensitive = true
}
output "gateway_fqdn" { value = azurerm_container_app.gateway.ingress[0].fqdn }
output "container_app_environment_id" { value = azurerm_container_app_environment.env.id }
output "container_app_names" { value = concat([for k, v in azurerm_container_app.services : v.name], [azurerm_container_app.gateway.name]) }
