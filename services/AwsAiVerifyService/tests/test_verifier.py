"""Unit tests for AwsAiVerifyService (pure stdlib + mocked AWS clients)."""

from __future__ import annotations

import base64
import json
import os
from pathlib import Path
import sys
import types
import unittest

SRC_DIR = str(Path(__file__).resolve().parents[1] / "src")
if SRC_DIR not in sys.path:
    sys.path.insert(0, SRC_DIR)

if "boto3" not in sys.modules:
    fake_boto3 = types.ModuleType("boto3")
    fake_boto3.client = lambda *args, **kwargs: None  # type: ignore[attr-defined]
    fake_boto3.resource = lambda *args, **kwargs: None  # type: ignore[attr-defined]
    sys.modules["boto3"] = fake_boto3

import api_handler  # noqa: E402
import verifier_core  # noqa: E402
import worker_handler  # noqa: E402

PNG_BYTES = b"\x89PNG\r\n\x1a\n" + (b"\x00" * 64)
JPEG_BYTES = b"\xff\xd8\xff\xe0" + (b"\x00" * 64)
WEBP_BYTES = b"RIFF\x00\x00\x00\x00WEBP" + (b"\x00" * 64)


class _FakeBody:
    def __init__(self, data: bytes) -> None:
        self._data = data

    def read(self) -> bytes:
        return self._data


class FakeS3Client:
    def __init__(self) -> None:
        self.objects: dict[tuple[str, str], bytes] = {}
        self.deleted: list[tuple[str, str]] = []

    def put_object(self, Bucket: str, Key: str, Body: bytes, **kwargs: object) -> None:
        self.objects[(Bucket, Key)] = Body

    def get_object(self, Bucket: str, Key: str) -> dict[str, object]:
        return {"Body": _FakeBody(self.objects[(Bucket, Key)])}

    def delete_object(self, Bucket: str, Key: str) -> None:
        self.deleted.append((Bucket, Key))
        self.objects.pop((Bucket, Key), None)


class FakeSqsClient:
    def __init__(self) -> None:
        self.messages: list[dict[str, str]] = []

    def send_message(self, QueueUrl: str, MessageBody: str) -> dict[str, str]:
        self.messages.append({"QueueUrl": QueueUrl, "MessageBody": MessageBody})
        return {"MessageId": "msg-1"}


class FakeTable:
    def __init__(self) -> None:
        self.items: dict[str, dict[str, object]] = {}

    def put_item(self, Item: dict[str, object]) -> None:
        self.items[str(Item["jobId"])] = dict(Item)

    def get_item(self, Key: dict[str, object]) -> dict[str, object]:
        item = self.items.get(str(Key["jobId"]))
        return {"Item": dict(item)} if item else {}

    def update_item(
        self,
        Key: dict[str, object],
        UpdateExpression: str,
        ExpressionAttributeNames: dict[str, str],
        ExpressionAttributeValues: dict[str, object],
    ) -> None:
        job_id = str(Key["jobId"])
        item = self.items.setdefault(job_id, {"jobId": job_id})
        item["status"] = ExpressionAttributeValues.get(":st", item.get("status"))
        if ":ap" in ExpressionAttributeValues:
            item["approved"] = ExpressionAttributeValues[":ap"]
        if ":cf" in ExpressionAttributeValues:
            item["confidenceScore"] = ExpressionAttributeValues[":cf"]
        if ":rs" in ExpressionAttributeValues:
            item["reason"] = ExpressionAttributeValues[":rs"]
        if ":dj" in ExpressionAttributeValues:
            item["detailsJson"] = ExpressionAttributeValues[":dj"]
        if ":up" in ExpressionAttributeValues:
            item["updatedAtUtc"] = ExpressionAttributeValues[":up"]


class FakeRekognitionClient:
    def __init__(self, face_details: list[dict[str, object]], similarity: float = 95.0) -> None:
        self._face_details = face_details
        self._similarity = similarity

    def detect_faces(self, **kwargs: object) -> dict[str, object]:
        return {"FaceDetails": self._face_details}

    def compare_faces(self, **kwargs: object) -> dict[str, object]:
        if self._similarity <= 0:
            return {"FaceMatches": []}
        return {"FaceMatches": [{"Similarity": self._similarity}]}


