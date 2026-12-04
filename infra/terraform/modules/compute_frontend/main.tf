variable "name_prefix" { type = string }
variable "location" { type = string }
variable "resource_group_name" { type = string }
variable "sku_name" {
  type    = string
  default = "B1"
}
variable "bank_app_name" { type = string }
variable "admin_app_name" { type = string }
variable "acr_login_server" { type = string }
variable "acr_username" { type = string }
variable "acr_password" {
  type      = string
  sensitive = true
}
variable "image_tag" {
  type    = string
  default = "latest"
}
variable "use_bootstrap_placeholder" {
  type    = bool
  default = true
}
variable "gateway_fqdn" { type = string }
variable "enable_autoscale" {
  type    = bool
  default = false
}
variable "enable_dr_secondary" {
  type    = bool
  default = false
}
variable "dr_location" {
  type    = string
  default = "northeurope"
}
variable "use_container_apps_frontend" {
  type    = bool
  default = false
}
variable "container_app_environment_id" {
  type    = string
  default = ""
}
variable "tags" { type = map(string) }

resource "azurerm_service_plan" "web" {
  count               = var.use_container_apps_frontend ? 0 : 1
  name                = "${var.name_prefix}-asp"
  resource_group_name = var.resource_group_name
  location            = var.location
  os_type             = "Linux"
  sku_name            = var.sku_name
  tags                = var.tags
}

resource "azurerm_monitor_autoscale_setting" "web" {
  count               = !var.use_container_apps_frontend && var.enable_autoscale ? 1 : 0
  name                = "${var.name_prefix}-asp-autoscale"
  resource_group_name = var.resource_group_name
  location            = var.location
  target_resource_id  = azurerm_service_plan.web[0].id
  tags                = var.tags

  profile {
    name = "cpu-80"
    capacity {
      default = 1
      minimum = 1
      maximum = 3
    }
    rule {
      metric_trigger {
        metric_name        = "CpuPercentage"
        metric_resource_id = azurerm_service_plan.web[0].id
        time_grain         = "PT1M"
        statistic          = "Average"
        time_window        = "PT5M"
        time_aggregation   = "Average"
        operator           = "GreaterThan"
        threshold          = 80
      }
      scale_action {
        direction = "Increase"
        type      = "ChangeCount"
        value     = "1"
        cooldown  = "PT5M"
      }
    }
    rule {
      metric_trigger {
        metric_name        = "CpuPercentage"
        metric_resource_id = azurerm_service_plan.web[0].id
        time_grain         = "PT1M"
        statistic          = "Average"
        time_window        = "PT5M"
        time_aggregation   = "Average"
        operator           = "LessThan"
        threshold          = 30
      }
      scale_action {
        direction = "Decrease"
        type      = "ChangeCount"
        value     = "1"
        cooldown  = "PT5M"
      }
    }
  }
}

resource "azurerm_linux_web_app" "bank" {
  count               = var.use_container_apps_frontend ? 0 : 1
  name                = var.bank_app_name
  resource_group_name = var.resource_group_name
  location            = var.location
  service_plan_id     = azurerm_service_plan.web[0].id
  https_only          = true
  tags                = var.tags

  site_config {
    always_on           = var.sku_name != "F1"
    minimum_tls_version = "1.2"

    application_stack {
      docker_image_name        = var.use_bootstrap_placeholder ? "nginxinc/nginx-unprivileged:1.27-alpine" : "chessbank-bank-app:${var.image_tag}"
      docker_registry_url      = var.use_bootstrap_placeholder ? "https://index.docker.io" : "https://${var.acr_login_server}"
      docker_registry_username = var.use_bootstrap_placeholder ? null : var.acr_username
      docker_registry_password = var.use_bootstrap_placeholder ? null : var.acr_password
    }
  }

  app_settings = {
    WEBSITES_PORT    = "8080"
    GATEWAY_UPSTREAM = "https://${var.gateway_fqdn}"
    NGINX_RESOLVER   = "168.63.129.16"
  }
}

resource "azurerm_linux_web_app" "admin" {
  count               = var.use_container_apps_frontend ? 0 : 1
  name                = var.admin_app_name
  resource_group_name = var.resource_group_name
  location            = var.location
  service_plan_id     = azurerm_service_plan.web[0].id
  https_only          = true
  tags                = var.tags

  site_config {
    always_on           = var.sku_name != "F1"
    minimum_tls_version = "1.2"

    application_stack {
      docker_image_name        = var.use_bootstrap_placeholder ? "nginxinc/nginx-unprivileged:1.27-alpine" : "chessbank-admin-app:${var.image_tag}"
      docker_registry_url      = var.use_bootstrap_placeholder ? "https://index.docker.io" : "https://${var.acr_login_server}"
      docker_registry_username = var.use_bootstrap_placeholder ? null : var.acr_username
      docker_registry_password = var.use_bootstrap_placeholder ? null : var.acr_password
    }
  }

  app_settings = {
    WEBSITES_PORT    = "8080"
    GATEWAY_UPSTREAM = "https://${var.gateway_fqdn}"
    NGINX_RESOLVER   = "168.63.129.16"
  }
}

