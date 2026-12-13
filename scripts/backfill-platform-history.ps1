# m.Stock historical → Timescale → Redis warm (Phase 1A.1 Task 1)
param(
    [string]$Symbol = "NIFTY",
    [string]$Interval = "5minute",
    [int]$Days = 30,
    [switch]$KeepSynthetic
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$prevEap = $ErrorActionPreference
try {
    $ErrorActionPreference = "Continue"
    & (Join-Path $PSScriptRoot "platform-infra.ps1") -Action up 2>&1 | Out-Null
} finally {
    $ErrorActionPreference = $prevEap
}
$backend = Join-Path $root "backend"
Push-Location $backend
try {
    $env:ASPNETCORE_ENVIRONMENT = "Development"
    $env:Chart__TimescaleConnection = "Host=127.0.0.1;Port=5433;Database=charts;Username=platform;Password=platform"
    $env:Chart__RedisConnection = "127.0.0.1:6379"
    $argList = @(
        "run", "--no-launch-profile", "--",
        "--backfill-platform-history",
        "--symbol", $Symbol,
        "--interval", $Interval,
        "--days", "$Days"
    )
    if ($KeepSynthetic) {
        $argList += "--keep-synthetic"
    }
    dotnet @argList
} finally {
    Pop-Location
}