class FakeTextractClient:
    def __init__(self, lines: list[str]) -> None:
        self._lines = lines

    def detect_document_text(self, **kwargs: object) -> dict[str, object]:
        return {"Blocks": [{"BlockType": "LINE", "Text": line} for line in self._lines]}


class VerifierCoreTests(unittest.TestCase):
    def test_detect_image_format(self) -> None:
        self.assertEqual(verifier_core.detect_image_format(PNG_BYTES), "PNG")
        self.assertEqual(verifier_core.detect_image_format(JPEG_BYTES), "JPEG")
        self.assertEqual(verifier_core.detect_image_format(WEBP_BYTES), "WEBP")
        self.assertIsNone(verifier_core.detect_image_format(b"hello world"))

    def test_document_ocr_matches_accents_and_dob_formats(self) -> None:
        ocr = "REPUBLIC PASSPORT\nSurname: MULLER\nGiven Names: JÜRGEN\nDate of birth: 12.04.1995\n"
        doc_eval = verifier_core.evaluate_document_ocr(ocr, "Jürgen", "Müller", "1995-04-12")
        self.assertTrue(doc_eval["passed"])
        self.assertTrue(doc_eval["firstNameMatch"])
        self.assertTrue(doc_eval["lastNameMatch"])
        self.assertTrue(doc_eval["dobMatch"])

        mrz_eval = verifier_core.evaluate_document_ocr(
            "P<UTOMULLER<<ALICE<<<<<<<<<<<<\n1234567890UTO9504129F3001018",
            "Alice",
            "Muller",
            "1995-04-12",
        )
        self.assertTrue(mrz_eval["passed"])
        self.assertEqual(mrz_eval["matchedDobVariant"], "950412")

    def test_selfie_validation_cases(self) -> None:
        self.assertFalse(verifier_core.evaluate_selfie_faces([])["passed"])
        self.assertFalse(
            verifier_core.evaluate_selfie_faces(
                [{"Confidence": 99.0, "BoundingBox": {"Width": 0.3, "Height": 0.4}}] * 2
            )["passed"]
        )
        self.assertFalse(
            verifier_core.evaluate_selfie_faces(
                [{"Confidence": 99.0, "BoundingBox": {"Width": 0.05, "Height": 0.05}}]
            )["passed"]
        )
        ok = verifier_core.evaluate_selfie_faces(
            [{"Confidence": 98.5, "BoundingBox": {"Width": 0.3, "Height": 0.4}}]
        )
        self.assertTrue(ok["passed"])


