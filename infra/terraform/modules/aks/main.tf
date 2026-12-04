variable "name_prefix" { type = string }
variable "dns_prefix" { type = string }
variable "location" { type = string }
variable "resource_group_name" { type = string }
variable "aks_subnet_id" { type = string }
variable "vnet_id" { type = string }
variable "log_analytics_workspace_id" { type = string }
variable "managed_identity_id" { type = string }
variable "managed_identity_principal_id" { type = string }
variable "acr_sku" {
  type    = string
  default = "Basic"
}
variable "sku_tier" {
  type    = string
  default = "Free"
}
variable "node_vm_size" {
  type    = string
  default = "Standard_D2s_v5"
}
variable "enable_role_assignments" {
  type    = bool
  default = true
}
variable "acr_admin_enabled" {
  type    = bool
  default = false
}
variable "node_min_count" {
  type    = number
  default = 1
}
variable "node_max_count" {
  type    = number
  default = 4
}
variable "node_zones" {
  type    = list(string)
  default = []
}
variable "kubernetes_version" {
  type    = string
  default = null
}
variable "service_cidr" {
  type    = string
  default = "10.240.0.0/16"
}
variable "dns_service_ip" {
  type    = string
  default = "10.240.0.10"
}
variable "authorized_ip_ranges" {
  type    = list(string)
  default = ["0.0.0.0/0"]
}
variable "tags" { type = map(string) }

resource "random_string" "acr_suffix" {
  length  = 5
  upper   = false
  special = false
}

locals {
  acr_name = substr(replace("${var.name_prefix}aksacr${random_string.acr_suffix.result}", "-", ""), 0, 50)
}

resource "azurerm_container_registry" "main" {
  name                = local.acr_name
  resource_group_name = var.resource_group_name
  location            = var.location
  sku                 = var.acr_sku
  admin_enabled       = var.acr_admin_enabled
  tags                = var.tags
}

resource "azurerm_role_assignment" "aks_subnet_network" {
  count                = var.enable_role_assignments ? 1 : 0
  scope                = var.vnet_id
  role_definition_name = "Network Contributor"
  principal_id         = var.managed_identity_principal_id
}

resource "azurerm_kubernetes_cluster" "main" {
  name                              = "${var.name_prefix}-aks"
  location                          = var.location
  resource_group_name               = var.resource_group_name
  dns_prefix                        = var.dns_prefix
  kubernetes_version                = var.kubernetes_version
  sku_tier                          = var.sku_tier
  role_based_access_control_enabled = true
  oidc_issuer_enabled               = true
  workload_identity_enabled         = true
  local_account_disabled            = false
  tags                              = var.tags

  default_node_pool {
    name                        = "system"
    vm_size                     = var.node_vm_size
    auto_scaling_enabled        = true
    min_count                   = var.node_min_count
    max_count                   = var.node_max_count
    vnet_subnet_id              = var.enable_role_assignments ? var.aks_subnet_id : null
    zones                       = length(var.node_zones) > 0 ? var.node_zones : null
    os_disk_size_gb             = 64
    max_pods                    = 110
    temporary_name_for_rotation = "sysrot"

    upgrade_settings {
      max_surge = "10%"
    }
  }

  identity {
    type         = var.enable_role_assignments ? "UserAssigned" : "SystemAssigned"
    identity_ids = var.enable_role_assignments ? [var.managed_identity_id] : null
  }

  network_profile {
    network_plugin    = "azure"
    network_policy    = "azure"
    load_balancer_sku = "standard"
    service_cidr      = var.service_cidr
    dns_service_ip    = var.dns_service_ip
  }

  api_server_access_profile {
    authorized_ip_ranges = var.authorized_ip_ranges
  }

  oms_agent {
    log_analytics_workspace_id      = var.log_analytics_workspace_id
    msi_auth_for_monitoring_enabled = true
  }

  monitor_metrics {}

  key_vault_secrets_provider {
    secret_rotation_enabled = true
  }

  auto_scaler_profile {
    balance_similar_node_groups = true
    scale_down_delay_after_add  = "10m"
    scale_down_unneeded         = "10m"
  }

  lifecycle {
    ignore_changes = [default_node_pool[0].node_count]
  }

  depends_on = [azurerm_role_assignment.aks_subnet_network]
}

resource "azurerm_role_assignment" "aks_acr_pull" {
  count                = var.enable_role_assignments ? 1 : 0
  scope                = azurerm_container_registry.main.id
  role_definition_name = "AcrPull"
  principal_id         = azurerm_kubernetes_cluster.main.kubelet_identity[0].object_id
}

output "cluster_id" { value = azurerm_kubernetes_cluster.main.id }
output "cluster_name" { value = azurerm_kubernetes_cluster.main.name }
output "kubelet_identity_object_id" { value = azurerm_kubernetes_cluster.main.kubelet_identity[0].object_id }
output "oidc_issuer_url" { value = azurerm_kubernetes_cluster.main.oidc_issuer_url }
output "acr_id" { value = azurerm_container_registry.main.id }
output "acr_name" { value = azurerm_container_registry.main.name }
output "acr_login_server" { value = azurerm_container_registry.main.login_server }
output "acr_admin_username" {
  value = var.acr_admin_enabled ? azurerm_container_registry.main.admin_username : null
}
output "acr_admin_password" {
  value     = var.acr_admin_enabled ? azurerm_container_registry.main.admin_password : null
  sensitive = true
}
output "key_vault_secrets_identity_object_id" {
  value = azurerm_kubernetes_cluster.main.key_vault_secrets_provider[0].secret_identity[0].object_id
}
