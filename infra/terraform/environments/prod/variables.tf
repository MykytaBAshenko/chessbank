variable "location" {
  type    = string
  default = "swedencentral"
}

variable "postgres_location" {
  type    = string
  default = "polandcentral"
}

variable "compute_location" {
  type    = string
  default = "polandcentral"
}

variable "dr_location" {
  type    = string
  default = "northeurope"
}

variable "use_existing_resource_group" {
  type    = bool
  default = false
}

variable "resource_group_name" {
  type    = string
  default = "rg-chessbank-prod-app"
}

variable "environment_name" {
  type    = string
  default = "prod"
}

variable "seed_environment" {
  type    = string
  default = "prod"
}

variable "vnet_cidr" {
  type    = string
  default = "10.20.0.0/16"
}

variable "bank_app_name" {
  type    = string
  default = "chessbank"
}

variable "admin_app_name" {
  type    = string
  default = "chessbank-admin"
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
  description = "Enable Azure Front Door + WAF in front of Bank, DR Bank, and Admin apps."
  default     = false
}

variable "waf_mode" {
  type    = string
  default = "Prevention"
}
