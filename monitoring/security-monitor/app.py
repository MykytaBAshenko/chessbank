"""Continuous DevSecOps security & compliance scanner + Prometheus exporter."""

from __future__ import annotations

import base64
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
import re
import subprocess
import threading
import time
from typing import Any
import urllib.error
import urllib.parse
import urllib.request

WORKSPACE = os.environ.get("SCAN_WORKSPACE", "/workspace")
PORT = int(os.environ.get("PORT", "9105"))
SCAN_INTERVAL_SECONDS = int(os.environ.get("SCAN_INTERVAL_SECONDS", "900"))
SONARQUBE_URL = os.environ.get("SONARQUBE_URL", "http://sonarqube:9000").rstrip("/")
SONARQUBE_PROJECT_KEY = os.environ.get("SONARQUBE_PROJECT_KEY", "chessbank-platform")
SONARQUBE_TOKEN = os.environ.get("SONARQUBE_TOKEN", "")

SEVERITIES = ("CRITICAL", "HIGH", "MEDIUM", "LOW")
SKIP_DIRS = [
    ".git",
    "node_modules",
    "bin",
    "obj",
    "dist",
    ".angular",
    ".terraform",
    ".venv",
    "__pycache__",
]

_STATE_LOCK = threading.Lock()
_SCAN_LOCK = threading.Lock()

_STATE: dict[str, Any] = {
    "scanning": False,
    "last_scan_ok": False,
    "last_scan_epoch": 0.0,
    "last_scan_duration_seconds": 0.0,
    "trivy_vulns": {s: 0 for s in SEVERITIES},
    "trivy_misconfigs": {s: 0 for s in SEVERITIES},
    "trivy_secrets": {s: 0 for s in SEVERITIES},
    "sast_findings": {
        "bandit": {"HIGH": 0, "MEDIUM": 0, "LOW": 0},
        "chessbank-sast": {"HIGH": 0, "MEDIUM": 0, "LOW": 0},
    },
    "sonarqube": {
        "up": 0,
        "metrics": {"bugs": 0, "vulnerabilities": 0, "code_smells": 0, "security_hotspots": 0},
        "quality_gate": "NONE",
    },
    "posture_score": 100.0,
    "findings": [],
    "errors": [],
}

_SAST_RULES = [
    (
        "CB-SAST-001",
        "HIGH",
        "Potential raw SQL string interpolation in EF Core call",
        (".cs",),
        re.compile(r"(FromSqlRaw|ExecuteSqlRaw)\s*\(\s*\$"),
    ),
    (
        "CB-SAST-002",
        "HIGH",
        "Potential DOM XSS sink (innerHTML / bypassSecurityTrustHtml)",
        (".ts", ".html"),
        re.compile(r"(bypassSecurityTrust(Html|Script|ResourceUrl)|\[innerHTML\]|\.innerHTML\s*=)"),
    ),
    (
        "CB-SAST-003",
        "MEDIUM",
        "Wildcard CORS AllowAnyOrigin policy detected",
        (".cs",),
        re.compile(r"\.AllowAnyOrigin\s*\("),
    ),
    (
        "CB-SAST-004",
        "MEDIUM",
        "Legacy weak hash algorithm (MD5/SHA1) usage",
        (".cs",),
        re.compile(r"\b(MD5|SHA1)\.(Create|HashData)\s*\("),
    ),
    (
        "CB-SAST-005",
        "LOW",
        "Non-TLS HTTP URL in application source (non-local)",
        (".cs", ".ts"),
        re.compile(
            r"http://(?!(localhost|127\.0\.0\.1|0\.0\.0\.0|\[::1\]|example\.|schemas\.|www\.w3\.org|"
            r"json-schema\.org|tools\.ietf\.org|gateway\b|azurite\b|postgres\b|kafka\b|mailpit\b|"
            r"prometheus\b|blackbox-exporter\b|security-monitor\b|sonarqube\b|"
            r"(user-management|admin-management|notification|verification|balance|chat|chess-room|friendship)-service\b))"
            r"[A-Za-z0-9._-]+",
        ),
    ),
]


