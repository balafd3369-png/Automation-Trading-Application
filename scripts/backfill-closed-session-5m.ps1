# Backfill 5m history so closed-market charts show a complete last session (Timescale → Redis warm).
# Prereq: m.Stock OTP (creates %AppData%\TradeWithBeast\mstock-session.json) — see docs/phase1a.1/BACKFILL-RUNBOOK.md
param(
    [int]$Days = 12,
    [switch]$IncludePilots
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$backfill = Join-Path $PSScriptRoot "backfill-platform-history.ps1"
$sessionFile = Join-Path $env:APPDATA "TradeWithBeast\mstock-session.json"
if (-not (Test-Path $sessionFile)) {
    Write-Host "m.Stock session missing. Open http://127.0.0.1:45212 → Broker → OTP, then re-run this script." -ForegroundColor Red
    exit 1
}

$indices = @("NIFTY", "BANKNIFTY", "FINNIFTY", "SENSEX", "MIDCPNIFTY")
$pilots = @(
    "RELIANCE", "TCS", "INFY", "HDFCBANK", "ICICIBANK",
    "SBIN", "ITC", "LT", "BHARTIARTL", "KOTAKBANK"
)
$symbols = if ($IncludePilots) { $indices + $pilots } else { $indices }

Write-Host "Closed-session backfill: $($symbols.Count) symbols × 5minute × $Days days" -ForegroundColor Cyan
foreach ($sym in $symbols) {
    Write-Host "`n=== $sym 5minute ===" -ForegroundColor Cyan
    & $backfill -Symbol $sym -Interval 5minute -Days $Days
    if ($LASTEXITCODE -ne 0) {
        Write-Host "FAILED $sym (exit $LASTEXITCODE)" -ForegroundColor Red
        exit $LASTEXITCODE
    }
}

Write-Host "`n--- Timescale bar counts (last traded IST day, 5minute) ---" -ForegroundColor Yellow
$container = "automation-trading-application-timescaledb-1"
$sql = @"
SELECT symbol,
       COUNT(*) AS bars,
       MIN(to_char(bar_time AT TIME ZONE 'Asia/Kolkata', 'HH24:MI')) AS first_ist,
       MAX(to_char(bar_time AT TIME ZONE 'Asia/Kolkata', 'HH24:MI')) AS last_ist
FROM candles
WHERE interval = '5minute'
  AND (bar_time AT TIME ZONE 'Asia/Kolkata')::date = (
        SELECT MAX((bar_time AT TIME ZONE 'Asia/Kolkata')::date)
        FROM candles c2 WHERE c2.symbol = candles.symbol AND c2.interval = '5minute'
      )
GROUP BY symbol
ORDER BY symbol;
"@
docker exec $container psql -U platform -d charts -c $sql

Write-Host "`nTarget: 75/75 bars for index cash 5m (09:15–15:25) on last session." -ForegroundColor Green