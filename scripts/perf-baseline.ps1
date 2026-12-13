# Phase 0.5 fallback when k6 is not installed — records p50/p95/p99 from HTTP chart API.
param(
  [string]$BaseUrl = "http://127.0.0.1:45211",
  [string]$Symbol = "NIFTY",
  [int]$Iterations = 20
)

$interval = "5minute"
$depth = "full"
$url = "$BaseUrl/api/board/chart/$([uri]::EscapeDataString($Symbol))?interval=$interval&depth=$depth"
$ms = New-Object System.Collections.Generic.List[int]

Write-Host "Baseline fallback: $Symbol x $Iterations -> $url"

for ($i = 0; $i -lt $Iterations; $i++) {
  $sw = [System.Diagnostics.Stopwatch]::StartNew()
  try {
    $null = Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 120
    $sw.Stop()
    $ms.Add([int]$sw.ElapsedMilliseconds)
    Write-Host ("  [{0}] {1}ms" -f ($i + 1), $sw.ElapsedMilliseconds)
  } catch {
    $sw.Stop()
    Write-Host ("  [{0}] ERROR {1}" -f ($i + 1), $_.Exception.Message) -ForegroundColor Red
  }
  Start-Sleep -Milliseconds 200
}

if ($ms.Count -eq 0) {
  Write-Host "No successful samples." -ForegroundColor Red
  exit 1
}

$sorted = $ms | Sort-Object
$p50 = $sorted[[int][Math]::Floor($sorted.Count * 0.50)]
$p95 = $sorted[[int][Math]::Floor($sorted.Count * 0.95)]
$p99 = $sorted[[Math]::Min($sorted.Count - 1, [int][Math]::Floor($sorted.Count * 0.99))]
$avg = [int](($sorted | Measure-Object -Average).Average)

Write-Host ""
Write-Host "Symbol: $Symbol"
Write-Host "Samples: $($sorted.Count)"
Write-Host "p50: ${p50}ms"
Write-Host "p95: ${p95}ms"
Write-Host "p99: ${p99}ms"
Write-Host "avg: ${avg}ms"
Write-Host ""
Write-Host "Copy into docs/PERFORMANCE-BASELINE-PHASE0.5.md"