def _run_json_cmd(cmd: list[str], timeout: int = 180) -> tuple[dict[str, Any] | None, str | None]:
    try:
        proc = subprocess.run(
            cmd,
            capture_output=True,
            text=True,
            timeout=timeout,
            check=False,
        )
        raw = (proc.stdout or "").strip()
        if not raw:
            err = (proc.stderr or "").strip()[:300]
            return None, f"{cmd[0]} returned empty stdout (rc={proc.returncode}): {err}"
        return json.loads(raw), None
    except Exception as exc:  # noqa: BLE001
        return None, f"{cmd[0]} failed: {exc}"


def _build_skip_flags() -> list[str]:
    flags: list[str] = []
    for d in SKIP_DIRS:
        flags.extend(["--skip-dirs", os.path.join(WORKSPACE, d)])
        # Also skip nested build/dependency folders anywhere in the tree
        flags.extend(["--skip-dirs", f"**/{d}"])
    return flags


def _scan_trivy_vulns(findings: list[dict[str, Any]], errors: list[str]) -> dict[str, int]:
    counts = {s: 0 for s in SEVERITIES}
    cmd = ["trivy", "fs", "--scanners", "vuln", "--format", "json", "--quiet", *_build_skip_flags(), WORKSPACE]
    data, err = _run_json_cmd(cmd, timeout=240)
    if err:
        errors.append(err)
        return counts
    for result in (data or {}).get("Results", []) or []:
        target = result.get("Target", "")
        for vuln in result.get("Vulnerabilities", []) or []:
            sev = str(vuln.get("Severity", "LOW")).upper()
            if sev not in counts:
                sev = "LOW"
            counts[sev] += 1
            if sev in ("CRITICAL", "HIGH") and len(findings) < 100:
                findings.append({
                    "engine": "trivy-vuln",
                    "rule_id": vuln.get("VulnerabilityID", ""),
                    "severity": sev,
                    "target": target,
                    "title": f"{vuln.get('PkgName', '')} {vuln.get('InstalledVersion', '')} -> fixed {vuln.get('FixedVersion', 'n/a')}",
                })
    return counts


def _scan_trivy_misconfigs(findings: list[dict[str, Any]], errors: list[str]) -> dict[str, int]:
    counts = {s: 0 for s in SEVERITIES}
    cmd = ["trivy", "config", "--format", "json", "--quiet", *_build_skip_flags(), WORKSPACE]
    data, err = _run_json_cmd(cmd, timeout=180)
    if err:
        errors.append(err)
        return counts
    for result in (data or {}).get("Results", []) or []:
        target = result.get("Target", "")
        for mc in result.get("Misconfigurations", []) or []:
            status = str(mc.get("Status", "FAIL")).upper()
            if status not in ("FAIL", ""):
                continue
            sev = str(mc.get("Severity", "LOW")).upper()
            if sev not in counts:
                sev = "LOW"
            counts[sev] += 1
            if sev in ("CRITICAL", "HIGH") and len(findings) < 100:
                findings.append({
                    "engine": "trivy-iac",
                    "rule_id": mc.get("AVDID") or mc.get("ID", ""),
                    "severity": sev,
                    "target": target,
                    "title": mc.get("Title", mc.get("Message", "")),
                })
    return counts


def _scan_trivy_secrets(findings: list[dict[str, Any]], errors: list[str]) -> dict[str, int]:
    counts = {s: 0 for s in SEVERITIES}
    cmd = [
        "trivy", "fs", "--scanners", "secret", "--format", "json", "--quiet",
        "--skip-files", os.path.join(WORKSPACE, ".env"),
        *_build_skip_flags(),
        WORKSPACE,
    ]
    data, err = _run_json_cmd(cmd, timeout=180)
    if err:
        errors.append(err)
        return counts
    for result in (data or {}).get("Results", []) or []:
        target = result.get("Target", "")
        for sec in result.get("Secrets", []) or []:
            sev = str(sec.get("Severity", "HIGH")).upper()
            if sev not in counts:
                sev = "HIGH"
            counts[sev] += 1
            if len(findings) < 100:
                findings.append({
                    "engine": "trivy-secret",
                    "rule_id": sec.get("RuleID", ""),
                    "severity": sev,
                    "target": f"{target}:{sec.get('StartLine', 0)}",
                    "title": sec.get("Title", "Potential secret pattern detected"),
                })
    return counts


