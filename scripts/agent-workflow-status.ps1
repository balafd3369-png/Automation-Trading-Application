# Prints workflow dashboard and runs light validation on active tasks.
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$registerPath = Join-Path $root "docs\agent-workflow\TASK-REGISTER.json"
$reg = Get-Content $registerPath -Raw | ConvertFrom-Json

Write-Host "=== Trade With Beast Agent Workflow ===" -ForegroundColor Cyan
Write-Host "Register version $($reg.version) updated $($reg.updated_at)"
Write-Host ""

$byStatus = $reg.tasks | Group-Object status | Sort-Object Name
foreach ($g in $byStatus) {
    Write-Host "[$($g.Name)]" -ForegroundColor Yellow
    $g.Group | ForEach-Object { Write-Host "  $($_.task_id)  $($_.description.Substring(0, [Math]::Min(60, $_.description.Length)))..." }
}
Write-Host ""

$nextImpl = $reg.tasks | Where-Object {
    $_.status -eq "ARCHITECTURE_APPROVED" -and $_.implementation_status -eq "NOT_STARTED"
} | Select-Object -First 1
if ($nextImpl) {
    Write-Host "Next implementation-ready: $($nextImpl.task_id)" -ForegroundColor Green
}

$pendingFinal = $reg.tasks | Where-Object {
    $_.status -eq "VALIDATION_PASSED" -and -not $_.final_approval
}
foreach ($t in $pendingFinal) {
    Write-Host "Needs architecture final_signoff: $($t.task_id)" -ForegroundColor Magenta
}

Write-Host ""
Write-Host "Running credential + task evidence checks..."
$testScript = Join-Path $PSScriptRoot "validate-agent-workflow.ps1"
foreach ($t in $reg.tasks) {
    if ($t.status -in @("ARCHITECTURE_APPROVED", "IMPLEMENTATION_COMPLETE", "TEST_PASSED", "VALIDATION_PASSED", "APPROVED")) {
        & $testScript -TaskId $t.task_id 2>&1 | Out-String | ForEach-Object { if ($_ -match "VALIDATE_") { Write-Host $_ } }
    }
}

# Hygiene tests (no rebuild)
Push-Location (Join-Path $root "backend")
dotnet test tests\TradeWithBeast.Tests\TradeWithBeast.Tests.csproj `
    --filter "FullyQualifiedName~AppsettingsSecretsHygieneTests" -v q --no-build 2>&1 | Out-Null
$hygiene = if ($LASTEXITCODE -eq 0) { "PASS" } else { "FAIL or skip (build first)" }
Pop-Location
Write-Host "AppsettingsSecretsHygieneTests: $hygiene"
& (Join-Path $PSScriptRoot "validate-appsettings-secrets.ps1") 2>&1 | ForEach-Object {
    if ($_ -match "^OK:|^FAIL:") { Write-Host "validate-appsettings-secrets: $_" }
}