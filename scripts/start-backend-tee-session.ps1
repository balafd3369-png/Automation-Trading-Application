# One controlled backend start with worker log capture (1D.1 triage — does not fix anything).
# After m.Stock OTP, wait ~1 min, then: .\scripts\grep-worker-log.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$backend = Join-Path $root 'backend'
$evidence = Join-Path $root 'docs\phase1d.1\evidence'
New-Item -ItemType Directory -Force -Path $evidence | Out-Null

$stamp = Get-Date -Format 'yyyyMMdd-HHmm'
$log = Join-Path $evidence "worker-$stamp.log"

Write-Host "Stopping old processes..." -ForegroundColor Yellow
& (Join-Path $root 'stop-app.ps1')

$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Chart__DataPlane = 'Platform'
$env:Chart__PlatformWorkerEnabled = 'true'
$env:Chart__PlatformEquityLiveEnabled = 'true'
$env:Chart__PlatformEquityLiveMaxSymbols = '3'
$env:Chart__PlatformWorkerDemoTicks = 'false'

Push-Location $backend
dotnet build -v q
if ($LASTEXITCODE -ne 0) {
    Pop-Location
    throw 'Backend build failed.'
}

Write-Host ""
Write-Host "Logging ALL backend stdout/stderr to:" -ForegroundColor Cyan
Write-Host "  $log" -ForegroundColor White
Write-Host ""
Write-Host "1. Leave this window open." -ForegroundColor Yellow
Write-Host "2. Start frontend separately if needed: cd frontend; npm start" -ForegroundColor Yellow
Write-Host "3. Log in to m.Stock on UI, wait ~60s during market hours." -ForegroundColor Yellow
Write-Host "4. In another PowerShell: .\scripts\grep-worker-log.ps1" -ForegroundColor Yellow
Write-Host ""

dotnet run --no-launch-profile --urls http://0.0.0.0:45211 2>&1 | Tee-Object -FilePath $log
Pop-Location