def _scan_bandit(findings: list[dict[str, Any]], errors: list[str]) -> dict[str, int]:
    counts = {"HIGH": 0, "MEDIUM": 0, "LOW": 0}
    targets = [
        p for p in (
            os.path.join(WORKSPACE, "services", "AwsAiVerifyService", "src"),
            os.path.join(WORKSPACE, "scripts"),
        )
        if os.path.exists(p)
    ]
    if not targets:
        return counts
    cmd = ["bandit", "-r", "-f", "json", "-q", *targets]
    data, err = _run_json_cmd(cmd, timeout=90)
    if err:
        errors.append(err)
        return counts
    for issue in (data or {}).get("results", []) or []:
        sev = str(issue.get("issue_severity", "LOW")).upper()
        if sev not in counts:
            sev = "LOW"
        counts[sev] += 1
        if sev in ("HIGH", "MEDIUM") and len(findings) < 100:
            rel_path = os.path.relpath(issue.get("filename", ""), WORKSPACE)
            findings.append({
                "engine": "bandit",
                "rule_id": issue.get("test_id", ""),
                "severity": sev,
                "target": f"{rel_path}:{issue.get('line_number', 0)}",
                "title": issue.get("issue_text", ""),
            })
    return counts


def _scan_static_sast(findings: list[dict[str, Any]]) -> dict[str, int]:
    counts = {"HIGH": 0, "MEDIUM": 0, "LOW": 0}
    roots = [
        p for p in (
            os.path.join(WORKSPACE, "services"),
            os.path.join(WORKSPACE, "frontend"),
        )
        if os.path.exists(p)
    ]
    skip_set = set(SKIP_DIRS)
    for root_dir in roots:
        for dirpath, dirnames, filenames in os.walk(root_dir):
            dirnames[:] = [d for d in dirnames if d not in skip_set]
            for fname in filenames:
                if not fname.endswith((".cs", ".ts", ".html")):
                    continue
                fpath = os.path.join(dirpath, fname)
                try:
                    with open(fpath, "r", encoding="utf-8", errors="ignore") as fh:
                        lines = fh.readlines()
                except OSError:
                    continue
                rel = os.path.relpath(fpath, WORKSPACE)
                for lineno, line in enumerate(lines, start=1):
                    for rule_id, sev, title, exts, pattern in _SAST_RULES:
                        if not fname.endswith(exts):
                            continue
                        if pattern.search(line):
                            counts[sev] += 1
                            if len(findings) < 100:
                                findings.append({
                                    "engine": "chessbank-sast",
                                    "rule_id": rule_id,
                                    "severity": sev,
                                    "target": f"{rel}:{lineno}",
                                    "title": title,
                                })
    return counts


def _poll_sonarqube() -> dict[str, Any]:
    result: dict[str, Any] = {
        "up": 0,
        "metrics": {"bugs": 0, "vulnerabilities": 0, "code_smells": 0, "security_hotspots": 0},
        "quality_gate": "NONE",
    }
    headers: dict[str, str] = {}
    if SONARQUBE_TOKEN:
        token_b64 = base64.b64encode(f"{SONARQUBE_TOKEN}:".encode()).decode()
        headers["Authorization"] = f"Basic {token_b64}"

    def get_json(path: str) -> dict[str, Any] | None:
        req = urllib.request.Request(f"{SONARQUBE_URL}{path}", headers=headers)
        try:
            with urllib.request.urlopen(req, timeout=3) as resp:
                return json.loads(resp.read().decode("utf-8", "replace"))
        except (urllib.error.URLError, TimeoutError, json.JSONDecodeError):
            return None

    status_data = get_json("/api/system/status")
    if not status_data or status_data.get("status") != "UP":
        return result

    result["up"] = 1
    proj = urllib.parse.quote(SONARQUBE_PROJECT_KEY)
    measures = get_json(
        f"/api/measures/component?component={proj}&metricKeys=bugs,vulnerabilities,code_smells,security_hotspots"
    )
    if measures and isinstance(measures.get("component"), dict):
        for item in measures["component"].get("measures", []) or []:
            key = item.get("metric")
            if key in result["metrics"]:
                try:
                    result["metrics"][key] = int(float(item.get("value", 0)))
                except (ValueError, TypeError):
                    pass

    qg = get_json(f"/api/qualitygates/project_status?projectKey={proj}")
    if qg and isinstance(qg.get("projectStatus"), dict):
        qg_status = str(qg["projectStatus"].get("status", "NONE")).upper()
        if qg_status in ("OK", "WARN", "ERROR", "NONE"):
            result["quality_gate"] = qg_status
    return result


