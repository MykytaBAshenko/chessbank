variable "name_prefix" { type = string }
variable "resource_group_name" { type = string }
variable "log_analytics_workspace_id" { type = string }
variable "bank_hostname" { type = string }
variable "admin_hostname" { type = string }
variable "bank_dr_hostname" {
  type    = string
  default = ""
}
variable "waf_mode" {
  type        = string
  description = "Azure WAF policy mode: Prevention (block) or Detection (log only)."
  default     = "Prevention"

  validation {
    condition     = contains(["Prevention", "Detection"], var.waf_mode)
    error_message = "waf_mode must be Prevention or Detection."
  }
}
variable "tags" { type = map(string) }

locals {
  waf_policy_name = substr(replace("${var.name_prefix}wafpolicy", "-", ""), 0, 128)
}

resource "azurerm_cdn_frontdoor_profile" "main" {
  name                = "${var.name_prefix}-fd"
  resource_group_name = var.resource_group_name
  sku_name            = "Premium_AzureFrontDoor"
  tags                = var.tags
}

resource "azurerm_cdn_frontdoor_firewall_policy" "waf" {
  name                              = local.waf_policy_name
  resource_group_name               = var.resource_group_name
  sku_name                          = azurerm_cdn_frontdoor_profile.main.sku_name
  enabled                           = true
  mode                              = var.waf_mode
  redirect_url                      = "https://${var.bank_hostname}/"
  custom_block_response_status_code = 403
  custom_block_response_body        = base64encode("Request blocked by ChessBank Azure WAF.")
  request_body_check_enabled        = true
  tags                              = var.tags

  managed_rule {
    type    = "Microsoft_DefaultRuleSet"
    version = "2.1"
    action  = "Block"
  }

  managed_rule {
    type    = "Microsoft_BotManagerRuleSet"
    version = "1.0"
    action  = "Block"
  }

  custom_rule {
    name                           = "RateLimitAuthEndpoints"
    enabled                        = true
    priority                       = 100
    rate_limit_duration_in_minutes = 1
    rate_limit_threshold           = 60
    type                           = "RateLimitRule"
    action                         = "Block"

    match_condition {
      match_variable     = "RequestUri"
      operator           = "Contains"
      negation_condition = false
      match_values       = ["/api/auth/login", "/api/auth/register"]
    }
  }

  custom_rule {
    name                           = "RateLimitBalanceApi"
    enabled                        = true
    priority                       = 110
    rate_limit_duration_in_minutes = 1
    rate_limit_threshold           = 120
    type                           = "RateLimitRule"
    action                         = "Block"

    match_condition {
      match_variable     = "RequestUri"
      operator           = "Contains"
      negation_condition = false
      match_values       = ["/api/balance/"]
    }
  }

  custom_rule {
    name     = "BlockSuspiciousProbes"
    enabled  = true
    priority = 120
    type     = "MatchRule"
    action   = "Block"

    match_condition {
      match_variable     = "RequestUri"
      operator           = "Contains"
      negation_condition = false
      transforms         = ["Lowercase"]
      match_values       = [".env", "wp-admin", "wp-login", "phpmyadmin"]
    }
  }
}

resource "azurerm_cdn_frontdoor_endpoint" "bank" {
  name                     = "${var.name_prefix}-bank-ep"
  cdn_frontdoor_profile_id = azurerm_cdn_frontdoor_profile.main.id
  tags                     = var.tags
}

resource "azurerm_cdn_frontdoor_endpoint" "admin" {
  name                     = "${var.name_prefix}-admin-ep"
  cdn_frontdoor_profile_id = azurerm_cdn_frontdoor_profile.main.id
  tags                     = var.tags
}

resource "azurerm_cdn_frontdoor_origin_group" "bank" {
  name                     = "bank-origin-group"
  cdn_frontdoor_profile_id = azurerm_cdn_frontdoor_profile.main.id
  session_affinity_enabled = false

  load_balancing {
    sample_size                 = 4
    successful_samples_required = 3
  }

  health_probe {
    path                = "/"
    request_type        = "HEAD"
    protocol            = "Https"
    interval_in_seconds = 60
  }
}

resource "azurerm_cdn_frontdoor_origin" "bank_primary" {
  name                           = "bank-primary"
  cdn_frontdoor_origin_group_id  = azurerm_cdn_frontdoor_origin_group.bank.id
  enabled                        = true
  certificate_name_check_enabled = true
  host_name                      = var.bank_hostname
  origin_host_header             = var.bank_hostname
  http_port                      = 80
  https_port                     = 443
  priority                       = 1
  weight                         = 1000
}

