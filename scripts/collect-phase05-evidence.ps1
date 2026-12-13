# Agent C — Phase 0.5 evidence: golden snapshots + latency stats
param(
  [string]$BaseUrl = "http://127.0.0.1:45211",
  [string]$OutRoot = ""
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
if (-not $OutRoot) { $OutRoot = Join-Path $repo "docs\baseline" }

$goldenDir = Join-Path $OutRoot "Golden-Candles"
New-Item -ItemType Directory -Force -Path $goldenDir | Out-Null

$symbols = @("NIFTY", "BANKNIFTY", "FINNIFTY")
$intervals = @(
  @{ api = "minute"; label = "1m" },
  @{ api = "5minute"; label = "5m" },
  @{ api = "15minute"; label = "15m" }
)

$report = [ordered]@{
  collectedAtUtc = (Get-Date).ToUniversalTime().ToString("o")
  baseUrl = $BaseUrl
  metricsStatus = $null
  symbols = @{}
}

try {
  $m = Invoke-WebRequest -Uri "$BaseUrl/metrics" -UseBasicParsing -TimeoutSec 10
  $report.metricsStatus = $m.StatusCode
} catch {
  $report.metricsStatus = "ERROR: $($_.Exception.Message)"
}

function Get-ChartLatencyMs([string]$symbol, [string]$interval) {
  $url = "$BaseUrl/api/board/chart/$([uri]::EscapeDataString($symbol))?interval=$interval&depth=full"
  $sw = [Diagnostics.Stopwatch]::StartNew()
  $r = Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 180
  $sw.Stop()
  return @{ Ms = [int]$sw.ElapsedMilliseconds; Status = $r.StatusCode; Body = $r.Content; Len = $r.Content.Length }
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
    errors = 0
  }
}

foreach ($sym in $symbols) {
  $symReport = [ordered]@{ coldMs = $null; coldLen = $null; warm = $null; golden = @() }
  # Cold: first request
  $cold = Get-ChartLatencyMs $sym "5minute"
  $symReport.coldMs = $cold.Ms
  $symReport.coldLen = $cold.Len

  # Warm: 10 samples on 5m full
  $warmMs = New-Object System.Collections.Generic.List[int]
  $errors = 0
  for ($i = 0; $i -lt 10; $i++) {
    try {
      $w = Get-ChartLatencyMs $sym "5minute"
      $warmMs.Add($w.Ms)
    } catch { $errors++ }
    Start-Sleep -Milliseconds 150
  }
  $symReport.warm = Get-Percentiles @($warmMs)
  if ($symReport.warm) { $symReport.warm.errors = $errors }

  foreach ($iv in $intervals) {
    $g = Get-ChartLatencyMs $sym $iv.api
    $path = Join-Path $goldenDir "$sym-$($iv.label).json"
    $payload = @{
      symbol = $sym
      interval = $iv.api
      intervalLabel = $iv.label
      capturedAtUtc = (Get-Date).ToUniversalTime().ToString("o")
      latencyMs = $g.Ms
      httpStatus = $g.Status
      responseBytes = $g.Len
      body = ($g.Body | ConvertFrom-Json)
    }
    ($payload | ConvertTo-Json -Depth 20) | Set-Content -Path $path -Encoding UTF8
    $symReport.golden += "$sym-$($iv.label).json"
  }

  $report.symbols[$sym] = $symReport
  Write-Host "$sym cold=$($symReport.coldMs)ms warm p95=$($symReport.warm.p95)ms"
}

$summaryPath = Join-Path $OutRoot "phase05-evidence.json"
($report | ConvertTo-Json -Depth 10) | Set-Content -Path $summaryPath -Encoding UTF8
Write-Host "Wrote $summaryPath and golden files under $goldenDir"