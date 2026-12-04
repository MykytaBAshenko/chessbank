# ChessBank Kubernetes & AKS Deployment Matrix

ChessBank supports 6 parallel deployment topologies:

| # | Environment | Orchestrator | Cloud Naming / Hosts | Terraform Env | Kustomize / Compose |
|---|---|---|---|---|---|
| 1 | Local Containers | Docker Compose | `localhost` | — | `docker-compose.yml` |
| 2 | Dev Containers | Azure Container Apps | `devchessbank` | `infra/terraform/environments/dev` | `infra/ansible/deploy-azure.yml -e env=dev` |
| 3 | Prod Containers | Azure Container Apps | `chessbank` | `infra/terraform/environments/prod` | `infra/ansible/deploy-azure.yml -e env=prod` |
| 4 | **Local Kubernetes** | Docker Desktop (`docker-desktop`) | `chessbank.local` / `admin.chessbank.local` | — | `infra/k8s/overlays/local` |
| 5 | **Dev Kubernetes (AKS)** | Azure AKS (`devchessbankaks-aks`) | `devchessbankaks.*` | `infra/terraform/environments/dev-aks` | `infra/k8s/overlays/dev-aks` |
| 6 | **Prod Kubernetes (AKS)** | Azure AKS (`chessbankaks-aks`) | `chessbankaks.*` | `infra/terraform/environments/prod-aks` | `infra/k8s/overlays/prod-aks` |

## Autoscaling
- **Pod HorizontalPodAutoscaler (`autoscaling/v2`)**: Enabled for all 11 workloads (8 microservices, `gateway`, `bank-app`, `admin-app`) targeting 70% CPU / 80% memory:
  - `local` / `dev-aks`: `minReplicas: 1`, `maxReplicas: 4`
  - `prod-aks`: `minReplicas: 2`, `maxReplicas: 8` + `PodDisruptionBudget` (`minAvailable: 1`)
- **Cluster Autoscaler (`auto_scaling_enabled = true`)**:
  - `devchessbankaks`: 1–4 `Standard_D2s_v3` nodes
  - `chessbankaks`: 2–6 `Standard_D4s_v3` nodes across Availability Zones `1, 2, 3`

## Security & Observability
- Restricted non-root `securityContext` (`runAsNonRoot: true`, `readOnlyRootFilesystem: true`, `capabilities.drop: ["ALL"]`, `seccompProfile: RuntimeDefault`)
- Namespace-scoped `NetworkPolicy` default-deny ingress with explicit allow rules for frontends -> gateway -> microservices -> infra/monitoring
- Azure AKS RBAC, OIDC/Workload Identity, Azure Key Vault Secrets Store CSI Provider (`Key Vault Secrets User`), Azure CNI + Network Policy, Diagnostic Settings (`kube-apiserver`, `kube-audit`, `cluster-autoscaler`), OMS Log Analytics, Azure Monitor Managed Prometheus (`monitor_metrics`), and Azure Front Door Premium WAF (`prod-aks`)
- In-cluster Prometheus (`k8s-prometheus`) scraping `/metrics` on all pods

## Usage
```bash
# Local K8s (Docker Desktop)
make k8s-local-up
make k8s-local-status
make k8s-local-down

# Azure Dev AKS (devchessbankaks)
make k8s-dev-deploy
make k8s-dev-destroy

# Azure Prod AKS (chessbankaks)
make k8s-prod-deploy
make k8s-prod-destroy
```