resource "azurerm_cdn_frontdoor_origin" "bank_dr" {
  count                          = var.bank_dr_hostname != "" ? 1 : 0
  name                           = "bank-dr"
  cdn_frontdoor_origin_group_id  = azurerm_cdn_frontdoor_origin_group.bank.id
  enabled                        = true
  certificate_name_check_enabled = true
  host_name                      = var.bank_dr_hostname
  origin_host_header             = var.bank_dr_hostname
  http_port                      = 80
  https_port                     = 443
  priority                       = 2
  weight                         = 1000
}

resource "azurerm_cdn_frontdoor_origin_group" "admin" {
  name                     = "admin-origin-group"
  cdn_frontdoor_profile_id = azurerm_cdn_frontdoor_profile.main.id
  session_affinity_enabled = false

  load_balancing {
    sample_size                 = 4
    successful_samples_required = 3
  }

  health_probe {
    path                = "/"
    request_type        = "HEAD"
    protocol            = "Https"
    interval_in_seconds = 60
  }
}

resource "azurerm_cdn_frontdoor_origin" "admin_primary" {
  name                           = "admin-primary"
  cdn_frontdoor_origin_group_id  = azurerm_cdn_frontdoor_origin_group.admin.id
  enabled                        = true
  certificate_name_check_enabled = true
  host_name                      = var.admin_hostname
  origin_host_header             = var.admin_hostname
  http_port                      = 80
  https_port                     = 443
  priority                       = 1
  weight                         = 1000
}

resource "azurerm_cdn_frontdoor_route" "bank" {
  name                          = "bank-default-route"
  cdn_frontdoor_endpoint_id     = azurerm_cdn_frontdoor_endpoint.bank.id
  cdn_frontdoor_origin_group_id = azurerm_cdn_frontdoor_origin_group.bank.id
  cdn_frontdoor_origin_ids = compact([
    azurerm_cdn_frontdoor_origin.bank_primary.id,
    var.bank_dr_hostname != "" ? azurerm_cdn_frontdoor_origin.bank_dr[0].id : ""
  ])
  supported_protocols    = ["Http", "Https"]
  patterns_to_match      = ["/*"]
  forwarding_protocol    = "HttpsOnly"
  link_to_default_domain = true
  https_redirect_enabled = true
}

resource "azurerm_cdn_frontdoor_route" "admin" {
  name                          = "admin-default-route"
  cdn_frontdoor_endpoint_id     = azurerm_cdn_frontdoor_endpoint.admin.id
  cdn_frontdoor_origin_group_id = azurerm_cdn_frontdoor_origin_group.admin.id
  cdn_frontdoor_origin_ids      = [azurerm_cdn_frontdoor_origin.admin_primary.id]
  supported_protocols           = ["Http", "Https"]
  patterns_to_match             = ["/*"]
  forwarding_protocol           = "HttpsOnly"
  link_to_default_domain        = true
  https_redirect_enabled        = true
}

resource "azurerm_cdn_frontdoor_security_policy" "waf" {
  name                     = "${var.name_prefix}-waf-sec-policy"
  cdn_frontdoor_profile_id = azurerm_cdn_frontdoor_profile.main.id

  security_policies {
    firewall {
      cdn_frontdoor_firewall_policy_id = azurerm_cdn_frontdoor_firewall_policy.waf.id

      association {
        domain {
          cdn_frontdoor_domain_id = azurerm_cdn_frontdoor_endpoint.bank.id
        }
        domain {
          cdn_frontdoor_domain_id = azurerm_cdn_frontdoor_endpoint.admin.id
        }
        patterns_to_match = ["/*"]
      }
    }
  }
}

resource "azurerm_monitor_diagnostic_setting" "frontdoor" {
  name                       = "${var.name_prefix}-fd-waf-diag"
  target_resource_id         = azurerm_cdn_frontdoor_profile.main.id
  log_analytics_workspace_id = var.log_analytics_workspace_id

  enabled_log {
    category = "FrontDoorAccessLog"
  }

  enabled_log {
    category = "FrontDoorWebApplicationFirewallLog"
  }

  enabled_log {
    category = "FrontDoorHealthProbeLog"
  }
}

output "frontdoor_profile_id" { value = azurerm_cdn_frontdoor_profile.main.id }
output "waf_policy_id" { value = azurerm_cdn_frontdoor_firewall_policy.waf.id }
output "bank_waf_url" { value = "https://${azurerm_cdn_frontdoor_endpoint.bank.host_name}" }
output "admin_waf_url" { value = "https://${azurerm_cdn_frontdoor_endpoint.admin.host_name}" }
