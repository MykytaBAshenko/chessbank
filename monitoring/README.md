# ChessBank Observability & DevSecOps Security Monitoring

ChessBank uses a **dual-layer monitoring & security architecture** spanning local Docker Compose and Azure (`dev` / `prod`).

## 1. Local Full-Stack Observability (`docker-compose.monitoring.yml`)

Start the entire ChessBank + Monitoring + Security stack locally:

```bash
make monitoring-up
```

### Components & Endpoints
| Component | URL | Purpose | Credentials |
|---|---|---|---|
| **Grafana** | http://localhost:3000 | Pre-provisioned dashboards (`Platform & Microservices Observability` + `Security & Compliance (DevSecOps)`) | `admin` / `password` (or anonymous viewer) |
| **Prometheus** | http://localhost:9090 | Metrics scraper + alerting rules evaluator (`/targets`, `/alerts`, `/rules`) | — |
| **Alertmanager** | http://localhost:9093 | Routes firing alerts to Mailpit SMTP (`devops-alerts@chessbank.local`) | — |
| **Mailpit** | http://localhost:8025 | Captures alert emails + app notification emails locally | — |
| **Security Monitor** | http://localhost:9105/report | Continuous Trivy (SCA + IaC + Secrets), Bandit Python SAST, C#/TS static SAST, and optional SonarQube exporter (`/metrics`, `POST /scan`) | — |
| **Blackbox Exporter** | http://localhost:9115 | HTTP 2xx probes against Gateway, `bank-app`, `admin-app`, all 8 `/health/ready`, and live AWS AI Verify | — |
| **Postgres Exporter** | http://localhost:9187/metrics | Database connection pool, commits, rollbacks, deadlocks, cache hits | — |
| **SonarQube (Optional)** | http://localhost:9000 | Local SonarQube Community Edition (`make sonarqube-up`) | `admin` / `password` |

### Microservice Telemetry (`/metrics`)
All 8 .NET 8 services load `UseChessBankServiceDefaults()` in `ChessBank.Shared` (`prometheus-net.AspNetCore` + `SecurityMetricsMiddleware`):
- Standard ASP.NET Core metrics: `http_requests_received_total`, `http_request_duration_seconds_bucket`, `process_working_set_bytes`, GC/threadpool counters.
- Security runtime metrics: `chessbank_security_auth_failures_total` (HTTP 401/403), `chessbank_security_client_errors_total` (HTTP 400/429), `chessbank_security_server_errors_total` (HTTP 5xx), and `chessbank_service_info`.
- `/metrics` is scraped internally on `chessbank-net` and is **not** exposed publicly through the Nginx API Gateway.

### Manual Scan Trigger
```bash
make security-scan
```

## 2. Cloud Mapping (Azure `dev` & `prod` + CI/CD)

| Layer | Local Docker | Azure `dev` / `prod` & CI/CD |
|---|---|---|
| **App & Runtime Telemetry** | Prometheus scraping `/metrics` + Grafana | Container Apps metrics + Log Analytics + Application Insights (`infra/terraform/modules/security`) + `/health/live` probes (`compute_backend`) |
| **Endpoint & DB Availability** | Blackbox Exporter + Postgres Exporter + Alertmanager -> Mailpit | Azure Monitor Metric Alerts + Action Group (`infra/terraform/modules/monitoring`) + `monitoring/prtg/` external checks |
| **Perimeter & Auth Security** | `SecurityMetricsMiddleware` (401/403/429 counters) | Azure Front Door WAF (OWASP 2.1, Bot Manager 1.0, Rate Limiting in `infra/terraform/modules/waf`) + WAF Log Analytics |
| **SCA / IaC / Secrets / SAST** | `chessbank-security-monitor` (Trivy + Bandit + C#/TS SAST) + optional `sonarqube` | Azure DevOps `pipelines/templates/security-scans.yml` (Trivy IaC + SCA + Secrets, SonarQube, Checkmarx) |