def _compute_posture_score(
    vulns: dict[str, int],
    misconfigs: dict[str, int],
    secrets: dict[str, int],
    sast: dict[str, dict[str, int]],
) -> float:
    score = 100.0
    score -= min(35.0, vulns["CRITICAL"] * 10.0 + vulns["HIGH"] * 2.5 + vulns["MEDIUM"] * 0.25)
    score -= min(25.0, misconfigs["CRITICAL"] * 8.0 + misconfigs["HIGH"] * 2.0 + misconfigs["MEDIUM"] * 0.25)
    score -= min(25.0, sum(secrets.values()) * 15.0)
    total_sast_high = sast["bandit"]["HIGH"] + sast["chessbank-sast"]["HIGH"]
    total_sast_med = sast["bandit"]["MEDIUM"] + sast["chessbank-sast"]["MEDIUM"]
    score -= min(15.0, total_sast_high * 5.0 + total_sast_med * 1.5)
    return round(max(0.0, score), 1)


def run_scan() -> dict[str, Any]:
    with _SCAN_LOCK:
        with _STATE_LOCK:
            _STATE["scanning"] = True
        started = time.time()
        findings: list[dict[str, Any]] = []
        errors: list[str] = []

        vulns = _scan_trivy_vulns(findings, errors)
        misconfigs = _scan_trivy_misconfigs(findings, errors)
        secrets = _scan_trivy_secrets(findings, errors)
        bandit_counts = _scan_bandit(findings, errors)
        custom_sast = _scan_static_sast(findings)
        sast = {"bandit": bandit_counts, "chessbank-sast": custom_sast}
        sonar = _poll_sonarqube()
        duration = round(time.time() - started, 2)
        posture = _compute_posture_score(vulns, misconfigs, secrets, sast)

        with _STATE_LOCK:
            _STATE.update({
                "scanning": False,
                "last_scan_ok": len(errors) == 0,
                "last_scan_epoch": round(time.time(), 2),
                "last_scan_duration_seconds": duration,
                "trivy_vulns": vulns,
                "trivy_misconfigs": misconfigs,
                "trivy_secrets": secrets,
                "sast_findings": sast,
                "sonarqube": sonar,
                "posture_score": posture,
                "findings": findings,
                "errors": errors,
            })
            return dict(_STATE)


def _background_loop() -> None:
    while True:
        try:
            run_scan()
        except Exception as exc:  # noqa: BLE001
            with _STATE_LOCK:
                _STATE["scanning"] = False
                _STATE["errors"] = [f"scan loop exception: {exc}"]
        time.sleep(SCAN_INTERVAL_SECONDS)


