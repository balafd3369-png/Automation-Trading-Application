# P0-SEC-003 — fail CI/local when tracked appsettings contain JWT AccessToken values.
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$backend = Join-Path $root "backend"
$pattern = '"AccessToken"\s*:\s*"eyJ[^"]{20,}"'
$failures = @()

Get-ChildItem $backend -Filter "appsettings*.json" -File | ForEach-Object {
    if ($_.Name -match "\.example\.json$") { return }
    $text = Get-Content $_.FullName -Raw
    if ($text -match $pattern) {
        $failures += $_.Name
    }
}

if ($failures.Count -gt 0) {
    Write-Host "FAIL: JWT AccessToken found in: $($failures -join ', ')"
    Write-Host "Use dotnet user-secrets for broker tokens; see docs/CONFIGURATION.md"
    exit 1
}

Write-Host "OK: no JWT in tracked backend/appsettings*.json"
exit 0