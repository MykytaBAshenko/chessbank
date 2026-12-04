"""Pure verification logic for ChessBank AWS AI identity checks."""

from __future__ import annotations

import calendar
from datetime import datetime
import re
import unicodedata
from typing import Any


def detect_image_format(data: bytes | None) -> str | None:
    """Detect image container format from leading magic bytes."""
    if not data:
        return None
    if len(data) >= 8 and data[:8] == b"\x89PNG\r\n\x1a\n":
        return "PNG"
    if len(data) >= 3 and data[:3] == b"\xff\xd8\xff":
        return "JPEG"
    if len(data) >= 12 and data[:4] == b"RIFF" and data[8:12] == b"WEBP":
        return "WEBP"
    if len(data) >= 6 and (data[:6] == b"GIF87a" or data[:6] == b"GIF89a"):
        return "GIF"
    return None


def normalize_text(value: str | None) -> str:
    """Normalize text by stripping accents, uppercasing, and collapsing separators."""
    if not value:
        return ""
    decomposed = unicodedata.normalize("NFKD", value)
    ascii_only = "".join(ch for ch in decomposed if not unicodedata.combining(ch))
    cleaned = re.sub(r"[^A-Z0-9]+", " ", ascii_only.upper())
    return " ".join(cleaned.split())


def _parse_dob(dob: str) -> datetime | None:
    raw = (dob or "").strip()
    if not raw:
        return None
    for fmt in (
        "%Y-%m-%d",
        "%d.%m.%Y",
        "%d/%m/%Y",
        "%m/%d/%Y",
        "%d-%m-%Y",
        "%Y/%m/%d",
        "%Y.%m.%d",
        "%d %b %Y",
        "%d %B %Y",
        "%b %d %Y",
        "%Y%m%d",
    ):
        try:
            return datetime.strptime(raw, fmt)
        except ValueError:
            continue
    return None


def build_dob_variants(dob: str | None) -> list[str]:
    """Build normalized candidate DOB representations (ISO, EU, US, month names, MRZ YYMMDD)."""
    raw = (dob or "").strip()
    if not raw:
        return []

    variants: list[str] = []
    seen: set[str] = set()

    def add(v: str) -> None:
        norm = normalize_text(v)
        if norm and norm not in seen:
            seen.add(norm)
            variants.append(norm)
        compact = norm.replace(" ", "")
        if compact and compact not in seen:
            seen.add(compact)
            variants.append(compact)

    add(raw)
    dt = _parse_dob(raw)
    if dt is not None:
        y, m, d = dt.year, dt.month, dt.day
        yy = f"{y % 100:02d}"
        mm = f"{m:02d}"
        dd = f"{d:02d}"
        mon_abbr = calendar.month_abbr[m].upper()
        mon_full = calendar.month_name[m].upper()

        for candidate in (
            f"{y:04d}-{mm}-{dd}",
            f"{dd}.{mm}.{y:04d}",
            f"{dd}/{mm}/{y:04d}",
            f"{mm}/{dd}/{y:04d}",
            f"{dd}-{mm}-{y:04d}",
            f"{y:04d}/{mm}/{dd}",
            f"{y:04d}.{mm}.{dd}",
            f"{d}.{m}.{y:04d}",
            f"{d}/{m}/{y:04d}",
            f"{dd} {mon_abbr} {y:04d}",
            f"{d} {mon_abbr} {y:04d}",
            f"{dd} {mon_full} {y:04d}",
            f"{d} {mon_full} {y:04d}",
            f"{mon_abbr} {dd} {y:04d}",
            f"{mon_abbr} {d} {y:04d}",
            f"{dd} {mm} {y:04d}",
            f"{yy}{mm}{dd}",
        ):
            add(candidate)

    return variants


def evaluate_selfie_faces(
    face_details: list[dict[str, Any]],
    min_confidence: float = 85.0,
    min_box_area: float = 0.015,
) -> dict[str, Any]:
    """Validate Rekognition DetectFaces output to ensure a single clear human selfie face."""
    count = len(face_details)
    if count == 0:
        return {
            "passed": False,
            "faceCount": 0,
            "confidence": 0.0,
            "boxArea": 0.0,
            "reason": "No human face detected in selfie photo.",
        }
    if count > 1:
        return {
            "passed": False,
            "faceCount": count,
            "confidence": 0.0,
            "boxArea": 0.0,
            "reason": f"Expected a single face in selfie photo, detected {count} faces.",
        }

    face = face_details[0]
    confidence = float(face.get("Confidence", 0.0) or 0.0)
    bbox = face.get("BoundingBox") or {}
    width = max(0.0, float(bbox.get("Width", 0.0) or 0.0))
    height = max(0.0, float(bbox.get("Height", 0.0) or 0.0))
    area = round(width * height, 5)

    if confidence < min_confidence:
        return {
            "passed": False,
            "faceCount": 1,
            "confidence": round(confidence, 2),
            "boxArea": area,
            "reason": f"Selfie face confidence too low ({confidence:.1f}% < {min_confidence:.1f}%).",
        }

    if area < min_box_area:
        return {
            "passed": False,
            "faceCount": 1,
            "confidence": round(confidence, 2),
            "boxArea": area,
            "reason": "Selfie face is too small or distant in frame.",
        }

    return {
        "passed": True,
        "faceCount": 1,
        "confidence": round(confidence, 2),
        "boxArea": area,
        "reason": f"Single human selfie detected ({confidence:.1f}% confidence).",
    }


