variable "name_prefix" { type = string }
variable "location" { type = string }
variable "resource_group_name" { type = string }
variable "sku_name" { type = string }
variable "storage_mb" {
  type    = number
  default = 32768
}
variable "backup_retention_days" {
  type    = number
  default = 7
}
variable "geo_redundant_backup" {
  type    = bool
  default = false
}
variable "enable_ha" {
  type    = bool
  default = false
}
variable "enable_private_db" {
  type    = bool
  default = false
}
variable "delegated_subnet_id" {
  type    = string
  default = null
}
variable "private_dns_zone_id" {
  type    = string
  default = null
}
variable "admin_username" {
  type    = string
  default = "chessbankadmin"
}
variable "tags" { type = map(string) }

resource "random_password" "pg" {
  length           = 24
  special          = true
  override_special = "!@#%^&*-_"
}

resource "random_string" "pg_suffix" {
  length  = 5
  upper   = false
  special = false
  keepers = {
    location = var.location
  }
}

resource "azurerm_postgresql_flexible_server" "main" {
  name                          = "${var.name_prefix}-pg-${random_string.pg_suffix.result}"
  resource_group_name           = var.resource_group_name
  location                      = var.location
  version                       = "16"
  administrator_login           = var.admin_username
  administrator_password        = random_password.pg.result
  sku_name                      = var.sku_name
  storage_mb                    = var.storage_mb
  backup_retention_days         = var.backup_retention_days
  geo_redundant_backup_enabled  = var.geo_redundant_backup
  zone                          = var.enable_ha ? "1" : null
  public_network_access_enabled = !var.enable_private_db
  delegated_subnet_id           = var.enable_private_db ? var.delegated_subnet_id : null
  private_dns_zone_id           = var.enable_private_db ? var.private_dns_zone_id : null
  tags                          = var.tags

  dynamic "high_availability" {
    for_each = var.enable_ha ? [1] : []
    content {
      mode                      = "ZoneRedundant"
      standby_availability_zone = "2"
    }
  }

  lifecycle {
    ignore_changes = [zone]
  }
}

resource "azurerm_postgresql_flexible_server_firewall_rule" "allow_azure" {
  count            = var.enable_private_db ? 0 : 1
  name             = "AllowAzureServices"
  server_id        = azurerm_postgresql_flexible_server.main.id
  start_ip_address = "0.0.0.0"
  end_ip_address   = "0.0.0.0"
}

locals {
  databases = toset([
    "chessbank_users",
    "chessbank_balances",
    "chessbank_transactions",
    "chessbank_cheatcodes",
    "chessbank_notifications",
    "chessbank_social"
  ])
}

resource "azurerm_postgresql_flexible_server_database" "dbs" {
  for_each  = local.databases
  name      = each.key
  server_id = azurerm_postgresql_flexible_server.main.id
  collation = "en_US.utf8"
  charset   = "UTF8"
}

output "fqdn" { value = azurerm_postgresql_flexible_server.main.fqdn }
output "admin_username" { value = var.admin_username }
output "admin_password" {
  value     = random_password.pg.result
  sensitive = true
}
output "server_id" { value = azurerm_postgresql_flexible_server.main.id }
