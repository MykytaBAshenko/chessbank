# ChessBank Azure Deployment & CI/CD Guide

## 1. Architecture on Azure (`dev` and `prod`)

| Component | `dev` (Free Tier / Free Trial) | `prod` (HA & Multi-Region DR) |
|---|---|---|
| **Frontends (`*.azurewebsites.net`)** | App Service Linux `B1` (`devchessbank`, `devchessbank-admin`) | App Service Linux `S1` + Autoscale 1–3 @ 80% CPU (`chessbank`, `chessbank-admin`) + DR Standby in `northeurope` (`chessbank-dr`) |
| **8 Microservices + Gateway** | Azure Container Apps (`min 1`, `max 3` @ 80% CPU) | Azure Container Apps (`min 1`, `max 3` @ 80% CPU) |
| **PostgreSQL 16 (6 DBs)** | Flexible Server `B_Standard_B1ms` (Free Tier eligible) | Flexible Server `GP_Standard_D2s_v3`, Zone-Redundant HA, Geo-Redundant Backup, Private VNet/DNS |
| **Kafka Messaging (7 topics)** | Azure Event Hubs Standard (Kafka SASL_SSL `:9093`) | Azure Event Hubs Standard + Auto-Inflate |
| **Storage & AI Vision** | Storage `Standard_LRS` + Computer Vision `F0` (Free) | Storage `Standard_GRS` + Computer Vision `F0` |
| **Observability & Secrets** | Log Analytics + App Insights + Key Vault + Monitor Alerts | Log Analytics + App Insights + Key Vault (Purge Protection) + Monitor Alerts |

---

## 2. One-Time Azure Subscription Bootstrap (Required Before First Apply)

Your `.env` Service Principal (`a5cf9c62-c8dd-4ba3-8574-2bbacab609bc`) currently has `Contributor` scoped to `rg-claude-terraform`, and several Azure Resource Providers (`Microsoft.Web`, `Microsoft.App`, `Microsoft.DBforPostgreSQL`, `Microsoft.ContainerRegistry`, `Microsoft.EventHub`, `Microsoft.Network`, `Microsoft.Insights`) must be registered once by a Subscription Owner/Admin.

Run **once** in Azure Cloud Shell or locally while logged in as your Azure user account:

```bash
bash scripts/azure/bootstrap-azure-subscription.sh
```

Or in PowerShell:

```powershell
./scripts/azure/bootstrap-azure-subscription.ps1
```

---

## 3. GitHub Actions CI/CD Integration (`github.com/MykytaBAshenko/chessbank`)

The workflows in `.github/workflows/ci-validation.yml` and `.github/workflows/cd-azure-deploy.yml` are already wired to `main`:

1. In GitHub repo **Settings → Secrets and variables → Actions**, add the 4 Repository Secrets from your `.env`:
   - `ARM_CLIENT_ID`
   - `ARM_CLIENT_SECRET`
   - `ARM_TENANT_ID`
   - `ARM_SUBSCRIPTION_ID`
2. Create two GitHub Environments under **Settings → Environments**:
   - `dev` (auto-deploys whenever CI passes on `main`)
   - `prod` (add yourself as **Required reviewer** so `prod` requires manual approval)
3. Push to `main`:
   - `ChessBank CI Validation` builds/tests .NET 8 + Angular 19, validates Terraform (`bootstrap`, `dev`, `prod`), and scans IaC with Trivy.
   - `ChessBank CD Azure Deployment` automatically provisions `dev` via Terraform, builds & pushes all 11 containers to ACR, rolls out live images to `https://devchessbank.azurewebsites.net` & `https://devchessbank-admin.azurewebsites.net`, and runs `scripts/azure/smoke-test-azure.ps1`.

---

## 4. Manual Terraform + Ansible Deployment

```bash
set -a && source .env && set +a
ansible-playbook infra/ansible/deploy-azure.yml -e "env=dev tag=v1"
```

For `prod` (never seeds dev accounts or default passwords):

```bash
ansible-playbook infra/ansible/deploy-azure.yml -e "env=prod tag=v1"
```

## 5. Azure DevOps Pipelines

Import `pipelines/azure-pipelines-ci.yml` and `pipelines/azure-pipelines-cd.yml` in Azure DevOps, create Service Connections `ChessBank-Azure-SP`, `ChessBank-SonarQube`, and `ChessBank-Checkmarx`, and configure the `chessbank-prod` Environment approval gate.