def _render_prometheus_metrics() -> str:
    sonar = _poll_sonarqube()
    with _STATE_LOCK:
        _STATE["sonarqube"] = sonar
        s = dict(_STATE)

    lines = [
        "# HELP chessbank_security_scanner_up Whether the local DevSecOps security exporter is running.",
        "# TYPE chessbank_security_scanner_up gauge",
        "chessbank_security_scanner_up 1",
        "# HELP chessbank_security_last_scan_timestamp_seconds Unix epoch timestamp of last completed security scan.",
        "# TYPE chessbank_security_last_scan_timestamp_seconds gauge",
        f"chessbank_security_last_scan_timestamp_seconds {s['last_scan_epoch']}",
        "# HELP chessbank_security_scan_duration_seconds Duration of the last full security scan in seconds.",
        "# TYPE chessbank_security_scan_duration_seconds gauge",
        f"chessbank_security_scan_duration_seconds {s['last_scan_duration_seconds']}",
        "# HELP chessbank_security_posture_score Composite ChessBank DevSecOps posture score (0-100).",
        "# TYPE chessbank_security_posture_score gauge",
        f"chessbank_security_posture_score {s['posture_score']}",
        "# HELP chessbank_security_trivy_vulns Software dependency CVEs detected by Trivy SCA.",
        "# TYPE chessbank_security_trivy_vulns gauge",
    ]
    for sev in SEVERITIES:
        lines.append(f'chessbank_security_trivy_vulns{{severity="{sev}"}} {s["trivy_vulns"][sev]}')

    lines.extend([
        "# HELP chessbank_security_trivy_misconfigs Infrastructure/container misconfigurations detected by Trivy IaC.",
        "# TYPE chessbank_security_trivy_misconfigs gauge",
    ])
    for sev in SEVERITIES:
        lines.append(f'chessbank_security_trivy_misconfigs{{severity="{sev}"}} {s["trivy_misconfigs"][sev]}')

    lines.extend([
        "# HELP chessbank_security_trivy_secrets Potential hardcoded secrets detected by Trivy Secret scanner.",
        "# TYPE chessbank_security_trivy_secrets gauge",
    ])
    for sev in SEVERITIES:
        lines.append(f'chessbank_security_trivy_secrets{{severity="{sev}"}} {s["trivy_secrets"][sev]}')

    lines.extend([
        "# HELP chessbank_security_sast_findings Static application security findings by engine and severity.",
        "# TYPE chessbank_security_sast_findings gauge",
    ])
    for engine in ("bandit", "chessbank-sast"):
        for sev in ("HIGH", "MEDIUM", "LOW"):
            lines.append(
                f'chessbank_security_sast_findings{{engine="{engine}",severity="{sev}"}} {s["sast_findings"][engine][sev]}'
            )

    lines.extend([
        "# HELP chessbank_security_sonarqube_up Whether local SonarQube server is reachable and UP.",
        "# TYPE chessbank_security_sonarqube_up gauge",
        f"chessbank_security_sonarqube_up {sonar['up']}",
        "# HELP chessbank_security_sonarqube_metric SonarQube code quality and security metrics.",
        "# TYPE chessbank_security_sonarqube_metric gauge",
    ])
    for metric_name, val in sonar["metrics"].items():
        lines.append(f'chessbank_security_sonarqube_metric{{metric="{metric_name}"}} {val}')

    lines.extend([
        "# HELP chessbank_security_sonarqube_quality_gate SonarQube quality gate status indicator (1=active).",
        "# TYPE chessbank_security_sonarqube_quality_gate gauge",
    ])
    for status_name in ("OK", "WARN", "ERROR", "NONE"):
        val = 1 if sonar["quality_gate"] == status_name else 0
        lines.append(f'chessbank_security_sonarqube_quality_gate{{status="{status_name}"}} {val}')

    return "\n".join(lines) + "\n"


class SecurityHandler(BaseHTTPRequestHandler):
    def log_message(self, format: str, *args: Any) -> None:  # noqa: A002
        return

    def _send_json(self, code: int, payload: dict[str, Any]) -> None:
        body = json.dumps(payload, indent=2).encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self) -> None:  # noqa: N802
        if self.path == "/health":
            with _STATE_LOCK:
                payload = {
                    "status": "healthy",
                    "scanning": _STATE["scanning"],
                    "last_scan_ok": _STATE["last_scan_ok"],
                    "last_scan_epoch": _STATE["last_scan_epoch"],
                }
            self._send_json(200, payload)
        elif self.path == "/metrics":
            body = _render_prometheus_metrics().encode("utf-8")
            self.send_response(200)
            self.send_header("Content-Type", "text/plain; version=0.0.4; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)
        elif self.path == "/report":
            with _STATE_LOCK:
                payload = dict(_STATE)
            self._send_json(200, payload)
        else:
            self._send_json(404, {"error": "Not found"})

    def do_POST(self) -> None:  # noqa: N802
        if self.path == "/scan":
            result = run_scan()
            self._send_json(200, result)
        else:
            self._send_json(404, {"error": "Not found"})


if __name__ == "__main__":
    t = threading.Thread(target=_background_loop, daemon=True)
    t.start()
    server = ThreadingHTTPServer(("0.0.0.0", PORT), SecurityHandler)
    print(f"ChessBank security-monitor listening on :{PORT}", flush=True)
    server.serve_forever()