def _token_present(token: str, normalized_text: str, compact_text: str) -> bool:
    if not token:
        return True
    parts = [p for p in token.split(" ") if p]
    if not parts:
        return True
    # Direct boundary-aware substring check first
    padded_text = f" {normalized_text} "
    if f" {token} " in padded_text:
        return True
    # All word parts present as whole words or MRZ-style compact substring
    if all(f" {p} " in padded_text for p in parts):
        return True
    compact_token = token.replace(" ", "")
    return len(compact_token) >= 2 and compact_token in compact_text


def evaluate_document_ocr(
    extracted_text: str,
    first_name: str,
    last_name: str,
    date_of_birth: str,
) -> dict[str, Any]:
    """Match expected First Name, Last Name, and Date of Birth against Textract OCR text."""
    norm_ocr = normalize_text(extracted_text)
    compact_ocr = norm_ocr.replace(" ", "")

    norm_first = normalize_text(first_name)
    norm_last = normalize_text(last_name)

    first_match = bool(norm_first) and _token_present(norm_first, norm_ocr, compact_ocr)
    last_match = bool(norm_last) and _token_present(norm_last, norm_ocr, compact_ocr)

    dob_variants = build_dob_variants(date_of_birth)
    dob_match = False
    matched_dob_variant: str | None = None
    if not dob_variants:
        dob_match = True
    else:
        for variant in dob_variants:
            if _token_present(variant, norm_ocr, compact_ocr):
                dob_match = True
                matched_dob_variant = variant
                break

    missing_fields: list[str] = []
    if not first_match:
        missing_fields.append("firstName")
    if not last_match:
        missing_fields.append("lastName")
    if not dob_match:
        missing_fields.append("dateOfBirth")

    preview = " ".join((extracted_text or "").split())[:400]
    return {
        "passed": len(missing_fields) == 0,
        "firstNameMatch": first_match,
        "lastNameMatch": last_match,
        "dobMatch": dob_match,
        "matchedDobVariant": matched_dob_variant,
        "missingFields": missing_fields,
        "extractedTextPreview": preview,
    }


def build_verdict(
    selfie_eval: dict[str, Any],
    doc_eval: dict[str, Any],
    face_compare: dict[str, Any] | None,
    require_face_match: bool = False,
) -> dict[str, Any]:
    """Combine selfie check, Textract ID field check, and optional face comparison into verdict."""
    reasons: list[str] = []

    if not selfie_eval.get("passed", False):
        reasons.append(str(selfie_eval.get("reason") or "Selfie verification failed."))

    if not doc_eval.get("passed", False):
        missing = doc_eval.get("missingFields") or []
        labels = {
            "firstName": "first name",
            "lastName": "family name",
            "dateOfBirth": "date of birth",
        }
        missing_str = ", ".join(labels.get(f, f) for f in missing)
        reasons.append(f"ID document OCR did not match account details ({missing_str}).")

    face_match_passed = True
    if require_face_match:
        if face_compare is None or not face_compare.get("matched", False):
            face_match_passed = False
            reasons.append("Selfie face did not match the photo on the identity document.")

    approved = bool(selfie_eval.get("passed") and doc_eval.get("passed") and face_match_passed)
    selfie_conf = float(selfie_eval.get("confidence", 0.0) or 0.0) / 100.0

    if approved:
        similarity = float((face_compare or {}).get("similarity") or 0.0)
        if similarity > 0:
            score = round(min(0.99, (0.5 * selfie_conf) + (0.5 * (similarity / 100.0))), 4)
        else:
            score = round(min(0.97, max(0.85, selfie_conf * 0.96)), 4)
        status = "Verified"
        reason = "AWS Rekognition confirmed a valid selfie and AWS Textract matched name, family name, and date of birth."
    else:
        matched_count = sum(
            1
            for flag in (
                selfie_eval.get("passed", False),
                doc_eval.get("firstNameMatch", False),
                doc_eval.get("lastNameMatch", False),
                doc_eval.get("dobMatch", False),
            )
            if flag
        )
        score = round(min(0.65, 0.10 + (matched_count * 0.13)), 4)
        status = "Rejected"
        reason = " ".join(reasons) if reasons else "Verification failed."

    return {
        "approved": approved,
        "status": status,
        "confidenceScore": score,
        "reason": reason,
        "details": {
            "engine": "AwsRekognitionAndTextract",
            "selfie": selfie_eval,
            "document": doc_eval,
            "faceComparison": face_compare,
            "requireFaceMatch": require_face_match,
        },
    }
