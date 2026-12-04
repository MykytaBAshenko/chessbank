variable "aws_region" {
  type        = string
  description = "AWS region to deploy the always-on AI verification service into."
  default     = "eu-central-1"
}

variable "project_name" {
  type    = string
  default = "chessbank-ai-verify"
}

variable "environment" {
  type        = string
  description = "Shared AWS service environment name (used by local, dev, and prod)."
  default     = "shared"
}

variable "api_key" {
  type        = string
  description = "Optional static X-Api-Key shared with VerificationService. Leave empty to auto-generate."
  sensitive   = true
  default     = ""
}

variable "min_face_confidence" {
  type    = number
  default = 85.0
}

variable "require_face_match" {
  type        = bool
  description = "When true, requires Rekognition CompareFaces match between selfie and ID document."
  default     = false
}

variable "face_match_threshold" {
  type    = number
  default = 75.0
}

variable "s3_retention_days" {
  type    = number
  default = 1
}

variable "job_ttl_days" {
  type    = number
  default = 7
}

variable "log_retention_days" {
  type    = number
  default = 14
}
