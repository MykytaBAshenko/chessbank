variable "name_prefix" { type = string }
variable "lambda_source_dir" { type = string }
variable "bucket_name" { type = string }
variable "bucket_arn" { type = string }
variable "queue_url" { type = string }
variable "queue_arn" { type = string }
variable "table_name" { type = string }
variable "table_arn" { type = string }
variable "api_key" {
  type      = string
  sensitive = true
}
variable "min_face_confidence" {
  type    = number
  default = 85.0
}
variable "require_face_match" {
  type    = bool
  default = false
}
variable "face_match_threshold" {
  type    = number
  default = 75.0
}
variable "job_ttl_days" {
  type    = number
  default = 7
}
variable "log_retention_days" {
  type    = number
  default = 14
}
variable "tags" {
  type    = map(string)
  default = {}
}

data "archive_file" "lambda_zip" {
  type        = "zip"
  source_dir  = var.lambda_source_dir
  output_path = "${path.module}/build/aws_ai_verify.zip"
  excludes    = ["__pycache__", "*.pyc", ".pytest_cache"]
}

data "aws_iam_policy_document" "lambda_assume" {
  statement {
    actions = ["sts:AssumeRole"]
    principals {
      type        = "Service"
      identifiers = ["lambda.amazonaws.com"]
    }
  }
}

resource "aws_cloudwatch_log_group" "api" {
  name              = "/aws/lambda/${var.name_prefix}-api"
  retention_in_days = var.log_retention_days
  tags              = var.tags
}

resource "aws_cloudwatch_log_group" "worker" {
  name              = "/aws/lambda/${var.name_prefix}-worker"
  retention_in_days = var.log_retention_days
  tags              = var.tags
}

resource "aws_iam_role" "api" {
  name               = "${var.name_prefix}-api-role"
  assume_role_policy = data.aws_iam_policy_document.lambda_assume.json
  tags               = var.tags
}

data "aws_iam_policy_document" "api_policy" {
  statement {
    actions = [
      "logs:CreateLogStream",
      "logs:PutLogEvents",
    ]
    resources = ["${aws_cloudwatch_log_group.api.arn}:*"]
  }

  statement {
    actions   = ["s3:PutObject"]
    resources = ["${var.bucket_arn}/*"]
  }

  statement {
    actions   = ["sqs:SendMessage"]
    resources = [var.queue_arn]
  }

  statement {
    actions = [
      "dynamodb:PutItem",
      "dynamodb:GetItem",
    ]
    resources = [var.table_arn]
  }
}

resource "aws_iam_role_policy" "api" {
  name   = "${var.name_prefix}-api-policy"
  role   = aws_iam_role.api.id
  policy = data.aws_iam_policy_document.api_policy.json
}

resource "aws_iam_role" "worker" {
  name               = "${var.name_prefix}-worker-role"
  assume_role_policy = data.aws_iam_policy_document.lambda_assume.json
  tags               = var.tags
}

data "aws_iam_policy_document" "worker_policy" {
  statement {
    actions = [
      "logs:CreateLogStream",
      "logs:PutLogEvents",
    ]
    resources = ["${aws_cloudwatch_log_group.worker.arn}:*"]
  }

  statement {
    actions = [
      "s3:GetObject",
      "s3:DeleteObject",
    ]
    resources = ["${var.bucket_arn}/*"]
  }

  statement {
    actions = [
      "sqs:ReceiveMessage",
      "sqs:DeleteMessage",
      "sqs:GetQueueAttributes",
    ]
    resources = [var.queue_arn]
  }

  statement {
    actions = [
      "dynamodb:UpdateItem",
      "dynamodb:GetItem",
    ]
    resources = [var.table_arn]
  }

  statement {
    actions = [
      "rekognition:DetectFaces",
      "rekognition:CompareFaces",
      "textract:DetectDocumentText",
      "textract:AnalyzeID",
    ]
    resources = ["*"]
  }
}

resource "aws_iam_role_policy" "worker" {
  name   = "${var.name_prefix}-worker-policy"
  role   = aws_iam_role.worker.id
  policy = data.aws_iam_policy_document.worker_policy.json
}

resource "aws_lambda_function" "api" {
  function_name    = "${var.name_prefix}-api"
  role             = aws_iam_role.api.arn
  runtime          = "python3.12"
  handler          = "api_handler.lambda_handler"
  filename         = data.archive_file.lambda_zip.output_path
  source_code_hash = data.archive_file.lambda_zip.output_base64sha256
  memory_size      = 256
  timeout          = 30

  environment {
    variables = {
      API_KEY        = var.api_key
      STAGING_BUCKET = var.bucket_name
      SQS_QUEUE_URL  = var.queue_url
      JOBS_TABLE     = var.table_name
      JOB_TTL_DAYS   = tostring(var.job_ttl_days)
    }
  }

  depends_on = [
    aws_cloudwatch_log_group.api,
    aws_iam_role_policy.api,
  ]

  tags = var.tags
}

resource "aws_lambda_function" "worker" {
  function_name    = "${var.name_prefix}-worker"
  role             = aws_iam_role.worker.arn
  runtime          = "python3.12"
  handler          = "worker_handler.lambda_handler"
  filename         = data.archive_file.lambda_zip.output_path
  source_code_hash = data.archive_file.lambda_zip.output_base64sha256
  memory_size      = 512
  timeout          = 120

  environment {
    variables = {
      STAGING_BUCKET           = var.bucket_name
      JOBS_TABLE               = var.table_name
      MIN_FACE_CONFIDENCE      = tostring(var.min_face_confidence)
      REQUIRE_FACE_MATCH       = tostring(var.require_face_match)
      FACE_MATCH_THRESHOLD     = tostring(var.face_match_threshold)
      CLEANUP_S3_AFTER_PROCESS = "true"
    }
  }

  depends_on = [
    aws_cloudwatch_log_group.worker,
    aws_iam_role_policy.worker,
  ]

  tags = var.tags
}

resource "aws_lambda_event_source_mapping" "sqs_trigger" {
  event_source_arn        = var.queue_arn
  function_name           = aws_lambda_function.worker.arn
  batch_size              = 1
  function_response_types = ["ReportBatchItemFailures"]
}

output "api_lambda_name" { value = aws_lambda_function.api.function_name }
output "api_lambda_invoke_arn" { value = aws_lambda_function.api.invoke_arn }
output "worker_lambda_name" { value = aws_lambda_function.worker.function_name }
