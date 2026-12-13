# Local verification: build backend + Dhan-related unit tests.
# Set credentials in environment (never commit tokens):
#   $env:Dhan__Enabled = 'true'
#   $env:Dhan__ClientId = '1114702285'
#   $env:Dhan__AccessToken = '<from Dhan portal>'
param(
    [switch] $RunApiSmoke
)

$ErrorActionPreference = 'Stop'
$AppRoot = Split-Path $PSScriptRoot -Parent
$Backend = Join-Path $AppRoot 'backend'

Push-Location $Backend
dotnet build TradeWithBeast.csproj -c Release
dotnet test tests\TradeWithBeast.Tests\TradeWithBeast.Tests.csproj -c Release --filter "FullyQualifiedName~Dhan" --no-build

if ($RunApiSmoke) {
    if (-not $env:Dhan__AccessToken -or -not $env:Dhan__ClientId) {
        Write-Host 'Skip smoke: set Dhan__ClientId and Dhan__AccessToken in environment.'
        Pop-Location
        exit 0
    }

    $body = '{"IDX_I":[51]}'
    $headers = @{
        'access-token' = $env:Dhan__AccessToken
        'client-id'    = $env:Dhan__ClientId
        'Content-Type' = 'application/json'
    }
  $resp = Invoke-RestMethod -Method Post -Uri 'https://api.dhan.co/v2/marketfeed/ohlc' -Headers $headers -Body $body
    if ($resp.status -ne 'success') {
        throw "Dhan OHLC smoke failed: $($resp | ConvertTo-Json -Compress)"
    }

    Write-Host 'Dhan OHLC smoke OK (SENSEX segment).'
}

Write-Host 'Local Dhan verification build/tests OK.'
Pop-Location