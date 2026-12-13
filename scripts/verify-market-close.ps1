<#
.SYNOPSIS
  Phase 2 daily market-close verification (indices, read-only).

.PARAMETER Checkpoint
  1535 or 1545 (or custom).

.EXIT CODES
  0 PASS | 1 WARN | 2 FAIL
#>
[CmdletBinding()]
param(
    [string] $Checkpoint = 'manual',
    [string] $BaseUrl = 'http://127.0.0.1:45211',
    [string] $Interval = '5minute'
)

$ErrorActionPreference = 'Stop'
$ScriptRoot = $PSScriptRoot
. (Join-Path $ScriptRoot 'lib\DailyVerification.Common.ps1')

$Indices = @('NIFTY', 'BANKNIFTY', 'FINNIFTY', 'MIDCPNIFTY', 'SENSEX')
$ist = Get-IstNow
$dayStamp = Get-TradingDayStamp
$sessionDate = $ist.ToString('yyyy-MM-dd')
$envLabel = "BaseUrl=$BaseUrl; session=$sessionDate"

Write-Host '=== DAILY MARKET CLOSE VERIFICATION ===' -ForegroundColor Cyan
Write-Host "Checkpoint: $Checkpoint | IST: $($ist.ToString('yyyy-MM-dd HH:mm:ss'))"

$board = Invoke-RestMethod -Uri "$BaseUrl/api/board" -TimeoutSec 120
$zoneHealth = Invoke-RestMethod -Uri "$BaseUrl/api/board/zone-health" -TimeoutSec 120
$maps = New-BoardFormulaMap $board $zoneHealth.rows
$failMap = $maps.FailReason
$formulaOk = $maps.FormulaOk

$rows = @()
$allFailures = @()

foreach ($name in $Indices) {
    $reasons = @()
    $row = $board.symbols | Where-Object { $_.name -eq $name } | Select-Object -First 1
    if (-not $row) {
        $reasons += 'not-on-board'
        $rows += [pscustomobject]@{
            symbol = $name; chart = 'FAIL'; zones = 'FAIL'; parity = 'FAIL'; completeness = 'FAIL'
            overall = 'FAIL'; expectedBars = 75; actualBars = 0; completenessPct = 0; platformTrusted = $false
            lastCandleClose = 0; boardLast = 0; zonesVerified = $false
        }
        $allFailures += Get-FailureAnalysis $name $reasons 'missing board row'
        continue
    }

    $zonesVerdict = if ($row.zonesVerified -and $formulaOk[$row.name] -eq $true) { 'PASS' } else { 'FAIL' }
    if ($zonesVerdict -eq 'FAIL') {
        if ($failMap[$name]) { $reasons += "$($failMap[$name])" } else { $reasons += 'zones-not-verified' }
    }

    $chartVerdict = 'FAIL'
    $lastClose = [decimal]0
    $chartLast = [decimal]0
    try {
        $ch = Invoke-ChartFetch $BaseUrl $name $Interval
        $chartVerdict = $ch.chartVerdict
        $lastClose = $ch.lastClose
        $chartLast = $ch.chartLast
        if ($chartVerdict -eq 'FAIL') { $reasons += 'chart-empty' }
    } catch {
        $reasons += 'chart-empty'
    }

    $parityVerdict = Get-WorstVerdict @(
        (Get-ParityVerdict ([decimal]$row.last) $lastClose),
        (Get-ParityVerdict ([decimal]$row.last) $chartLast),
        (Get-ParityVerdict $chartLast $lastClose)
    )
    if ($parityVerdict -eq 'FAIL') { $reasons += 'parity-fail' }

    $compVerdict = 'FAIL'
    $expected = 75
    $actual = 0
    $pct = [decimal]0
    $platformTrusted = $false
    try {
        $co = Invoke-CompletenessFetch $BaseUrl $name $Interval $sessionDate
        $expected = [int]$co.expectedBars
        $actual = [int]$co.actualBars
        $pct = $co.completenessPct
        $compVerdict = $co.verdict
        $platformTrusted = $co.platformTrusted
        if ($compVerdict -eq 'FAIL') { $reasons += 'completeness-fail' }
        if (-not $platformTrusted) { $reasons += 'platform-not-trusted' }
    } catch {
        $reasons += 'completeness-fail'
    }

    $overall = Get-WorstVerdict @($chartVerdict, $zonesVerdict, $parityVerdict, $compVerdict)
    if ($overall -ne 'PASS') {
        $evidence = "bars=$actual/$expected pct=$pct lastClose=$lastClose boardLast=$($row.last)"
        $allFailures += Get-FailureAnalysis $name ($reasons | Select-Object -Unique) $evidence
    }

    $rows += [pscustomobject]@{
        symbol            = $name
        chart             = $chartVerdict
        zones             = $zonesVerdict
        parity            = $parityVerdict
        completeness      = $compVerdict
        overall           = $overall
        expectedBars      = $expected
        actualBars        = $actual
        completenessPct   = $pct
        platformTrusted   = $platformTrusted
        lastCandleClose   = $lastClose
        boardLast         = $row.last
        zonesVerified     = $row.zonesVerified
        zoneSource        = $row.zoneSource
        b2 = $row.b2; b1 = $row.b1; s = $row.s; s1 = $row.s1; s2 = $row.s2
    }
}

$slo = New-SloSnapshot $zoneHealth $rows

Write-Host ''
$rows | Format-Table symbol, overall, actualBars, expectedBars, completenessPct, platformTrusted, parity, zones -AutoSize

$repoRoot = Join-Path $ScriptRoot '..'
$evidenceDir = Join-Path $repoRoot 'docs\phase1d.1\evidence'
$verificationDir = Join-Path $repoRoot 'docs\verification'
New-Item -ItemType Directory -Path $evidenceDir, $verificationDir -Force | Out-Null

$cpFile = ($Checkpoint -replace '[^\w]', '')
$jsonPath = Join-Path $evidenceDir "market-close-$cpFile.json"
$payload = @{
    kind          = 'market-close'
    checkpoint    = $Checkpoint
    capturedAtIst = $ist.ToString('o')
    environment   = $envLabel
    zoneHealth    = $zoneHealth
    slo           = $slo
    indices       = $rows
    failures      = $allFailures
}
$payload | ConvertTo-Json -Depth 8 | Set-Content -Path $jsonPath -Encoding UTF8
Write-Host "Evidence JSON: $jsonPath"

$reportPath = Join-Path $verificationDir "$dayStamp-close.md"
$appendReport = (Test-Path $reportPath) -and ($Checkpoint -match '^(15)?(35|45)$')
Write-VerificationReportMarkdown -ReportPath $reportPath -Title "Daily close verification — $dayStamp" -Phase 'market-close' `
    -Checkpoint $Checkpoint -Environment $envLabel -ZoneHealth $zoneHealth -Rows $rows -Slo $slo `
    -Failures $allFailures -ZoneScriptOutput $null -Append:$appendReport
Write-Host "Report: $reportPath"

exit (Get-SessionExitCodeFromRows $rows)