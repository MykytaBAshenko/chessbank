"""API Gateway HTTP API handler: stages verification images to S3 and enqueues job to SQS."""

from __future__ import annotations

import base64
from datetime import datetime, timezone
from decimal import Decimal
import hmac
import json
import logging
import os
import time
from typing import Any
import uuid

import boto3

logger = logging.getLogger(__name__)

_s3_client: Any = None
_sqs_client: Any = None
_ddb_table: Any = None


def _get_s3() -> Any:
    global _s3_client
    if _s3_client is None:
        _s3_client = boto3.client("s3")
    return _s3_client


def _get_sqs() -> Any:
    global _sqs_client
    if _sqs_client is None:
        _sqs_client = boto3.client("sqs")
    return _sqs_client


def _get_table() -> Any:
    global _ddb_table
    if _ddb_table is None:
        table_name = os.environ["JOBS_TABLE"]
        _ddb_table = boto3.resource("dynamodb").Table(table_name)
    return _ddb_table


def _json_default(obj: Any) -> Any:
    if isinstance(obj, Decimal):
        return float(obj)
    raise TypeError(f"Object of type {type(obj).__name__} is not JSON serializable")


def _response(status_code: int, payload: dict[str, Any]) -> dict[str, Any]:
    return {
        "statusCode": status_code,
        "headers": {"Content-Type": "application/json"},
        "body": json.dumps(payload, default=_json_default),
    }


def _header(headers: dict[str, Any] | None, target_name: str) -> str:
    if not headers:
        return ""
    lowered = target_name.lower()
    for k, v in headers.items():
        if str(k).lower() == lowered:
            return str(v or "")
    return ""


def _authorized(event: dict[str, Any]) -> bool:
    expected = os.environ.get("API_KEY", "")
    if not expected:
        return False
    provided = _header(event.get("headers"), "x-api-key")
    return bool(provided) and hmac.compare_digest(provided, expected)


def _decode_body(event: dict[str, Any]) -> dict[str, Any]:
    raw = event.get("body") or "{}"
    if event.get("isBase64Encoded"):
        raw = base64.b64decode(raw).decode("utf-8")
    data = json.loads(raw)
    if not isinstance(data, dict):
        raise ValueError("JSON body must be an object.")
    return data


def _handle_health() -> dict[str, Any]:
    return _response(
        200,
        {
            "status": "healthy",
            "service": "chessbank-aws-ai-verify",
            "region": os.environ.get("AWS_REGION", os.environ.get("AWS_DEFAULT_REGION", "eu-central-1")),
        },
    )