class HandlersTests(unittest.TestCase):
    def setUp(self) -> None:
        self._env_backup = dict(os.environ)
        os.environ["API_KEY"] = "test-secret-key"
        os.environ["STAGING_BUCKET"] = "staging-bucket"
        os.environ["SQS_QUEUE_URL"] = "https://sqs.eu-central-1.amazonaws.com/123456789012/q"
        os.environ["JOBS_TABLE"] = "jobs-table"
        os.environ["CLEANUP_S3_AFTER_PROCESS"] = "true"
        os.environ["REQUIRE_FACE_MATCH"] = "false"

    def tearDown(self) -> None:
        os.environ.clear()
        os.environ.update(self._env_backup)

    def test_api_health_auth_enqueue_and_worker_verified_flow(self) -> None:
        s3 = FakeS3Client()
        sqs = FakeSqsClient()
        table = FakeTable()

        health = api_handler.lambda_handler({"requestContext": {"http": {"method": "GET"}}, "rawPath": "/v1/health"})
        self.assertEqual(health["statusCode"], 200)

        unauth = api_handler.lambda_handler(
            {
                "requestContext": {"http": {"method": "POST"}},
                "rawPath": "/v1/verify",
                "headers": {},
                "body": "{}",
            },
            s3_client=s3,
            sqs_client=sqs,
            table=table,
        )
        self.assertEqual(unauth["statusCode"], 401)

        enqueue_resp = api_handler.lambda_handler(
            {
                "requestContext": {"http": {"method": "POST"}},
                "rawPath": "/v1/verify",
                "headers": {"X-Api-Key": "test-secret-key"},
                "body": json.dumps(
                    {
                        "requestId": "req-1",
                        "userId": "user-1",
                        "firstName": "Alice",
                        "lastName": "Kasparova",
                        "dateOfBirth": "1995-04-12",
                        "documentBase64": base64.b64encode(PNG_BYTES).decode(),
                        "selfieBase64": base64.b64encode(JPEG_BYTES).decode(),
                        "environment": "local",
                    }
                ),
            },
            s3_client=s3,
            sqs_client=sqs,
            table=table,
        )
        self.assertEqual(enqueue_resp["statusCode"], 202)
        self.assertEqual(len(sqs.messages), 1)
        self.assertIn(("staging-bucket", "jobs/req-1/document"), s3.objects)
        self.assertIn(("staging-bucket", "jobs/req-1/selfie"), s3.objects)

        rek = FakeRekognitionClient(
            [{"Confidence": 98.2, "BoundingBox": {"Width": 0.35, "Height": 0.45}}],
            similarity=94.5,
        )
        tex = FakeTextractClient(["PASSPORT", "KASPAROVA", "ALICE", "12/04/1995"])

        worker_res = worker_handler.lambda_handler(
            {"Records": [{"messageId": "m-1", "body": sqs.messages[0]["MessageBody"]}]},
            s3_client=s3,
            rek_client=rek,
            tex_client=tex,
            table=table,
        )
        self.assertEqual(worker_res, {"batchItemFailures": []})
        self.assertEqual(len(s3.objects), 0)

        job_resp = api_handler.lambda_handler(
            {
                "requestContext": {"http": {"method": "GET"}},
                "rawPath": "/v1/jobs/req-1",
                "headers": {"x-api-key": "test-secret-key"},
            },
            table=table,
        )
        self.assertEqual(job_resp["statusCode"], 200)
        body = json.loads(job_resp["body"])
        self.assertTrue(body["approved"])
        self.assertEqual(body["status"], "Verified")
        self.assertGreaterEqual(body["confidenceScore"], 0.90)

    def test_worker_rejects_missing_selfie_or_mismatched_dob(self) -> None:
        s3 = FakeS3Client()
        sqs = FakeSqsClient()
        table = FakeTable()

        api_handler.lambda_handler(
            {
                "requestContext": {"http": {"method": "POST"}},
                "rawPath": "/v1/verify",
                "headers": {"x-api-key": "test-secret-key"},
                "body": json.dumps(
                    {
                        "requestId": "req-mismatch",
                        "userId": "user-2",
                        "firstName": "Alice",
                        "lastName": "Kasparova",
                        "dateOfBirth": "1995-04-12",
                        "documentBase64": base64.b64encode(PNG_BYTES).decode(),
                        "selfieBase64": base64.b64encode(JPEG_BYTES).decode(),
                    }
                ),
            },
            s3_client=s3,
            sqs_client=sqs,
            table=table,
        )

        rek = FakeRekognitionClient([])
        tex = FakeTextractClient(["ALICE", "OTHERNAME", "01/01/1980"])
        worker_handler.lambda_handler(
            {"Records": [{"messageId": "m-2", "body": sqs.messages[0]["MessageBody"]}]},
            s3_client=s3,
            rek_client=rek,
            tex_client=tex,
            table=table,
        )

        job_resp = api_handler.lambda_handler(
            {
                "requestContext": {"http": {"method": "GET"}},
                "rawPath": "/v1/jobs/req-mismatch",
                "headers": {"x-api-key": "test-secret-key"},
            },
            table=table,
        )
        body = json.loads(job_resp["body"])
        self.assertFalse(body["approved"])
        self.assertEqual(body["status"], "Rejected")
        self.assertIn("family name", body["reason"])
        self.assertIn("date of birth", body["reason"])
        self.assertIn("No human face detected", body["reason"])


if __name__ == "__main__":
    unittest.main()
