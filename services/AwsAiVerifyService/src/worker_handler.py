"""SQS worker Lambda: validates selfie via AWS Rekognition and ID fields via AWS Textract."""

from __future__ import annotations

from datetime import datetime, timezone
from decimal import Decimal
import json
import logging
import os
from typing import Any

import boto3

logger = logging.getLogger(__name__)

from verifier_core import (
    build_verdict,
    detect_image_format,
    evaluate_document_ocr,
    evaluate_selfie_faces,
)

_s3_client: Any = None
_rek_client: Any = None
_tex_client: Any = None
_ddb_table: Any = None


def _get_s3() -> Any:
    global _s3_client
    if _s3_client is None:
        _s3_client = boto3.client("s3")
    return _s3_client


def _get_rek() -> Any:
    global _rek_client
    if _rek_client is None:
        _rek_client = boto3.client("rekognition")
    return _rek_client


def _get_tex() -> Any:
    global _tex_client
    if _tex_client is None:
        _tex_client = boto3.client("textract")
    return _tex_client


def _get_table() -> Any:
    global _ddb_table
    if _ddb_table is None:
        _ddb_table = boto3.resource("dynamodb").Table(os.environ["JOBS_TABLE"])
    return _ddb_table


def _save_status(
    table: Any,
    job_id: str,
    *,
    status: str,
    approved: bool | None = None,
    confidence: float | None = None,
    reason: str | None = None,
    details: dict[str, Any] | None = None,
) -> None:
    now_iso = datetime.now(timezone.utc).isoformat()
    expr_parts = ["#st = :st", "updatedAtUtc = :up"]
    names = {"#st": "status"}
    vals: dict[str, Any] = {":st": status, ":up": now_iso}

    if approved is not None:
        expr_parts.append("approved = :ap")
        vals[":ap"] = bool(approved)
    if confidence is not None:
        expr_parts.append("confidenceScore = :cf")
        vals[":cf"] = Decimal(str(round(confidence, 4)))
    if reason is not None:
        expr_parts.append("reason = :rs")
        vals[":rs"] = reason[:1000]
    if details is not None:
        expr_parts.append("detailsJson = :dj")
        vals[":dj"] = json.dumps(details)

    table.update_item(
        Key={"jobId": job_id},
        UpdateExpression="SET " + ", ".join(expr_parts),
        ExpressionAttributeNames=names,
        ExpressionAttributeValues=vals,
    )


def _cleanup_s3(s3: Any, bucket: str, doc_key: str | None, selfie_key: str | None) -> None:
    if os.environ.get("CLEANUP_S3_AFTER_PROCESS", "true").lower() != "true":
        return
    for key in (doc_key, selfie_key):
        if key:
            try:
                s3.delete_object(Bucket=bucket, Key=key)
            except Exception as exc:
                logger.warning("Failed to delete staged S3 object %s/%s: %s", bucket, key, exc)


