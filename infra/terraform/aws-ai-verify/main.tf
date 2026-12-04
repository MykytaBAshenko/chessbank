terraform {
  required_version = ">= 1.6.0"

  required_providers {
    aws = {
      source  = "hashicorp/aws"
      version = "~> 5.80"
    }
    random = {
      source  = "hashicorp/random"
      version = "~> 3.6"
    }
    archive = {
      source  = "hashicorp/archive"
      version = "~> 2.5"
    }
  }
}

provider "aws" {
  region = var.aws_region
}

resource "random_password" "api_key" {
  length  = 48
  special = false
}

locals {
  name_prefix       = "${var.project_name}-${var.environment}"
  effective_api_key = var.api_key != "" ? var.api_key : random_password.api_key.result
  lambda_source_dir = abspath("${path.root}/../../../services/AwsAiVerifyService/src")

  tags = {
    Project     = "ChessBank"
    Service     = "AwsAiVerify"
    Environment = var.environment
    ManagedBy   = "Terraform"
  }
}

module "storage_queue" {
  source            = "./modules/storage_queue"
  name_prefix       = local.name_prefix
  s3_retention_days = var.s3_retention_days
  tags              = local.tags
}

module "compute_ai" {
  source               = "./modules/compute_ai"
  name_prefix          = local.name_prefix
  lambda_source_dir    = local.lambda_source_dir
  bucket_name          = module.storage_queue.bucket_name
  bucket_arn           = module.storage_queue.bucket_arn
  queue_url            = module.storage_queue.queue_url
  queue_arn            = module.storage_queue.queue_arn
  table_name           = module.storage_queue.table_name
  table_arn            = module.storage_queue.table_arn
  api_key              = local.effective_api_key
  min_face_confidence  = var.min_face_confidence
  require_face_match   = var.require_face_match
  face_match_threshold = var.face_match_threshold
  job_ttl_days         = var.job_ttl_days
  log_retention_days   = var.log_retention_days
  tags                 = local.tags
}

module "api_gateway" {
  source                = "./modules/api_gateway"
  name_prefix           = local.name_prefix
  api_lambda_name       = module.compute_ai.api_lambda_name
  api_lambda_invoke_arn = module.compute_ai.api_lambda_invoke_arn
  log_retention_days    = var.log_retention_days
  tags                  = local.tags
}
