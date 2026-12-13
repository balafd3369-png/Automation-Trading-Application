param(
    [ValidateSet("up", "down")]
    [string]$Action = "up"
)

$root = Split-Path $PSScriptRoot -Parent
$compose = Join-Path $root "docker-compose.platform.yml"

if ($Action -eq "up") {
    docker compose -f $compose up -d
    Write-Host "Waiting for Timescale..."
    Start-Sleep -Seconds 8
    Write-Host "Redis: 127.0.0.1:6379  Timescale: 127.0.0.1:5433 (db=charts user=platform)"
} else {
    docker compose -f $compose down
}