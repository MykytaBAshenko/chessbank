# Terraform Infrastructure (Azure Free Tier)

This directory is reserved for reusable Terraform modules targeting Azure Free Tier (`dev` and `prod` environments):
- Azure App Service (F1 Free / B1) for the 8 .NET 8 microservices and 2 Angular apps (with autoscale rules min 1 / max 3 at 80% CPU where tier-supported)
- Azure Blob Storage (identity documents)
- Azure AI Vision (Free F0 tier)
- Azure Database for PostgreSQL Flexible Server
- Networking, Key Vault, and Log Analytics

Use the Service Principal credentials in `.env` (`ARM_CLIENT_ID`, `ARM_CLIENT_SECRET`, `ARM_TENANT_ID`, `ARM_SUBSCRIPTION_ID`) when executing Terraform in the cloud phase.
