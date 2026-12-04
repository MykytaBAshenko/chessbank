#!/usr/bin/env bash
set -euo pipefail

# Run this ONCE as a Subscription Owner / User Access Administrator to:
# 1. Register required Azure Resource Providers on your subscription
# 2. Grant the ChessBank Terraform Service Principal Contributor on the subscription (needed for prod RG creation)

SP_APP_ID="${ARM_CLIENT_ID:-a5cf9c62-c8dd-4ba3-8574-2bbacab609bc}"
SUB_ID="${ARM_SUBSCRIPTION_ID:-e66f3b27-d24f-4e80-9ebd-3a65df646586}"

echo "Setting active subscription: $SUB_ID"
az account set --subscription "$SUB_ID"

PROVIDERS=(
  Microsoft.Web
  Microsoft.App
  Microsoft.DBforPostgreSQL
  Microsoft.ContainerRegistry
  Microsoft.EventHub
  Microsoft.Network
  Microsoft.Insights
  Microsoft.OperationalInsights
  Microsoft.Storage
  Microsoft.CognitiveServices
  Microsoft.KeyVault
)

for p in "${PROVIDERS[@]}"; do
  echo "Registering $p..."
  az provider register --namespace "$p" --wait
done

echo "Granting Contributor on subscription $SUB_ID to Service Principal $SP_APP_ID..."
az role assignment create \
  --assignee "$SP_APP_ID" \
  --role "Contributor" \
  --scope "/subscriptions/$SUB_ID" || true

echo "Bootstrap complete! All Azure Resource Providers are registered."
