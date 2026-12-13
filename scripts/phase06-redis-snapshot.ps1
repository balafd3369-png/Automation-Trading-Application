# Redis INFO snapshot for Phase 0.6 evidence.
param(
  [string]$ContainerName = "",
  [string]$OutPath = ""
)

$repo = Split-Path -Parent $PSScriptRoot
if (-not $OutPath) { $OutPath = Join-Path $repo "docs\phase0.6\redis-snapshot.txt" }
New-Item -ItemType Directory -Force -Path (Split-Path $OutPath -Parent) | Out-Null

if (-not $ContainerName) {
  $ContainerName = docker ps --filter "ancestor=redis:7-alpine" --format "{{.Names}}" | Select-Object -First 1
}
if (-not $ContainerName) {
  Write-Host "No redis:7-alpine container found. Is platform-infra up?" -ForegroundColor Red
  exit 1
}

$sections = @("memory", "stats", "keyspace")
$lines = @(
  "# Redis snapshot — $((Get-Date).ToUniversalTime().ToString('o'))",
  "# container: $ContainerName",
  ""
)

foreach ($sec in $sections) {
  $lines += "=== INFO $sec ==="
  $lines += (docker exec $ContainerName redis-cli INFO $sec 2>&1)
  $lines += ""
}

$lines += "=== DBSIZE ==="
$lines += (docker exec $ContainerName redis-cli DBSIZE 2>&1)
$lines += ""
$lines += "=== SAMPLE KEYS chart:* (max 25) ==="
$lines += (docker exec $ContainerName redis-cli --scan --pattern "chart:*" 2>&1 | Select-Object -First 25)

$text = $lines -join "`n"
$text | Set-Content -Path $OutPath -Encoding UTF8
Write-Host "Wrote $OutPath"