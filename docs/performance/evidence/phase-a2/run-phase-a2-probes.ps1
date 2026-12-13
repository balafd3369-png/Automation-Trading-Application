# Phase A2 — read-only HTTP chart probes (not production code).
param(
  [string]$BaseUrl = "http://127.0.0.1:45211",
  [string]$OutDir = $PSScriptRoot
)

$ErrorActionPreference = "Stop"
function Get-MetricsSnapshot {
  $raw = Invoke-RestMethod -Uri "$BaseUrl/metrics" -TimeoutSec 15
  $hits = if ($raw -match 'redis_chart_hits_total (\d+)') { [int]$Matches[1] } else { -1 }
  $miss = if ($raw -match 'redis_chart_misses_total (\d+)') { [int]$Matches[1] } else { -1 }
  $rate = if ($raw -match 'redis_hit_rate (\d+\.?\d*)') { [double]$Matches[1] } else { -1 }
  return @{ hits = $hits; misses = $miss; rate = $rate; raw = $raw }
}

function Invoke-ChartOnce($symbol) {
  $url = "$BaseUrl/api/board/chart/$([uri]::EscapeDataString($symbol))?interval=5minute&depth=full"
  $sw = [Diagnostics.Stopwatch]::StartNew()
  $r = Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 120
  $sw.Stop()
  return @{
    ms = [int]$sw.ElapsedMilliseconds
    status = $r.StatusCode
    bytes = $r.RawContentLength
    source = $r.Headers["X-Chart-Source"]
    age = $r.Headers["X-Chart-Data-Age"]
    cid = $r.Headers["X-Correlation-Id"]
  }
}

function Invoke-WarmSeries($symbol, [int]$n = 30) {
  $ms = New-Object Collections.Generic.List[int]
  $meta = $null
  for ($i = 0; $i -lt $n; $i++) {
    $meta = Invoke-ChartOnce $symbol
    $ms.Add($meta.ms)
    Start-Sleep -Milliseconds 150
  }
  $sorted = $ms | Sort-Object
  $p50 = $sorted[[int][Math]::Floor($sorted.Count * 0.50)]
  $p95 = $sorted[[int][Math]::Floor($sorted.Count * 0.95)]
  $p99 = $sorted[[Math]::Min($sorted.Count - 1, [int][Math]::Floor($sorted.Count * 0.99))]
  return @{
    p50 = $p50; p95 = $p95; p99 = $p99; max = ($sorted | Measure-Object -Maximum).Maximum
    samples = $sorted.Count; errors = 0
    lastSource = $meta.source; lastBytes = $meta.bytes
    allMs = $sorted
  }
}

function Test-RedisKey($symbol) {
  try {
    $key = "chart:$($symbol.ToUpperInvariant()):5minute:full"
    $ex = docker exec automation-trading-application-redis-1 redis-cli EXISTS $key 2>&1
    return "$key exists=$ex".Trim()
  } catch { return "redis-probe-failed: $_" }
}

function Test-TimescaleMs($symbol) {
  try {
    $sql = "SELECT COUNT(*) FROM candles WHERE symbol='$($symbol.ToUpperInvariant())' AND interval='5minute';"
    $out = docker exec automation-trading-application-timescaledb-1 psql -U platform -d charts -c "\timing on" -c $sql 2>&1 | Out-String
    return $out.Trim()
  } catch { return "timescale-probe-failed: $_" }
}

$symbols = @("NIFTY", "BANKNIFTY", "FINNIFTY")
$report = @()
$pre = Get-MetricsSnapshot

foreach ($sym in $symbols) {
  Write-Host "=== Sequential $sym (cold=1st request, then warm x30) ===" -ForegroundColor Cyan
  Start-Sleep -Seconds 185  # exceed 3-min in-memory legacy cache between symbols
  $m0 = Get-MetricsSnapshot
  $cold = Invoke-ChartOnce $sym
  $warm = Invoke-WarmSeries $sym 30
  $m1 = Get-MetricsSnapshot
  $row = [ordered]@{
    scenario = "${sym}-only"
    cold_ms = $cold.ms
    cold_source = $cold.source
    cold_bytes = $cold.bytes
    warm_p50 = $warm.p50
    warm_p95 = $warm.p95
    warm_p99 = $warm.p99
    warm_max = $warm.max
    redis_key = (Test-RedisKey $sym)
    timescale_probe = (Test-TimescaleMs $sym)
    redis_hits_delta = ($m1.hits - $m0.hits)
    redis_miss_delta = ($m1.misses - $m0.misses)
  }
  $report += [pscustomobject]$row
  $row | ConvertTo-Json | Add-Content (Join-Path $OutDir "sequential-probes.jsonl")
}

$pre | ConvertTo-Json | Set-Content (Join-Path $OutDir "metrics-pre.json")
Get-MetricsSnapshot | ConvertTo-Json | Set-Content (Join-Path $OutDir "metrics-post-sequential.json")
$report | Export-Csv (Join-Path $OutDir "sequential-summary.csv") -NoTypeInformation
Write-Host "Done sequential probes." -ForegroundColor Green