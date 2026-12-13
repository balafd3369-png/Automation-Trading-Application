# Seeds Timescale with deterministic NIFTY/BANKNIFTY/FINNIFTY bars (Day 3 Agent C).
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
& (Join-Path $PSScriptRoot "platform-infra.ps1") -Action up
$backend = Join-Path $root "backend"
Push-Location $backend
try {
    $env:Chart__TimescaleConnection = "Host=127.0.0.1;Port=5433;Database=charts;Username=platform;Password=platform"
    dotnet run --no-launch-profile -- --seed-platform-charts
} finally {
    Pop-Location
}