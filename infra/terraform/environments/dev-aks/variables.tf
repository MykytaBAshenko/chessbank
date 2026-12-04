variable "resource_group_name" {
  type    = string
  default = "rg-claude-terraform"
}

variable "location" {
  type    = string
  default = "swedencentral"
}

variable "postgres_location" {
  type    = string
  default = "polandcentral"
}

variable "node_vm_size" {
  type    = string
  default = "Standard_D2s_v5"
}

variable "enable_role_assignments" {
  type    = bool
  default = false
}

variable "vision_sku" {
  type    = string
  default = "S1"
}

variable "alert_email" {
  type    = string
  default = "alerts@chessbank.local"
}

variable "authorized_ip_ranges" {
  type    = list(string)
  default = ["0.0.0.0/0"]
}

variable "aws_ai_verify_endpoint" {
  type    = string
  default = ""
}

variable "aws_ai_verify_api_key" {
  type      = string
  default   = ""
  sensitive = true
}

variable "enable_waf" {
  type    = bool
  default = false
}

variable "waf_mode" {
  type    = string
  default = "Detection"
}

variable "bank_ingress_hostname" {
  type    = string
  default = "devchessbankaks.swedencentral.cloudapp.azure.com"
}

variable "admin_ingress_hostname" {
  type    = string
  default = "devchessbankaks-admin.swedencentral.cloudapp.azure.com"
}
