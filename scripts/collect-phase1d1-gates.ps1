# Phase 1D.1 — snapshot metrics + SQL + API + Redis (paste into sign-off template).
# Run at T0; wait ~5 min; run again at T1. Compare buckets/closes/TTL payloads.
param(
    [ValidateSet(1, 2, 3)]
    [int] $Stage = 1,
    [string] $Label = 'T0',
    [string[]] $Symbols,
    [string] $PgContainer = 'automation-trading-application-timescaledb-1',
    [string] $RedisContainer = 'automation-trading-application-redis-1',
    [string] $ApiBase = 'http://127.0.0.1:45211'
)

$ErrorActionPreference = 'Stop'

if (-not $Symbols) {
    $Symbols = switch ($Stage) {
        1 { @('RELIANCE', 'TCS', 'INFY') }
        2 { @('RELIANCE', 'TCS', 'INFY', 'HDFCBANK', 'ICICIBANK', 'SBIN', 'ITC', 'LT', 'BHARTIARTL', 'KOTAKBANK') }
        3 {
            Write-Warning 'Stage 3: pass -Symbols explicitly or extend this script with Nifty50 list.'
            @('RELIANCE', 'TCS', 'INFY')
        }
    }
}

$inList = ($Symbols | ForEach-Object { "'$_'" }) -join ', '
$expectedSqlRows = $Symbols.Count * 3
$stamp = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'

Write-Host "=== Phase 1D.1 Stage $Stage gate snapshot [$Label] @ $stamp (local clock) ===" -ForegroundColor Cyan
Write-Host "Symbols ($($Symbols.Count)): $($Symbols -join ', ')" -ForegroundColor Gray
Write-Host "SQL 1A/1B expect $expectedSqlRows rows each (symbols x 3 intervals)" -ForegroundColor Gray

Write-Host "`n--- Metrics ---" -ForegroundColor Yellow
try {
    (Invoke-WebRequest -Uri "$ApiBase/metrics" -UseBasicParsing).Content |
        Select-String 'market_ticks_total|worker_candle_builds_total|market_feed_freshness_seconds|ws_reconnects_total'
} catch {
    Write-Warning "Metrics unreachable: $_"
}

Write-Host "`n--- SQL 1A ($expectedSqlRows rows today) ---" -ForegroundColor Yellow
docker exec $PgContainer psql -U platform -d charts -c @"
SELECT symbol, interval, MAX(bar_time) AS latest_bucket, COUNT(*) AS bars_today
FROM candles
WHERE symbol IN ($inList)
  AND bar_time::date = CURRENT_DATE
GROUP BY symbol, interval
ORDER BY symbol, interval;
"@

Write-Host "`n--- SQL 1B (tail source) ---" -ForegroundColor Yellow
docker exec $PgContainer psql -U platform -d charts -c @"
SELECT DISTINCT ON (symbol, interval)
       symbol, interval, bar_time, close, source
FROM candles
WHERE symbol IN ($inList)
  AND bar_time::date = CURRENT_DATE
ORDER BY symbol, interval, bar_time DESC;
"@

Write-Host "`n--- API 5minute fast ---" -ForegroundColor Yellow
$apiRows = foreach ($sym in $Symbols) {
    $c = Invoke-RestMethod "$ApiBase/api/board/chart/${sym}?interval=5minute&depth=fast"
    $t = $c.candles[-1]
    $utc = [DateTimeOffset]::FromUnixTimeSeconds([long]$t.time).ToString('yyyy-MM-dd HH:mm:ss ''UTC''')
    [PSCustomObject]@{
        sym         = $sym
        chartSource = $c.chartSource
        bars        = $c.candles.Count
        tailUtc     = $utc
        close       = $t.close
    }
}
$apiRows | Format-Table -AutoSize

Write-Host "`n--- Redis chart keys ---" -ForegroundColor Yellow
foreach ($sym in $Symbols) {
    $key = "chart:${sym}:5minute:full"
    $ttl = docker exec $RedisContainer redis-cli TTL $key
    $payload = docker exec $RedisContainer redis-cli --raw GET $key 2>$null
    if ([string]::IsNullOrEmpty($payload)) {
        Write-Output "${sym}: TTL=$ttl (missing)"
        continue
    }
    $bytes = [Text.Encoding]::UTF8.GetBytes($payload)
    $sha = [System.Security.Cryptography.SHA256]::Create().ComputeHash($bytes)
    $short = [BitConverter]::ToString($sha).Replace('-', '').Substring(0, 16)
    Write-Output "${sym}: TTL=$ttl payloadSha16=$short STRLEN=$($payload.Length)"
}

Write-Host "`n--- SignalR (manual) ---" -ForegroundColor Yellow
Write-Host "  node tests/perf/signalr-fanout.mjs -BaseUrl $ApiBase -Symbol <SYM> -Clients 1 -DurationSec 45"
foreach ($sym in $Symbols) {
    Write-Host "  # $sym"
}