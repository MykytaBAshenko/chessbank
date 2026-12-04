# Okta OIDC Integration Guide for ChessBank

ChessBank's shared authentication extension (`ChessBank.Shared.Auth.ChessBankAuthExtensions`) supports both `LocalJwt` (local/dev) and `Okta` OIDC via configuration flags without code changes.

## 1. Okta Application Setup
1. Create an **OIDC - Single Page Application** in Okta Admin Console for `bank-app` (`https://chessbank.azurewebsites.net`) and `admin-app` (`https://chessbank-admin.azurewebsites.net`).
2. Add a custom `role` claim (`Admin` or `User`) mapped from Okta Groups (`ChessBank-Admins`, `ChessBank-Users`) in the Authorization Server access token.

## 2. Switching Terraform to Okta
Set these variables in `dev` or `prod` (`terraform.tfvars` or Key Vault / CI variables):

```hcl
auth_provider  = "Okta"
okta_authority = "https://<your-okta-domain>.okta.com/oauth2/default"
```

All 8 .NET 8 microservices automatically switch `JwtBearerOptions.Authority` to your Okta issuer and enforce `RequireHttpsMetadata = true`.
