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

resource "azurerm_resource_group" "main" {
  name     = var.resource_group_name
  location = var.location
  tags     = local.tags
}

resource "random_password" "jwt" {
  length  = 64
  special = false
}

locals {
  name_prefix = "chessbankaks"
  tags = {
    project      = "chessbank"
    environment  = "prod-aks"
    orchestrator = "kubernetes"
    managed_by   = "terraform"
  }
}

module "networking" {
  source              = "../../modules/networking"
  name_prefix         = local.name_prefix
  location            = azurerm_resource_group.main.location
  resource_group_name = azurerm_resource_group.main.name
  vnet_cidr           = "10.30.0.0/16"
  enable_private_db   = false
  enable_aks_subnet   = true
  tags                = local.tags
}

module "security" {
  source                   = "../../modules/security"
  name_prefix              = local.name_prefix
  location                 = azurerm_resource_group.main.location
  resource_group_name      = azurerm_resource_group.main.name
  purge_protection_enabled = true
  tags                     = local.tags
}

module "database" {
  source                = "../../modules/database"
  name_prefix           = local.name_prefix
  location              = var.postgres_location
  resource_group_name   = azurerm_resource_group.main.name
  sku_name              = "B_Standard_B1ms"
  storage_mb            = 32768
  enable_ha             = false
  backup_retention_days = 7
  geo_redundant_backup  = false
  enable_private_db     = false
  tags                  = local.tags
}

module "messaging" {
  source                 = "../../modules/messaging"
  name_prefix            = local.name_prefix
  location               = azurerm_resource_group.main.location
  resource_group_name    = azurerm_resource_group.main.name
  auto_inflate_enabled   = true
  max_throughput_units   = 8
  message_retention_days = 7
  tags                   = local.tags
}

module "storage_ai" {
  source              = "../../modules/storage_ai"
  name_prefix         = local.name_prefix
  location            = azurerm_resource_group.main.location
  resource_group_name = azurerm_resource_group.main.name
  storage_replication = "LRS"
  vision_sku          = "S1"
  tags                = local.tags
}

module "aks" {
  source                        = "../../modules/aks"
  name_prefix                   = local.name_prefix
  dns_prefix                    = "chessbankaks"
  location                      = azurerm_resource_group.main.location
  resource_group_name           = azurerm_resource_group.main.name
  aks_subnet_id                 = module.networking.aks_subnet_id
  vnet_id                       = module.networking.vnet_id
  log_analytics_workspace_id    = module.security.log_analytics_workspace_id
  managed_identity_id           = module.security.managed_identity_id
  managed_identity_principal_id = module.security.managed_identity_principal_id
  acr_sku                       = "Basic"
  sku_tier                      = "Free"
  node_vm_size                  = var.node_vm_size
  node_min_count                = var.node_min_count
  node_max_count                = var.node_max_count
  node_zones                    = ["1", "2"]
  authorized_ip_ranges          = var.authorized_ip_ranges
  enable_role_assignments       = var.enable_role_assignments
  acr_admin_enabled             = !var.enable_role_assignments
  tags                          = local.tags
}

resource "azurerm_role_assignment" "kv_csi_secrets_user" {
  count                = var.enable_role_assignments ? 1 : 0
  scope                = module.security.key_vault_id
  role_definition_name = "Key Vault Secrets User"
  principal_id         = module.aks.key_vault_secrets_identity_object_id
}

resource "azurerm_monitor_diagnostic_setting" "aks_control_plane" {
  name                       = "${local.name_prefix}-aks-diag"
  target_resource_id         = module.aks.cluster_id
  log_analytics_workspace_id = module.security.log_analytics_workspace_id

  enabled_log { category = "cluster-autoscaler" }
  enabled_log { category = "guard" }
}

module "monitoring" {
  source              = "../../modules/monitoring"
  name_prefix         = local.name_prefix
  resource_group_name = azurerm_resource_group.main.name
  postgres_server_id  = module.database.server_id
  alert_email         = var.alert_email
  tags                = local.tags
}

module "waf" {
  count                      = var.enable_waf ? 1 : 0
  source                     = "../../modules/waf"
  name_prefix                = local.name_prefix
  resource_group_name        = azurerm_resource_group.main.name
  log_analytics_workspace_id = module.security.log_analytics_workspace_id
  bank_hostname              = var.bank_ingress_hostname
  admin_hostname             = var.admin_ingress_hostname
  waf_mode                   = var.waf_mode
  tags                       = local.tags
}
