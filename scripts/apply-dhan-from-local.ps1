# Apply Dhan ClientId + AccessToken from gitignored backend/appsettings.Development.local.json into user-secrets.
# Does not print secret values.
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$localPath = Join-Path $root "backend\appsettings.Development.local.json"
if (-not (Test-Path $localPath)) {
    Write-Host "Missing $localPath — create it with Dhan:ClientId and Dhan:AccessToken (see appsettings.Development.example.json shape)." -ForegroundColor Red
    exit 1
}
$raw = Get-Content $localPath -Raw
if ($raw -match '"AccessToken"\s*:\s*""' -or $raw -notmatch '"AccessToken"\s*:\s*"[^"]{10,}"') {
    Write-Host "AccessToken missing or empty in local file." -ForegroundColor Red
    exit 1
}
$j = $raw | ConvertFrom-Json
$cid = $j.Dhan.ClientId
$tok = $j.Dhan.AccessToken
if ([string]::IsNullOrWhiteSpace($tok)) { throw "AccessToken empty" }
Push-Location (Join-Path $root "backend")
try {
    if (-not [string]::IsNullOrWhiteSpace($cid)) {
        dotnet user-secrets set "Dhan:ClientId" $cid | Out-Null
    }
    dotnet user-secrets set "Dhan:AccessToken" $tok | Out-Null
    Write-Host "OK: user-secrets updated (Dhan). Restart backend with .\start-app.ps1"
} finally {
    Pop-Location
}
exit 0