param(
    [string]$Environment = "dev",
    [string]$BankUrl = "https://devchessbank.azurewebsites.net",
    [string]$AdminUrl = "https://devchessbank-admin.azurewebsites.net",
    [string]$GatewayUrl = ""
)

$targets = @(
    @{ Name = "BankApp"; Url = $BankUrl },
    @{ Name = "AdminApp"; Url = $AdminUrl }
)
if ($GatewayUrl -ne "") {
    $targets += @{ Name = "GatewayHealth"; Url = "$GatewayUrl/health" }
}

$channels = @()
$failed = 0

foreach ($t in $targets) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $code = 0
    try {
        $resp = Invoke-WebRequest -Uri $t.Url -UseBasicParsing -TimeoutSec 15
        $code = [int]$resp.StatusCode
    } catch {
        $code = 0
    }
    $sw.Stop()
    $ok = if ($code -eq 200) { 1 } else { $failed++; 0 }

    $channels += @{
        channel = "$($t.Name) Up"
        value   = $ok
        unit    = "Custom"
        customunit = "State"
        limitmode = 1
        limitminerror = 1
    }
    $channels += @{
        channel = "$($t.Name) Latency"
        value   = [int]$sw.ElapsedMilliseconds
        unit    = "TimeResponse"
    }
}

$output = @{
    prtg = @{
        result = $channels
        text   = "ChessBank [$Environment] checked $($targets.Count) endpoints ($failed failed)"
    }
}

$output | ConvertTo-Json -Depth 5
if ($failed -gt 0) { exit 1 } else { exit 0 }
