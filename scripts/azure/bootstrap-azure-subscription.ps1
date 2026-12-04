param(
    [string]$SubscriptionId = "e66f3b27-d24f-4e80-9ebd-3a65df646586",
    [string]$ServicePrincipalAppId = "a5cf9c62-c8dd-4ba3-8574-2bbacab609bc"
)

$ErrorActionPreference = "Stop"

Write-Host "Setting Azure subscription $SubscriptionId..." -ForegroundColor Cyan
az account set --subscription $SubscriptionId

$providers = @(
    "Microsoft.Web",
    "Microsoft.App",
    "Microsoft.DBforPostgreSQL",
    "Microsoft.ContainerRegistry",
    "Microsoft.EventHub",
    "Microsoft.Network",
    "Microsoft.Insights",
    "Microsoft.OperationalInsights",
    "Microsoft.Storage",
    "Microsoft.CognitiveServices",
    "Microsoft.KeyVault"
)

foreach ($p in $providers) {
    Write-Host "Registering provider $p..."
    az provider register --namespace $p --wait
}

Write-Host "Assigning Contributor on subscription scope to Service Principal $ServicePrincipalAppId..."
az role assignment create --assignee $ServicePrincipalAppId --role "Contributor" --scope "/subscriptions/$SubscriptionId"

Write-Host "Azure subscription bootstrap complete." -ForegroundColor Green