def _process_job(
    payload: dict[str, Any],
    *,
    s3: Any,
    rek: Any,
    tex: Any,
    table: Any,
) -> dict[str, Any]:
    job_id = str(payload["jobId"])
    bucket = str(payload.get("bucket") or os.environ["STAGING_BUCKET"])
    doc_key = str(payload["documentKey"])
    selfie_key = payload.get("selfieKey")
    first_name = str(payload.get("firstName") or "")
    last_name = str(payload.get("lastName") or "")
    dob = str(payload.get("dateOfBirth") or "")

    min_face_conf = float(os.environ.get("MIN_FACE_CONFIDENCE", "85.0") or "85.0")
    require_face_match = os.environ.get("REQUIRE_FACE_MATCH", "false").lower() == "true"
    face_match_threshold = float(os.environ.get("FACE_MATCH_THRESHOLD", "75.0") or "75.0")

    _save_status(table, job_id, status="Processing", reason="Running AWS Rekognition and Textract.")

    doc_bytes = s3.get_object(Bucket=bucket, Key=doc_key)["Body"].read()
    doc_fmt = detect_image_format(doc_bytes)
    if doc_fmt not in ("PNG", "JPEG"):
        verdict = {
            "approved": False,
            "status": "Rejected",
            "confidenceScore": 0.1,
            "reason": f"Document image must be PNG or JPEG for AWS Rekognition/Textract (got {doc_fmt or 'unknown'}).",
            "details": {"engine": "AwsRekognitionAndTextract", "documentFormat": doc_fmt or "unknown"},
        }
        _save_status(
            table,
            job_id,
            status=verdict["status"],
            approved=verdict["approved"],
            confidence=verdict["confidenceScore"],
            reason=verdict["reason"],
            details=verdict["details"],
        )
        _cleanup_s3(s3, bucket, doc_key, selfie_key)
        return verdict

    if not selfie_key:
        verdict = {
            "approved": False,
            "status": "Rejected",
            "confidenceScore": 0.15,
            "reason": "Selfie photo is required for AI verification.",
            "details": {"engine": "AwsRekognitionAndTextract", "selfieProvided": False},
        }
        _save_status(
            table,
            job_id,
            status=verdict["status"],
            approved=verdict["approved"],
            confidence=verdict["confidenceScore"],
            reason=verdict["reason"],
            details=verdict["details"],
        )
        _cleanup_s3(s3, bucket, doc_key, selfie_key)
        return verdict

    selfie_bytes = s3.get_object(Bucket=bucket, Key=selfie_key)["Body"].read()
    selfie_fmt = detect_image_format(selfie_bytes)
    if selfie_fmt not in ("PNG", "JPEG"):
        verdict = {
            "approved": False,
            "status": "Rejected",
            "confidenceScore": 0.2,
            "reason": f"Selfie image must be PNG or JPEG for AWS Rekognition (got {selfie_fmt or 'unknown'}).",
            "details": {"engine": "AwsRekognitionAndTextract", "selfieFormat": selfie_fmt or "unknown"},
        }
        _save_status(
            table,
            job_id,
            status=verdict["status"],
            approved=verdict["approved"],
            confidence=verdict["confidenceScore"],
            reason=verdict["reason"],
            details=verdict["details"],
        )
        _cleanup_s3(s3, bucket, doc_key, selfie_key)
        return verdict

    # 1. Selfie human face detection via AWS Rekognition
    detect_resp = rek.detect_faces(
        Image={"S3Object": {"Bucket": bucket, "Name": selfie_key}},
        Attributes=["DEFAULT"],
    )
    selfie_eval = evaluate_selfie_faces(detect_resp.get("FaceDetails") or [], min_confidence=min_face_conf)

    # 2. Optional face-to-ID photo comparison via AWS Rekognition
    face_compare: dict[str, Any] | None = None
    try:
        cmp_resp = rek.compare_faces(
            SourceImage={"S3Object": {"Bucket": bucket, "Name": selfie_key}},
            TargetImage={"S3Object": {"Bucket": bucket, "Name": doc_key}},
            SimilarityThreshold=face_match_threshold,
        )
        matches = cmp_resp.get("FaceMatches") or []
        best = max((float(m.get("Similarity", 0.0) or 0.0) for m in matches), default=0.0)
        face_compare = {"matched": len(matches) > 0, "similarity": round(best, 2)}
    except Exception as exc:
        face_compare = {"matched": False, "similarity": 0.0, "note": str(exc)[:200]}

    # 3. Document OCR via AWS Textract
    tex_resp = tex.detect_document_text(
        Document={"S3Object": {"Bucket": bucket, "Name": doc_key}}
    )
    lines = [
        str(b.get("Text") or "")
        for b in (tex_resp.get("Blocks") or [])
        if b.get("BlockType") == "LINE" and b.get("Text")
    ]
    extracted_text = "\n".join(lines)
    doc_eval = evaluate_document_ocr(extracted_text, first_name, last_name, dob)

    verdict = build_verdict(
        selfie_eval,
        doc_eval,
        face_compare,
        require_face_match=require_face_match,
    )
    _save_status(
        table,
        job_id,
        status=verdict["status"],
        approved=verdict["approved"],
        confidence=verdict["confidenceScore"],
        reason=verdict["reason"],
        details=verdict["details"],
    )
    _cleanup_s3(s3, bucket, doc_key, selfie_key)
    return verdict


def lambda_handler(
    event: dict[str, Any],
    context: Any = None,
    *,
    s3_client: Any = None,
    rek_client: Any = None,
    tex_client: Any = None,
    table: Any = None,
) -> dict[str, Any]:
    """AWS SQS Lambda trigger handler supporting partial batch failure reporting."""
    s3 = s3_client or _get_s3()
    rek = rek_client or _get_rek()
    tex = tex_client or _get_tex()
    ddb_table = table or _get_table()

    failures: list[dict[str, str]] = []
    for record in event.get("Records") or []:
        msg_id = str(record.get("messageId") or "")
        try:
            payload = json.loads(record["body"])
            _process_job(payload, s3=s3, rek=rek, tex=tex, table=ddb_table)
        except Exception:
            if msg_id:
                failures.append({"itemIdentifier": msg_id})
            else:
                raise

    return {"batchItemFailures": failures}
