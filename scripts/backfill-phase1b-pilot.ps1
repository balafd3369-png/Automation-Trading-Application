# Phase 1B — pilot Nifty 50 batch (10 symbols × 3 intervals)
param(
    [int]$Days = 30
)

$ErrorActionPreference = "Stop"
$symbols = @(
    "RELIANCE", "TCS", "INFY", "HDFCBANK", "ICICIBANK",
    "SBIN", "ITC", "LT", "BHARTIARTL", "KOTAKBANK"
)
$intervals = @("minute", "5minute", "15minute")
$scriptDir = $PSScriptRoot
$backfill = Join-Path $scriptDir "backfill-platform-history.ps1"

Write-Host "Phase 1B pilot backfill: $($symbols.Count) symbols × $($intervals.Count) intervals, $Days days" -ForegroundColor Cyan
Write-Host "Requires m.Stock session (see docs/phase1a.1/BACKFILL-RUNBOOK.md)" -ForegroundColor Yellow

foreach ($sym in $symbols) {
    foreach ($iv in $intervals) {
        Write-Host "`n=== $sym $iv ===" -ForegroundColor Cyan
        & $backfill -Symbol $sym -Interval $iv -Days $Days
        if ($LASTEXITCODE -ne 0) {
            Write-Host "FAILED $sym $iv (exit $LASTEXITCODE)" -ForegroundColor Red
            exit $LASTEXITCODE
        }
    }
}

Write-Host "`nPhase 1B pilot backfill complete." -ForegroundColor Green