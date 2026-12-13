# Agent C — Phase 0.6 evidence: warm/cold chart latency, /metrics, Redis/Timescale snapshots.
param(
  [string]$BaseUrl = "http://127.0.0.1:45211",
  [string]$OutRoot = ""
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
if (-not $OutRoot) { $OutRoot = Join-Path $repo "docs\phase0.6" }
New-Item -ItemType Directory -Force -Path $OutRoot | Out-Null

$symbols = @("NIFTY", "BANKNIFTY", "FINNIFTY")

$report = [ordered]@{
  collectedAtUtc = (Get-Date).ToUniversalTime().ToString("o")
  baseUrl = $BaseUrl
  metrics = @{}
  symbols = @{}
}

function Get-Percentiles([int[]]$values) {
  if ($values.Count -eq 0) { return $null }
  $s = $values | Sort-Object
  @{
    n = $s.Count
    p50 = $s[[int][Math]::Floor($s.Count * 0.50)]
    p95 = $s[[int][Math]::Floor($s.Count * 0.95)]
    p99 = $s[[Math]::Min($s.Count - 1, [int][Math]::Floor($s.Count * 0.99))]
    avg = [int](($s | Measure-Object -Average).Average)
  }
}

function Get-ChartMs([string]$url) {
  $sw = [Diagnostics.Stopwatch]::StartNew()
  $r = Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 180
  $sw.Stop()
  @{
    Ms = [int]$sw.ElapsedMilliseconds
    Status = $r.StatusCode
    Source = $r.Headers["X-Chart-Source"]
    Age = $r.Headers["X-Chart-Data-Age"]
  }
}

try {
  $m = Invoke-WebRequest -Uri "$BaseUrl/metrics" -UseBasicParsing -TimeoutSec 15
  $body = $m.Content
  $report.metrics.status = $m.StatusCode
  foreach ($name in @("redis_hit_rate", "signalr_connections", "chart_load_ms", "market_ticks_total")) {
    if ($body -match "(?m)^$name\s+([\d.eE+-]+)") {
      $report.metrics[$name] = $Matches[1]
    }
  }
} catch {
  $report.metrics.status = "ERROR: $($_.Exception.Message)"
}

foreach ($sym in $symbols) {
  $warmUrl = "$BaseUrl/api/board/chart/$([uri]::EscapeDataString($sym))?interval=5minute&depth=full"
  $coldUrl = "$warmUrl&nocache=1"
  $symReport = [ordered]@{}

  try { $symReport.cold = Get-ChartMs $coldUrl } catch { $symReport.coldError = $_.Exception.Message }

  $warmMs = New-Object System.Collections.Generic.List[int]
  for ($i = 0; $i -lt 15; $i++) {
    try {
      $w = Get-ChartMs $warmUrl
      $warmMs.Add($w.Ms)
    } catch { $symReport.warmErrors = ($symReport.warmErrors + 1) }
    Start-Sleep -Milliseconds 120
  }
  $symReport.warm = Get-Percentiles @($warmMs)
  $report.symbols[$sym] = $symReport
  $p95 = $symReport.warm.p95
  Write-Host "$sym cold=$($symReport.cold.Ms)ms warm p95=${p95}ms"
}

$redisScript = Join-Path $PSScriptRoot "phase06-redis-snapshot.ps1"
$tsScript = Join-Path $PSScriptRoot "phase06-timescale-snapshot.ps1"
& $redisScript
& $tsScript

$summaryPath = Join-Path $OutRoot "phase06-evidence.json"
($report | ConvertTo-Json -Depth 8) | Set-Content -Path $summaryPath -Encoding UTF8
Write-Host "Wrote $summaryPath"