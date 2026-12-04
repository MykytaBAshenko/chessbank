terraform {
  required_version = ">= 1.6.0"
  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 4.14"
    }
    random = {
      source  = "hashicorp/random"
      version = "~> 3.6"
    }
  }
}

provider "azurerm" {
  features {
    key_vault {
      purge_soft_delete_on_destroy = false
    }
    cognitive_account {
      purge_soft_delete_on_destroy = false
    }
  }
  resource_provider_registrations = "none"
}

data "azurerm_resource_group" "existing" {
  count = var.use_existing_resource_group ? 1 : 0
  name  = var.resource_group_name
}

resource "azurerm_resource_group" "new" {
  count    = var.use_existing_resource_group ? 0 : 1
  name     = var.resource_group_name
  location = var.location
}

resource "random_password" "jwt" {
  length  = 64
  special = false
}

locals {
  name_prefix   = "cb-${var.environment_name}"
  rg_name       = var.use_existing_resource_group ? data.azurerm_resource_group.existing[0].name : azurerm_resource_group.new[0].name
  rg_location   = var.use_existing_resource_group ? data.azurerm_resource_group.existing[0].location : azurerm_resource_group.new[0].location
  effective_jwt = var.jwt_signing_key != "" ? var.jwt_signing_key : random_password.jwt.result

  tags = {
    Project     = "ChessBank"
    Environment = var.environment_name
    ManagedBy   = "Terraform"
    Compliance  = "Production"
  }
}

module "networking" {
  source              = "../../modules/networking"
  name_prefix         = local.name_prefix
  location            = var.compute_location != "" ? var.compute_location : local.rg_location
  resource_group_name = local.rg_name
  vnet_cidr           = var.vnet_cidr
  enable_private_db   = false
  tags                = local.tags
}

module "security" {
  source                   = "../../modules/security"
  name_prefix              = local.name_prefix
  location                 = local.rg_location
  resource_group_name      = local.rg_name
  purge_protection_enabled = false
  tags                     = local.tags
}

module "database" {
  source                = "../../modules/database"
  name_prefix           = local.name_prefix
  location              = var.postgres_location != "" ? var.postgres_location : local.rg_location
  resource_group_name   = local.rg_name
  sku_name              = "B_Standard_B1ms"
  storage_mb            = 32768
  backup_retention_days = 7
  geo_redundant_backup  = false
  enable_ha             = false
  enable_private_db     = false
  tags                  = local.tags
}

module "storage_ai" {
  source              = "../../modules/storage_ai"
  name_prefix         = local.name_prefix
  location            = local.rg_location
  resource_group_name = local.rg_name
  storage_replication = "LRS"
  vision_sku          = "S1"
  tags                = local.tags
}

module "messaging" {
  source                 = "../../modules/messaging"
  name_prefix            = local.name_prefix
  location               = local.rg_location
  resource_group_name    = local.rg_name
  auto_inflate_enabled   = true
  max_throughput_units   = 2
  message_retention_days = 7
  tags                   = local.tags
}

module "compute_backend" {
  source                     = "../../modules/compute_backend"
  name_prefix                = local.name_prefix
  location                   = var.compute_location != "" ? var.compute_location : local.rg_location
  resource_group_name        = local.rg_name
  environment_name           = var.environment_name
  seed_environment           = var.seed_environment
  acr_sku                    = "Basic"
  image_tag                  = var.image_tag
  use_bootstrap_placeholder  = var.use_bootstrap_placeholder
  log_analytics_workspace_id = module.security.log_analytics_workspace_id
  subnet_id                  = module.networking.container_apps_subnet_id
  postgres_fqdn              = module.database.fqdn
  postgres_admin_user        = module.database.admin_username
  postgres_admin_password    = module.database.admin_password
  kafka_bootstrap_servers    = module.messaging.bootstrap_servers
  kafka_sasl_password        = module.messaging.sasl_connection_string
  storage_connection_string  = module.storage_ai.storage_connection_string
  vision_endpoint            = module.storage_ai.vision_endpoint
  vision_key                 = module.storage_ai.vision_key
  aws_ai_verify_endpoint     = var.aws_ai_verify_endpoint
  aws_ai_verify_api_key      = var.aws_ai_verify_api_key
  jwt_signing_key            = local.effective_jwt
  auth_provider              = var.auth_provider
  okta_authority             = var.okta_authority
  allowed_origins = [
    "https://${var.bank_app_name}.azurewebsites.net",
    "https://${var.admin_app_name}.azurewebsites.net"
  ]
  tags = local.tags
}

module "compute_frontend" {
  source                    = "../../modules/compute_frontend"
  name_prefix               = local.name_prefix
  location                  = local.rg_location
  dr_location               = var.dr_location
  resource_group_name       = local.rg_name
  sku_name                  = "B1"
  bank_app_name             = var.bank_app_name
  admin_app_name            = var.admin_app_name
  acr_login_server          = module.compute_backend.acr_login_server
  acr_username              = module.compute_backend.acr_admin_username
  acr_password              = module.compute_backend.acr_admin_password
  image_tag                 = var.image_tag
  use_bootstrap_placeholder = var.use_bootstrap_placeholder
  gateway_fqdn              = module.compute_backend.gateway_fqdn
  enable_autoscale          = false
  enable_dr_secondary       = false
  tags                      = local.tags
}

module "monitoring" {
  source              = "../../modules/monitoring"
  name_prefix         = local.name_prefix
  resource_group_name = local.rg_name
  postgres_server_id  = module.database.server_id
  tags                = local.tags
}

module "waf" {
  count                      = var.enable_waf ? 1 : 0
  source                     = "../../modules/waf"
  name_prefix                = local.name_prefix
  resource_group_name        = local.rg_name
  log_analytics_workspace_id = module.security.log_analytics_workspace_id
  bank_hostname              = module.compute_frontend.bank_hostname
  admin_hostname             = module.compute_frontend.admin_hostname
  bank_dr_hostname           = module.compute_frontend.bank_dr_hostname
  waf_mode                   = var.waf_mode
  tags                       = local.tags
}
