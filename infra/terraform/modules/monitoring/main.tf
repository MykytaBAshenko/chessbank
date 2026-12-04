variable "name_prefix" { type = string }
variable "resource_group_name" { type = string }
variable "postgres_server_id" { type = string }
variable "alert_email" {
  type    = string
  default = "devops-alerts@chessbank.local"
}
variable "tags" { type = map(string) }

resource "azurerm_monitor_action_group" "ops" {
  name                = "${var.name_prefix}-ops-ag"
  resource_group_name = var.resource_group_name
  short_name          = "cbops"
  tags                = var.tags

  email_receiver {
    name          = "DevOpsOnCall"
    email_address = var.alert_email
  }
}

resource "azurerm_monitor_metric_alert" "pg_cpu_high" {
  name                = "${var.name_prefix}-pg-cpu-80"
  resource_group_name = var.resource_group_name
  scopes              = [var.postgres_server_id]
  description         = "PostgreSQL CPU utilization exceeded 80%"
  severity            = 2
  frequency           = "PT5M"
  window_size         = "PT15M"
  tags                = var.tags

  criteria {
    metric_namespace = "Microsoft.DBforPostgreSQL/flexibleServers"
    metric_name      = "cpu_percent"
    aggregation      = "Average"
    operator         = "GreaterThan"
    threshold        = 80
  }

  action {
    action_group_id = azurerm_monitor_action_group.ops.id
  }
}

output "action_group_id" { value = azurerm_monitor_action_group.ops.id }
