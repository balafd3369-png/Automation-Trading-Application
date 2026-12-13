# Validates task lifecycle transitions and evidence files for agent-workflow.
param(
    [Parameter(Mandatory = $true)]
    [string] $TaskId,
    [string] $Transition = "",
    [switch] $Strict
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent

$registerPath = Join-Path $root "docs\agent-workflow\TASK-REGISTER.json"
if (-not (Test-Path $registerPath)) {
    Write-Error "Missing TASK-REGISTER.json at $registerPath"
}

$reg = Get-Content $registerPath -Raw | ConvertFrom-Json
$task = $reg.tasks | Where-Object { $_.task_id -eq $TaskId } | Select-Object -First 1
if (-not $task) {
    Write-Error "Task $TaskId not found in register"
}

$wfRoot = Join-Path $root "docs\agent-workflow"
$failures = @()

function Require-File($rel) {
    $p = Join-Path $root ($rel -replace "/", "\")
    if (-not (Test-Path $p)) { $script:failures += "Missing file: $rel" }
}

# Dependency gate: P1-VAL-002 needs P1-VAL-001 APPROVED, Stage 3 tasks need P1-VAL-002
if ($TaskId -match "^P5-|^P3-") {
    $s2 = $reg.tasks | Where-Object { $_.task_id -eq "P1-VAL-002" } | Select-Object -First 1
    if ($s2 -and $s2.status -ne "APPROVED") {
        $failures += "Stage 3 / P3 work blocked: P1-VAL-002 status is $($s2.status)"
    }
}

if ($task.dependencies) {
    foreach ($dep in $task.dependencies) {
        $d = $reg.tasks | Where-Object { $_.task_id -eq $dep } | Select-Object -First 1
        if ($d -and $d.status -notin @("APPROVED", "VALIDATION_PASSED", "ARCHITECTURE_APPROVED", "IMPLEMENTATION_COMPLETE", "TEST_PASSED")) {
            if ($Transition -match "IMPLEMENTATION") {
                $failures += "Dependency $dep not ready (status=$($d.status))"
            }
        }
    }
}

# Evidence by status
switch ($task.status) {
    "ARCHITECTURE_APPROVED" { Require-File "docs/agent-workflow/APPROVALS/$TaskId.md" }
    "IMPLEMENTATION_COMPLETE" {
        Require-File "docs/agent-workflow/APPROVALS/$TaskId.md"
        Require-File "docs/agent-workflow/IMPLEMENTATION-REPORTS/$TaskId.md"
    }
    "TEST_PASSED" {
        Require-File "docs/agent-workflow/TEST-REPORTS/$TaskId.md"
    }
    "VALIDATION_PASSED" {
        Require-File "docs/agent-workflow/VALIDATION-REPORTS/$TaskId.md"
    }
    "APPROVED" {
        Require-File "docs/agent-workflow/APPROVALS/$TaskId.md"
        Require-File "docs/agent-workflow/VALIDATION-REPORTS/$TaskId.md"
        $ap = Get-Content (Join-Path $wfRoot "APPROVALS\$TaskId.md") -Raw
        if ($ap -notmatch "final_signoff") { $failures += "APPROVED requires final_signoff in APPROVALS/$TaskId.md" }
    }
}

# Transition guards (must match WORKFLOW-RULES.md)
$allowed = @{
    "ARCHITECTURE_REVIEW"        = @("NEW")
    "ARCHITECTURE_APPROVED"      = @("ARCHITECTURE_REVIEW", "NEW")
    "IMPLEMENTATION_IN_PROGRESS" = @("ARCHITECTURE_APPROVED", "REWORK")
    "IMPLEMENTATION_COMPLETE"    = @("IMPLEMENTATION_IN_PROGRESS")
    "TESTING_IN_PROGRESS"        = @("IMPLEMENTATION_COMPLETE")
    "TEST_PASSED"                = @("TESTING_IN_PROGRESS")
    "TEST_FAILED"                = @("TESTING_IN_PROGRESS")
    "VALIDATION_IN_PROGRESS"     = @("TEST_PASSED")
    "VALIDATION_PASSED"          = @("VALIDATION_IN_PROGRESS")
    "VALIDATION_FAILED"          = @("VALIDATION_IN_PROGRESS")
    "FINAL_ARCHITECTURE_REVIEW"  = @("VALIDATION_PASSED")
    "APPROVED"                   = @("FINAL_ARCHITECTURE_REVIEW")
    "REWORK"                     = @("TEST_FAILED", "VALIDATION_FAILED")
}

if ($Transition -and $allowed.ContainsKey($Transition)) {
    if ($task.status -notin $allowed[$Transition]) {
        $failures += "Cannot transition to $Transition from current status $($task.status)"
    }
    if ($Transition -eq "ARCHITECTURE_APPROVED") {
        Require-File "docs/agent-workflow/APPROVALS/$TaskId.md"
        $ap = Get-Content (Join-Path $wfRoot "APPROVALS\$TaskId.md") -Raw
        if ($ap -notmatch "decision:\s*APPROVED") { $failures += "APPROVALS/$TaskId.md must contain decision: APPROVED" }
    }
    if ($Transition -eq "IMPLEMENTATION_IN_PROGRESS") {
        Require-File "docs/agent-workflow/APPROVALS/$TaskId.md"
    }
    if ($Transition -eq "IMPLEMENTATION_COMPLETE") {
        Require-File "docs/agent-workflow/IMPLEMENTATION-REPORTS/$TaskId.md"
    }
    if ($Transition -in @("TEST_PASSED", "TEST_FAILED")) {
        Require-File "docs/agent-workflow/TEST-REPORTS/$TaskId.md"
    }
    if ($Transition -in @("VALIDATION_PASSED", "VALIDATION_FAILED")) {
        Require-File "docs/agent-workflow/VALIDATION-REPORTS/$TaskId.md"
    }
    if ($Transition -eq "APPROVED") {
        Require-File "docs/agent-workflow/VALIDATION-REPORTS/$TaskId.md"
        $ap = Get-Content (Join-Path $wfRoot "APPROVALS\$TaskId.md") -Raw
        if ($ap -notmatch "final_signoff") { $failures += "APPROVED transition requires final_signoff in APPROVALS/$TaskId.md" }
    }
}

# Credential hygiene (tracked appsettings) — P0-SEC-003 gate
$secretScript = Join-Path $PSScriptRoot "validate-appsettings-secrets.ps1"
if (Test-Path $secretScript) {
    & $secretScript 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) {
        $failures += "validate-appsettings-secrets.ps1 failed (JWT in appsettings)"
    }
}

if ($Strict) {
    & dotnet test (Join-Path $root "backend\tests\TradeWithBeast.Tests\TradeWithBeast.Tests.csproj") `
        --filter "FullyQualifiedName~AppsettingsSecretsHygieneTests" -v q --no-build 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) {
        $failures += "AppsettingsSecretsHygieneTests failed (run dotnet test)"
    }
}

if ($failures.Count -gt 0) {
    Write-Host "VALIDATE_FAIL $TaskId"
    $failures | ForEach-Object { Write-Host "  - $_" }
    exit 1
}

Write-Host "VALIDATE_OK $TaskId status=$($task.status)"
exit 0