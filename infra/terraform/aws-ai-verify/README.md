# ChessBank AWS AI Verify Service (Terraform)

Provisions an always-on serverless identity verification pipeline in AWS (`eu-central-1`):

```
ChessBank VerificationService (local / Azure dev / Azure prod)
   │  POST /v1/verify (X-Api-Key)
   ▼
Amazon API Gateway HTTP API (free https://<id>.execute-api.eu-central-1.amazonaws.com)
   ▼
API Lambda ──► S3 Staging Bucket (AES256 encrypted, 1-day lifecycle)
   │       └─► DynamoDB Jobs Table (Queued -> Processing -> Verified/Rejected)
   ▼
Amazon SQS Queue (+ DLQ after 3 attempts)
   ▼
Worker Lambda ──► AWS Rekognition (DetectFaces + optional CompareFaces)
              └──► AWS Textract (DetectDocumentText OCR: first name, family name, DOB)
```

## Deploy with Ansible (Recommended)

```bash
aws sso login   # or export AWS_ACCESS_KEY_ID / AWS_SECRET_ACCESS_KEY
make aws-ai-deploy
```

This tests the Lambda code, applies Terraform, verifies `/v1/health` + auth + DynamoDB, and writes `AWS_AI_VERIFY_ENDPOINT` and `AWS_AI_VERIFY_API_KEY` into your local `.env`.

To also wire Azure `dev` or `prod` tfvars:

```bash
ansible-playbook infra/ansible/deploy-aws-ai-verify.yml -e wire_azure_env=all -e restart_local=true
```

To tear down all AWS resources:

```bash
make aws-ai-destroy
```
