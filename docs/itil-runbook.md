# ChessBank ITIL v4 Operations, Incident & Disaster Recovery Runbook

## 1. Service Ownership & Architecture Tiers

- **Tier 1 (Critical Financial & Auth)**: `user-management-service`, `balance-service`, PostgreSQL Flexible Server, API Gateway, Event Hubs Kafka.
- **Tier 2 (Core Product & Real-Time)**: `chess-room-service`, `verification-service`, `notification-service`, `bank-app`, `admin-app`.
- **Tier 3 (Social & Tooling)**: `chat-service`, `friendship-service`, Grafana, PRTG, Mailpit/Kafka UI (non-prod).

## 2. Incident Management & Severity SLAs

| Severity | Definition | Response SLA | Escalation |
|---|---|---|---|
| **P1 (Critical)** | Complete outage of `bank-app`, Gateway, or `balance-service`; data integrity risk | 15 min | On-Call DevOps + Engineering Lead |
| **P2 (High)** | Degraded Kafka/Event Hubs lag, verification delays, single microservice restart loop | 30 min | DevOps Engineer |
| **P3 (Medium)** | Non-critical UI bug, single-region DR alert, warning metric threshold (>80% CPU) | 4 hours | Next Sprint / Ops Ticket |

## 3. Change & Release Management

1. **Standard Change**: Application/IaC PRs validated automatically by CI (`ci-validation.yml` / `azure-pipelines-ci.yml`) — requires 100% pass on .NET xUnit tests, Angular builds, `terraform validate`, SonarQube Quality Gate, and Checkmarx SAST.
2. **Normal Change (`dev` → `prod`)**: Automatic deployment to `dev` (`devchessbank.azurewebsites.net`), smoke verification (`smoke-test-azure.ps1`), followed by **Change Advisory / Manual Approval Gate** before `prod` (`chessbank.azurewebsites.net`).
3. **Emergency Change**: Rollback Container Apps / App Service to the previous immutable ACR `<git-sha>` tag via Terraform (`-var="image_tag=<previous-sha>"`) or `az containerapp revision set-mode`.

## 4. Multi-Region Disaster Recovery (RTO / RPO)

- **Target RTO**: < 15 minutes | **Target RPO**: < 5 minutes (PostgreSQL geo-redundant backups + GRS Storage).
- **Primary Region**: `westeurope` | **Standby DR Region**: `northeurope` (`chessbank-dr.azurewebsites.net`).
- Verify standby readiness anytime with:

```bash
ansible-playbook infra/ansible/dr-check.yml
```

## 5. Post-Incident Root Cause Analysis (RCA) Template

- **Incident ID & Severity**:
- **Timeline (UTC)**: Detection → Triage → Mitigation → Resolution
- **Root Cause**:
- **Customer / Financial Impact** (confirm zero negative balances via `balance-service` ledger audit):
- **Corrective & Preventive Actions (CAPA)**:
