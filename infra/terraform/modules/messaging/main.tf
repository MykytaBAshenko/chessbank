variable "name_prefix" { type = string }
variable "location" { type = string }
variable "resource_group_name" { type = string }
variable "auto_inflate_enabled" {
  type    = bool
  default = false
}
variable "max_throughput_units" {
  type    = number
  default = 1
}
variable "message_retention_days" {
  type    = number
  default = 1
}
variable "tags" { type = map(string) }

resource "random_string" "eh_suffix" {
  length  = 5
  upper   = false
  special = false
}

resource "azurerm_eventhub_namespace" "kafka" {
  name                     = "${var.name_prefix}-eh-${random_string.eh_suffix.result}"
  location                 = var.location
  resource_group_name      = var.resource_group_name
  sku                      = "Standard"
  capacity                 = 1
  auto_inflate_enabled     = var.auto_inflate_enabled
  maximum_throughput_units = var.auto_inflate_enabled ? var.max_throughput_units : null
  minimum_tls_version      = "1.2"
  tags                     = var.tags
}

locals {
  kafka_topics = toset([
    "user.registered",
    "verification.requested",
    "verification.completed",
    "balance.transaction.requested",
    "balance.updated",
    "chess.game.completed",
    "notification.dispatch"
  ])
}

resource "azurerm_eventhub" "topics" {
  for_each          = local.kafka_topics
  name              = each.key
  namespace_id      = azurerm_eventhub_namespace.kafka.id
  partition_count   = 2
  message_retention = var.message_retention_days
}

resource "azurerm_eventhub_namespace_authorization_rule" "apps" {
  name                = "chessbank-apps-kafka"
  namespace_name      = azurerm_eventhub_namespace.kafka.name
  resource_group_name = var.resource_group_name
  listen              = true
  send                = true
  manage              = false
}

output "bootstrap_servers" { value = "${azurerm_eventhub_namespace.kafka.name}.servicebus.windows.net:9093" }
output "sasl_connection_string" {
  value     = azurerm_eventhub_namespace_authorization_rule.apps.primary_connection_string
  sensitive = true
}
