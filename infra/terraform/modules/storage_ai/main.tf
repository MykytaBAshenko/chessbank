variable "name_prefix" { type = string }
variable "location" { type = string }
variable "resource_group_name" { type = string }
variable "storage_replication" {
  type    = string
  default = "LRS"
}
variable "vision_sku" {
  type    = string
  default = "F0"
}
variable "tags" { type = map(string) }

resource "random_string" "sa_suffix" {
  length  = 6
  upper   = false
  special = false
}

resource "azurerm_storage_account" "docs" {
  name                       = substr("${replace(var.name_prefix, "-", "")}sa${random_string.sa_suffix.result}", 0, 24)
  resource_group_name        = var.resource_group_name
  location                   = var.location
  account_tier               = "Standard"
  account_replication_type   = var.storage_replication
  min_tls_version            = "TLS1_2"
  https_traffic_only_enabled = true
  tags                       = var.tags
}

resource "azurerm_storage_container" "identity_docs" {
  name                  = "identity-documents"
  storage_account_id    = azurerm_storage_account.docs.id
  container_access_type = "private"
}

resource "azurerm_cognitive_account" "vision" {
  name                = "${var.name_prefix}-vision-${random_string.sa_suffix.result}"
  location            = var.location
  resource_group_name = var.resource_group_name
  kind                = "ComputerVision"
  sku_name            = var.vision_sku
  tags                = var.tags
}

output "storage_account_name" { value = azurerm_storage_account.docs.name }
output "storage_connection_string" {
  value     = azurerm_storage_account.docs.primary_connection_string
  sensitive = true
}
output "vision_endpoint" { value = azurerm_cognitive_account.vision.endpoint }
output "vision_key" {
  value     = azurerm_cognitive_account.vision.primary_access_key
  sensitive = true
}
