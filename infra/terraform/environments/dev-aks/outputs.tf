output "resource_group_name" { value = data.azurerm_resource_group.main.name }
output "aks_cluster_name" { value = module.aks.cluster_name }
output "aks_cluster_id" { value = module.aks.cluster_id }
output "acr_name" { value = module.aks.acr_name }
output "acr_login_server" { value = module.aks.acr_login_server }
output "acr_admin_username" { value = module.aks.acr_admin_username }
output "acr_admin_password" {
  value     = module.aks.acr_admin_password
  sensitive = true
}
output "key_vault_name" { value = module.security.key_vault_uri }
output "log_analytics_workspace_id" { value = module.security.log_analytics_workspace_id }
output "app_insights_connection_string" {
  value     = module.security.app_insights_connection_string
  sensitive = true
}
output "postgres_fqdn" { value = module.database.fqdn }
output "postgres_admin_username" { value = module.database.admin_username }
output "postgres_admin_password" {
  value     = module.database.admin_password
  sensitive = true
}
output "kafka_bootstrap_servers" { value = module.messaging.bootstrap_servers }
output "kafka_sasl_connection_string" {
  value     = module.messaging.sasl_connection_string
  sensitive = true
}
output "storage_connection_string" {
  value     = module.storage_ai.storage_connection_string
  sensitive = true
}
output "vision_endpoint" { value = module.storage_ai.vision_endpoint }
output "vision_key" {
  value     = module.storage_ai.vision_key
  sensitive = true
}
output "jwt_secret" {
  value     = random_password.jwt.result
  sensitive = true
}
output "aws_ai_verify_endpoint" { value = var.aws_ai_verify_endpoint }
output "aws_ai_verify_api_key" {
  value     = var.aws_ai_verify_api_key
  sensitive = true
}
output "waf_bank_url" { value = var.enable_waf ? module.waf[0].bank_waf_url : null }
output "waf_admin_url" { value = var.enable_waf ? module.waf[0].admin_waf_url : null }
