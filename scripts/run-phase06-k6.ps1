# Phase 0.6 — run k6 VU ladder (10 / 50 / 100 / 250 / 500) after chart warm-up.
param(
  [string]$BaseUrl = "http://127.0.0.1:45211",
  [int[]]$VuSteps = @(10, 50, 100, 250, 500),
  [string]$Duration = "60s",
  [switch]$SkipWarmup
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$k6Script = Join-Path $repo "tests\perf\chart-load-scenarios.js"
$outDir = Join-Path $repo "docs\phase0.6\k6"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$k6 = Get-Command k6 -ErrorAction SilentlyContinue
if (-not $k6) {
  Write-Host "k6 not found. Install: winget install GrafanaLabs.k6" -ForegroundColor Red
  exit 1
}

if (-not $SkipWarmup) {
  Write-Host "Warming chart cache for NIFTY, BANKNIFTY, FINNIFTY..."
  foreach ($s in @("NIFTY", "BANKNIFTY", "FINNIFTY")) {
    $u = "$BaseUrl/api/board/chart/$([uri]::EscapeDataString($s))?interval=5minute&depth=full"
    Invoke-RestMethod -Uri $u -TimeoutSec 120 | Out-Null
  }
  Start-Sleep -Seconds 2
}

Push-Location $repo
try {
  foreach ($vus in $VuSteps) {
    Write-Host ""
    Write-Host "=== k6 VUS=$vus duration=$Duration ===" -ForegroundColor Cyan
    & k6 run `
      -e "BASE_URL=$BaseUrl" `
      -e "VUS=$vus" `
      -e "DURATION=$Duration" `
      -e "SUMMARY_DIR=docs/phase0.6/k6" `
      $k6Script
    if ($LASTEXITCODE -ne 0) {
      Write-Host "k6 exited $LASTEXITCODE at VUS=$vus (threshold breach or error)." -ForegroundColor Yellow
    }
    Start-Sleep -Seconds 3
  }
} finally {
  Pop-Location
}

Write-Host ""
Write-Host "Summaries under $outDir and tests\perf\last-chart-load-summary.txt"
Write-Host "Copy p95/p99 into docs\PERFORMANCE-BASELINE-PHASE0.5.md section Phase 0.6"