# Multi-region DR standby plan & Bank Web App (enabled in prod)
resource "azurerm_service_plan" "web_dr" {
  count               = var.enable_dr_secondary ? 1 : 0
  name                = "${var.name_prefix}-dr-asp"
  resource_group_name = var.resource_group_name
  location            = var.dr_location
  os_type             = "Linux"
  sku_name            = "B1"
  tags                = merge(var.tags, { Role = "DisasterRecovery" })
}

resource "azurerm_linux_web_app" "bank_dr" {
  count               = var.enable_dr_secondary ? 1 : 0
  name                = "${var.bank_app_name}-dr"
  resource_group_name = var.resource_group_name
  location            = var.dr_location
  service_plan_id     = azurerm_service_plan.web_dr[0].id
  https_only          = true
  tags                = merge(var.tags, { Role = "DisasterRecovery" })

  site_config {
    always_on           = true
    minimum_tls_version = "1.2"

    application_stack {
      docker_image_name        = var.use_bootstrap_placeholder ? "nginxinc/nginx-unprivileged:1.27-alpine" : "chessbank-bank-app:${var.image_tag}"
      docker_registry_url      = var.use_bootstrap_placeholder ? "https://index.docker.io" : "https://${var.acr_login_server}"
      docker_registry_username = var.use_bootstrap_placeholder ? null : var.acr_username
      docker_registry_password = var.use_bootstrap_placeholder ? null : var.acr_password
    }
  }

  app_settings = {
    WEBSITES_PORT    = "8080"
    GATEWAY_UPSTREAM = "https://${var.gateway_fqdn}"
    NGINX_RESOLVER   = "168.63.129.16"
  }
}

locals {
  aca_frontends = var.use_container_apps_frontend ? {
    bank = {
      name  = "${var.name_prefix}-bank-app"
      image = "chessbank-bank-app:${var.image_tag}"
    }
    admin = {
      name  = "${var.name_prefix}-admin-app"
      image = "chessbank-admin-app:${var.image_tag}"
    }
  } : {}
}

resource "azurerm_container_app" "frontend_aca" {
  for_each                     = local.aca_frontends
  name                         = each.value.name
  container_app_environment_id = var.container_app_environment_id
  resource_group_name          = var.resource_group_name
  revision_mode                = "Single"
  tags                         = var.tags

  dynamic "registry" {
    for_each = var.use_bootstrap_placeholder ? [] : [1]
    content {
      server               = var.acr_login_server
      username             = var.acr_username
      password_secret_name = "acr-password"
    }
  }

  dynamic "secret" {
    for_each = var.use_bootstrap_placeholder ? [] : [1]
    content {
      name  = "acr-password"
      value = var.acr_password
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

    container {
      name   = each.key
      image  = var.use_bootstrap_placeholder ? "mcr.microsoft.com/azuredocs/containerapps-helloworld:latest" : "${var.acr_login_server}/${each.value.image}"
      cpu    = 0.25
      memory = "0.5Gi"

      env {
        name  = "GATEWAY_UPSTREAM"
        value = "https://${var.gateway_fqdn}"
      }
      env {
        name  = "NGINX_RESOLVER"
        value = "168.63.129.16"
      }
    }
  }
}

output "bank_app_url" {
  value = var.use_container_apps_frontend ? "https://${azurerm_container_app.frontend_aca["bank"].ingress[0].fqdn}" : "https://${azurerm_linux_web_app.bank[0].default_hostname}"
}
output "admin_app_url" {
  value = var.use_container_apps_frontend ? "https://${azurerm_container_app.frontend_aca["admin"].ingress[0].fqdn}" : "https://${azurerm_linux_web_app.admin[0].default_hostname}"
}
output "bank_hostname" {
  value = var.use_container_apps_frontend ? azurerm_container_app.frontend_aca["bank"].ingress[0].fqdn : azurerm_linux_web_app.bank[0].default_hostname
}
output "admin_hostname" {
  value = var.use_container_apps_frontend ? azurerm_container_app.frontend_aca["admin"].ingress[0].fqdn : azurerm_linux_web_app.admin[0].default_hostname
}
output "bank_app_name" {
  value = var.use_container_apps_frontend ? azurerm_container_app.frontend_aca["bank"].name : azurerm_linux_web_app.bank[0].name
}
output "admin_app_name" {
  value = var.use_container_apps_frontend ? azurerm_container_app.frontend_aca["admin"].name : azurerm_linux_web_app.admin[0].name
}
output "bank_dr_url" { value = var.enable_dr_secondary ? "https://${azurerm_linux_web_app.bank_dr[0].default_hostname}" : null }
output "bank_dr_hostname" { value = var.enable_dr_secondary ? azurerm_linux_web_app.bank_dr[0].default_hostname : "" }
