# Timescale row counts + read latency probe for Phase 0.6.
param(
  [string]$ContainerName = "",
  [string]$OutPath = ""
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
if (-not $OutPath) { $OutPath = Join-Path $repo "docs\phase0.6\timescale-snapshot.txt" }
New-Item -ItemType Directory -Force -Path (Split-Path $OutPath -Parent) | Out-Null

if (-not $ContainerName) {
  $ContainerName = docker ps --filter "ancestor=timescale/timescaledb:latest-pg16" --format "{{.Names}}" | Select-Object -First 1
  if (-not $ContainerName) {
    $ContainerName = docker ps --filter "name=timescale" --format "{{.Names}}" | Select-Object -First 1
  }
}

if (-not $ContainerName) {
  Write-Host "No Timescale container found. Run .\scripts\platform-infra.ps1" -ForegroundColor Red
  exit 1
}

function Invoke-TsSql([string]$sql) {
  docker exec $ContainerName psql -U platform -d charts -v ON_ERROR_STOP=1 -q -c $sql 2>&1
}

$lines = @(
  "# Timescale snapshot — $((Get-Date).ToUniversalTime().ToString('o'))",
  "# container: $ContainerName",
  ""
)

$lines += "=== total rows ==="
$lines += (Invoke-TsSql "SELECT COUNT(*) AS total_rows FROM candles;")

$lines += ""
$lines += "=== rows by symbol / interval ==="
$lines += (Invoke-TsSql @"
SELECT symbol, interval, COUNT(*) AS rows
FROM candles
GROUP BY symbol, interval
ORDER BY symbol, interval;
"@)

$lines += ""
$lines += "=== relation size (bytes) ==="
$lines += (Invoke-TsSql "SELECT pg_total_relation_size('candles') AS relation_bytes;")

$lines += ""
$lines += "=== EXPLAIN ANALYZE — NIFTY 5minute last 500 bars ==="
$lines += (Invoke-TsSql @"
EXPLAIN (ANALYZE, BUFFERS, FORMAT TEXT)
SELECT open, high, low, close, volume, bar_time
FROM candles
WHERE symbol = 'NIFTY' AND interval = '5minute'
ORDER BY bar_time DESC
LIMIT 500;
"@)

$text = $lines -join "`n"
$text | Set-Content -Path $OutPath -Encoding UTF8
Write-Host "Wrote $OutPath"