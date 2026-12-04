param(
    [string]$BankUrl = "https://devchessbank.azurewebsites.net",
    [string]$AdminUrl = "https://devchessbank-admin.azurewebsites.net",
    [string]$GatewayUrl = ""
)

$ErrorActionPreference = "Stop"

function Test-Endpoint($Url, $Name) {
    Write-Host "Checking $Name ($Url)..."
    $resp = Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 30
    if ($resp.StatusCode -ne 200) {
        throw "$Name returned HTTP $($resp.StatusCode)"
    }
    Write-Host "PASS: $Name -> HTTP 200" -ForegroundColor Green
}

Test-Endpoint $BankUrl "Bank App"
Test-Endpoint $AdminUrl "Admin App"

if ($GatewayUrl -ne "") {
    Test-Endpoint "$GatewayUrl/health" "Gateway /health"
}

$loginBody = @{ usernameOrEmail = "devuser1"; password = "password" } | ConvertTo-Json
try {
    $auth = Invoke-RestMethod -Uri "$BankUrl/api/auth/login" -Method Post -ContentType "application/json" -Body $loginBody -TimeoutSec 20
    if ($auth.token) {
        Write-Host "PASS: devuser1 login through Bank App proxy succeeded!" -ForegroundColor Green
    }
} catch {
    Write-Warning "Seeded devuser1 login skipped or still warming up: $_"
}
