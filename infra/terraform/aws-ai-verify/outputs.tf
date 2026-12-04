output "aws_region" {
  value = var.aws_region
}

output "api_endpoint" {
  description = "Free AWS HTTPS base URL for VerificationService (AwsAiVerify:Endpoint)."
  value       = module.api_gateway.api_endpoint
}

output "health_url" {
  value = "${module.api_gateway.api_endpoint}/v1/health"
}

output "verify_url" {
  value = "${module.api_gateway.api_endpoint}/v1/verify"
}

output "api_key" {
  description = "X-Api-Key header value for VerificationService (AwsAiVerify:ApiKey)."
  value       = local.effective_api_key
  sensitive   = true
}

output "sqs_queue_url" {
  value = module.storage_queue.queue_url
}

output "sqs_dlq_url" {
  value = module.storage_queue.dlq_url
}

output "s3_bucket_name" {
  value = module.storage_queue.bucket_name
}

output "dynamodb_table_name" {
  value = module.storage_queue.table_name
}

output "api_lambda_name" {
  value = module.compute_ai.api_lambda_name
}

output "worker_lambda_name" {
  value = module.compute_ai.worker_lambda_name
}