def _handle_enqueue(event: dict[str, Any], s3: Any, sqs: Any, table: Any) -> dict[str, Any]:
    try:
        body = _decode_body(event)
    except Exception as exc:
        return _response(400, {"error": f"Invalid JSON request body: {exc}"})

    doc_b64 = str(body.get("documentBase64") or "").strip()
    if not doc_b64:
        return _response(400, {"error": "documentBase64 is required."})

    try:
        doc_bytes = base64.b64decode(doc_b64, validate=True)
    except Exception:
        return _response(400, {"error": "documentBase64 must be valid base64."})

    if not doc_bytes:
        return _response(400, {"error": "Document image payload is empty."})

    selfie_b64 = str(body.get("selfieBase64") or "").strip()
    selfie_bytes: bytes | None = None
    if selfie_b64:
        try:
            selfie_bytes = base64.b64decode(selfie_b64, validate=True)
        except Exception:
            return _response(400, {"error": "selfieBase64 must be valid base64."})

    job_id = str(body.get("requestId") or "").strip() or str(uuid.uuid4())
    user_id = str(body.get("userId") or "").strip()
    first_name = str(body.get("firstName") or "").strip()
    last_name = str(body.get("lastName") or "").strip()
    dob = str(body.get("dateOfBirth") or "").strip()
    environment = str(body.get("environment") or "unknown").strip()
    doc_ct = str(body.get("documentContentType") or "application/octet-stream").strip()
    selfie_ct = str(body.get("selfieContentType") or "application/octet-stream").strip()

    bucket = os.environ["STAGING_BUCKET"]
    queue_url = os.environ["SQS_QUEUE_URL"]
    ttl_days = int(os.environ.get("JOB_TTL_DAYS", "7") or "7")

    doc_key = f"jobs/{job_id}/document"
    s3.put_object(
        Bucket=bucket,
        Key=doc_key,
        Body=doc_bytes,
        ContentType=doc_ct,
        ServerSideEncryption="AES256",
    )

    selfie_key: str | None = None
    if selfie_bytes:
        selfie_key = f"jobs/{job_id}/selfie"
        s3.put_object(
            Bucket=bucket,
            Key=selfie_key,
            Body=selfie_bytes,
            ContentType=selfie_ct,
            ServerSideEncryption="AES256",
        )

    now_iso = datetime.now(timezone.utc).isoformat()
    expires_at = int(time.time()) + max(1, ttl_days) * 86400

    table.put_item(
        Item={
            "jobId": job_id,
            "userId": user_id,
            "environment": environment,
            "status": "Queued",
            "approved": False,
            "confidenceScore": Decimal("0"),
            "reason": "Images staged in S3 and queued in SQS for AI analysis.",
            "createdAtUtc": now_iso,
            "updatedAtUtc": now_iso,
            "expiresAt": expires_at,
        }
    )

    sqs_payload = {
        "jobId": job_id,
        "userId": user_id,
        "environment": environment,
        "firstName": first_name,
        "lastName": last_name,
        "dateOfBirth": dob,
        "bucket": bucket,
        "documentKey": doc_key,
        "selfieKey": selfie_key,
    }
    sqs.send_message(QueueUrl=queue_url, MessageBody=json.dumps(sqs_payload))

    return _response(202, {"jobId": job_id, "status": "Queued"})


def _handle_get_job(job_id: str, table: Any) -> dict[str, Any]:
    if not job_id:
        return _response(400, {"error": "jobId is required."})

    res = table.get_item(Key={"jobId": job_id})
    item = res.get("Item")
    if not item:
        return _response(404, {"error": "Verification job not found."})

    details = item.get("detailsJson")
    if isinstance(details, str):
        try:
            details = json.loads(details)
        except (json.JSONDecodeError, TypeError) as exc:
            logger.warning("Could not parse detailsJson for job %s: %s", job_id, exc)

    return _response(
        200,
        {
            "jobId": item.get("jobId"),
            "status": item.get("status"),
            "approved": bool(item.get("approved", False)),
            "confidenceScore": float(item.get("confidenceScore", 0.0) or 0.0),
            "reason": item.get("reason", ""),
            "details": details,
            "environment": item.get("environment", ""),
            "createdAtUtc": item.get("createdAtUtc", ""),
            "updatedAtUtc": item.get("updatedAtUtc", ""),
        },
    )


def lambda_handler(
    event: dict[str, Any],
    context: Any = None,
    *,
    s3_client: Any = None,
    sqs_client: Any = None,
    table: Any = None,
) -> dict[str, Any]:
    """AWS API Gateway v2 HTTP API entrypoint."""
    req_ctx = event.get("requestContext") or {}
    http_info = req_ctx.get("http") or {}
    method = str(http_info.get("method") or event.get("httpMethod") or "GET").upper()
    path = str(event.get("rawPath") or http_info.get("path") or event.get("path") or "/")

    if method == "GET" and path.rstrip("/") == "/v1/health":
        return _handle_health()

    if not _authorized(event):
        return _response(401, {"error": "Unauthorized: invalid or missing X-Api-Key."})

    ddb_table = table or _get_table()

    if method == "POST" and path.rstrip("/") == "/v1/verify":
        return _handle_enqueue(event, s3_client or _get_s3(), sqs_client or _get_sqs(), ddb_table)

    if method == "GET" and path.startswith("/v1/jobs/"):
        path_params = event.get("pathParameters") or {}
        job_id = str(path_params.get("jobId") or path.split("/v1/jobs/", 1)[1]).strip("/")
        return _handle_get_job(job_id, ddb_table)

    return _response(404, {"error": "Route not found."})
