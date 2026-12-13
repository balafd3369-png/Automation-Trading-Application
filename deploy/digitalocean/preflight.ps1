# Workstation preflight before upload-release.ps1 (Windows + optional Git Bash).
param(
    [switch] $SkipTests
)

$ErrorActionPreference = 'Stop'
$DeployDir = $PSScriptRoot
$RepoRoot = (Resolve-Path (Join-Path $DeployDir '..\..')).Path
$Artifacts = Join-Path $DeployDir 'artifacts'

function Test-ArtifactLayout {
    $dll = Join-Path $Artifacts 'api\TradeWithBeast.dll'
    $index = Join-Path $Artifacts 'web\index.html'
    if (-not (Test-Path $dll)) {
        throw "Missing $dll — run .\deploy\digitalocean\deploy-release.ps1"
    }
    if (-not (Test-Path $index)) {
        $browserIndex = Join-Path $Artifacts 'web\browser\index.html'
        if (Test-Path $browserIndex) {
            throw "Frontend under web\browser\ — rebuild with current deploy-release.ps1 (expects web\index.html at root)"
        }
        throw "Missing web\index.html — run deploy-release.ps1"
    }

    $rc = Get-Content (Join-Path $Artifacts 'api\TradeWithBeast.runtimeconfig.json') -Raw | ConvertFrom-Json
    if ($rc.runtimeOptions.tfm -ne 'net10.0') {
        throw "Backend must target net10.0; rebuild artifacts"
    }

    $manifest = Get-Content (Join-Path $Artifacts 'build-manifest.json') -Raw | ConvertFrom-Json
    if ($manifest.liveTradingEnabled -ne $false) {
        throw 'build-manifest.json liveTradingEnabled must be false'
    }

    $dllHash = (Get-FileHash $dll -Algorithm SHA256).Hash.ToLowerInvariant()
    $webHash = (Get-FileHash $index -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($manifest.checksums.TradeWithBeastDll -ne $dllHash) {
        throw 'TradeWithBeast.dll checksum does not match build-manifest.json — rebuild'
    }
    if ($manifest.checksums.webIndexHtml -ne $webHash) {
        throw 'web/index.html checksum does not match build-manifest.json — rebuild'
    }

    Write-Host "PASS  Artifacts layout and checksums (PowerShell)"
}

$bash = Get-Command bash -ErrorAction SilentlyContinue
if ($bash) {
    Write-Host "Running deploy/digitalocean/preflight.sh ..."
    & bash (Join-Path $DeployDir 'preflight.sh')
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
} else {
    Write-Warning 'Git Bash not found — running reduced PowerShell preflight only.'
    Test-ArtifactLayout

    $prod = Join-Path $RepoRoot 'backend\appsettings.Production.json'
    $prodJson = Get-Content $prod -Raw | ConvertFrom-Json
    if ($prodJson.LiveTrading.Enabled -ne $false) {
        throw 'LiveTrading.Enabled must be false in appsettings.Production.json'
    }

    $program = Get-Content (Join-Path $RepoRoot 'backend\Program.cs') -Raw
    if ($program -notmatch 'AddTradeWithBeastRateLimiting') {
        throw 'Program.cs missing rate limiting registration'
    }

    if ((git -C $RepoRoot status --porcelain 2>$null)) {
        Write-Warning 'Working tree has uncommitted changes (consider committing before release upload)'
    }
}

if (-not $SkipTests) {
    Write-Host 'Running backend tests (Release) ...'
    Push-Location (Join-Path $RepoRoot 'backend\tests\TradeWithBeast.Tests')
    dotnet test -c Release
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Pop-Location
}

Write-Host 'Preflight: PASS (workstation)'
exit 0