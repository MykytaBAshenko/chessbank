variable "location" {
  type    = string
  default = "westeurope"
}

variable "use_existing_resource_group" {
  type    = bool
  default = true
}

variable "resource_group_name" {
  type    = string
  default = "rg-claude-terraform"
}

variable "environment_name" {
  type    = string
  default = "dev"
}

variable "seed_environment" {
  type    = string
  default = "dev"
}

variable "vnet_cidr" {
  type    = string
  default = "10.10.0.0/16"
}

variable "bank_app_name" {
  type    = string
  default = "devchessbank"
}

variable "admin_app_name" {
  type    = string
  default = "devchessbank-admin"
}

variable "image_tag" {
  type    = string
  default = "latest"
}

variable "use_bootstrap_placeholder" {
  type    = bool
  default = true
}

variable "auth_provider" {
  type    = string
  default = "LocalJwt"
}

variable "okta_authority" {
  type    = string
  default = ""
}

variable "jwt_signing_key" {
  type      = string
  sensitive = true
  default   = ""
}

variable "postgres_location" {
  type    = string
  default = ""
}

variable "frontend_location" {
  type    = string
  default = ""
}

variable "use_container_apps_frontend" {
  type    = bool
  default = true
}

variable "postgres_sku_name" {
  type    = string
  default = "B_Standard_B1ms"
}

variable "aws_ai_verify_endpoint" {
  type    = string
  default = ""
}

variable "aws_ai_verify_api_key" {
  type      = string
  sensitive = true
  default   = ""
}

variable "enable_waf" {
  type        = bool
  description = "Enable Azure Front Door + WAF (disabled by default in dev to minimize cost)."
  default     = false
}

variable "waf_mode" {
  type    = string
  default = "Detection"
}
