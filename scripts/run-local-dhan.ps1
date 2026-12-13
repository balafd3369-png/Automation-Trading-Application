# Run API + optional Angular dev server with Dhan reference feed (credentials via env only).
param(
    [int] $ApiPort = 45211
)

$ErrorActionPreference = 'Stop'
$AppRoot = Split-Path $PSScriptRoot -Parent
$Backend = Join-Path $AppRoot 'backend'
$Frontend = Join-Path $AppRoot 'frontend'

foreach ($k in @('Dhan__Enabled','Dhan__ClientId','Dhan__AccessToken')) {
    if (-not (Get-Item "Env:$k" -ErrorAction SilentlyContinue)) {
        Write-Host "Set environment variables first (do not commit tokens):"
        Write-Host "  `$env:Dhan__Enabled = 'true'"
        Write-Host "  `$env:Dhan__ClientId = '<your client id>'"
        Write-Host "  `$env:Dhan__AccessToken = '<from Dhan portal>'"
        exit 2
    }
}

$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:SystemIdentity__AllowAnonymousLocalUser = 'true'
$env:ASPNETCORE_URLS = "http://0.0.0.0:$ApiPort"

Write-Host "Starting API on http://127.0.0.1:$ApiPort ..."
Start-Process powershell -ArgumentList @(
    '-NoExit', '-Command',
    "Set-Location '$Backend'; dotnet run -c Release --project TradeWithBeast.csproj"
)

Write-Host "Starting Angular dev server (proxy to API) ..."
Start-Process powershell -ArgumentList @(
    '-NoExit', '-Command',
    "Set-Location '$Frontend'; npm run start"
)

Write-Host @"
Open http://localhost:4200 (or frontend port shown).
Verify:
  - Status feed mentions Dhan reference during market hours
  - SENSEX LTP ~ Dhan app
  - GET /api/board/chart/SENSEX?interval=5minute returns many candles with closes ~82k (live market)
"@