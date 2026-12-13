<#
.SYNOPSIS
  Phase 1 daily market-open verification (read-only).

.PARAMETER Checkpoint
  Window label: 0920, 0930, 0945 (or custom).

.PARAMETER TodaySession
  Use today's IST date for completeness (default: $true for open runs).

.EXIT CODES
  0 PASS | 1 WARN | 2 FAIL
#>
[CmdletBinding()]
param(
    [string] $Checkpoint = 'manual',
    [string] $BaseUrl = 'http://127.0.0.1:45211',
    [switch] $NoTodaySession,
    [switch] $SkipZoneScript,
    [string] $Interval = '5minute'
)

$ErrorActionPreference = 'Stop'
$ScriptRoot = $PSScriptRoot
. (Join-Path $ScriptRoot 'lib\DailyVerification.Common.ps1')

$OpenIndices = @('NIFTY', 'BANKNIFTY', 'FINNIFTY', 'MIDCPNIFTY', 'SENSEX')
$OpenEquities = @('RELIANCE', 'HDFCBANK', 'ICICIBANK', 'INFY', 'TCS', 'SBIN')
$Symbols = $OpenIndices + $OpenEquities

$ist = Get-IstNow
$dayStamp = Get-TradingDayStamp
$sessionDate = if ($NoTodaySession) { $null } else { $ist.ToString('yyyy-MM-dd') }
$envLabel = "BaseUrl=$BaseUrl; Chart interval=$Interval; sessionDate=$sessionDate"

Write-Host '=== DAILY MARKET OPEN VERIFICATION ===' -ForegroundColor Cyan
Write-Host "Checkpoint: $Checkpoint | IST: $($ist.ToString('yyyy-MM-dd HH:mm:ss'))"

$board = Invoke-RestMethod -Uri "$BaseUrl/api/board" -TimeoutSec 120
$zoneHealth = Invoke-RestMethod -Uri "$BaseUrl/api/board/zone-health" -TimeoutSec 120
$maps = New-BoardFormulaMap $board $zoneHealth.rows
$failMap = $maps.FailReason
$formulaOk = $maps.FormulaOk

$zoneScriptOutput = $null
$zoneScriptExit = 0
if (-not $SkipZoneScript) {
    $zoneScriptPath = Join-Path $ScriptRoot 'verify-board-zones.ps1'
    $zoneScriptOutput = & $zoneScriptPath 2>&1 | Out-String
    $zoneScriptExit = $LASTEXITCODE
    Write-Host $zoneScriptOutput
}

$rows = @()
$allFailures = @()

foreach ($name in $Symbols) {
    $reasons = @()
    $row = $board.symbols | Where-Object { $_.name -eq $name } | Select-Object -First 1
    $boardTest = Test-BoardPresence $row
    if ($boardTest.verdict -eq 'FAIL') { $reasons += $boardTest.reasons }

    $zonesVerdict = 'FAIL'
    $chartVerdict = 'FAIL'
    $parityVerdict = 'FAIL'
    $compVerdict = 'SKIP'
    $platformTrusted = $false
    $compPct = $null
    $compDetail = ''
    $lastClose = [decimal]0
    $chartLast = [decimal]0
    $chartSource = ''

    if ($row) {
        $zonesVerdict = if ($row.zonesVerified -and $formulaOk[$row.name] -eq $true) { 'PASS' }
        elseif ($row.zonesVerified -and $formulaOk[$row.name] -eq $false) {
            $reasons += 'formula-mismatch'
            'WARN'
        } else {
            if ($failMap[$name]) { $reasons += "$($failMap[$name])" } else { $reasons += 'zones-not-verified' }
            'FAIL'
        }

        try {
            $ch = Invoke-ChartFetch $BaseUrl $name $Interval
            $chartVerdict = $ch.chartVerdict
            $chartSource = $ch.chartSource
            $lastClose = $ch.lastClose
            $chartLast = $ch.chartLast
            if ($chartVerdict -eq 'FAIL') { $reasons += 'chart-empty' }

            $p1 = Get-ParityVerdict ([decimal]$row.last) $chartLast
            $p2 = Get-ParityVerdict ([decimal]$row.last) $lastClose
            $p3 = Get-ParityVerdict $chartLast $lastClose
            $parityVerdict = Get-WorstVerdict @($p1, $p2, $p3)
            if ($parityVerdict -eq 'FAIL') { $reasons += 'parity-fail' }
        } catch {
            $chartVerdict = 'FAIL'
            $reasons += 'chart-empty'
        }

        try {
            $co = Invoke-CompletenessFetch $BaseUrl $name $Interval $sessionDate
            $compVerdict = $co.verdict
            $compPct = $co.completenessPct
            $compDetail = "$($co.actualBars)/$($co.expectedBars) $($co.apiVerdict)"
            $platformTrusted = $co.platformTrusted
            if ($compVerdict -eq 'FAIL') { $reasons += 'completeness-fail' }
            if (-not $platformTrusted -and $OpenIndices -contains $name) { $reasons += 'platform-not-trusted' }
        } catch {
            $compVerdict = if ($OpenIndices -contains $name) { 'FAIL' } else { 'SKIP' }
            $compDetail = $_.Exception.Message
            if ($OpenIndices -contains $name) { $reasons += 'completeness-fail' }
        }
    }

    $overall = Get-WorstVerdict @($boardTest.verdict, $chartVerdict, $zonesVerdict, $parityVerdict, $(if ($compVerdict -eq 'SKIP') { 'PASS' } else { $compVerdict }))

    $evidence = "last=$($row.last); open=$($row.todayOpen); chartClose=$lastClose; comp=$compDetail; zoneFail=$($failMap[$name])"
    if ($overall -ne 'PASS') {
        $allFailures += Get-FailureAnalysis $name ($reasons | Select-Object -Unique) $evidence
    }

    $rows += [pscustomobject]@{
        symbol          = $name
        last            = if ($row) { $row.last } else { 0 }
        todayOpen       = if ($row) { $row.todayOpen } else { 0 }
        yesterdayHigh   = if ($row) { $row.yesterdayHigh } else { 0 }
        yesterdayLow    = if ($row) { $row.yesterdayLow } else { 0 }
        highTwoDaysAgo  = if ($row) { $row.highTwoDaysAgo } else { 0 }
        lowTwoDaysAgo   = if ($row) { $row.lowTwoDaysAgo } else { 0 }
        b2              = if ($row) { $row.b2 } else { 0 }
        b1              = if ($row) { $row.b1 } else { 0 }
        s               = if ($row) { $row.s } else { 0 }
        s1              = if ($row) { $row.s1 } else { 0 }
        s2              = if ($row) { $row.s2 } else { 0 }
        zonesVerified   = if ($row) { $row.zonesVerified } else { $false }
        zoneSource      = if ($row) { $row.zoneSource } else { '' }
        platformTrusted = $platformTrusted
        chart           = $chartVerdict
        zones           = $zonesVerdict
        parity          = $parityVerdict
        completeness    = $compVerdict
        compPct         = $compPct
        compDetail      = $compDetail
        chartSource     = $chartSource
        chartLastClose  = $lastClose
        chartLast       = $chartLast
        overall         = $overall
        board           = $boardTest.verdict
    }
}

$slo = New-SloSnapshot $zoneHealth $rows

$passCount = @($rows | Where-Object overall -eq 'PASS').Count
$warnCount = @($rows | Where-Object overall -eq 'WARN').Count
$failCount = @($rows | Where-Object overall -eq 'FAIL').Count
Write-Host ''
Write-Host "--- Pilot results ---" -ForegroundColor Yellow
$rows | Format-Table symbol, overall, chart, zones, parity, completeness, platformTrusted, last, todayOpen -AutoSize
Write-Host "Summary: PASS=$passCount WARN=$warnCount FAIL=$failCount | zone-script-exit=$zoneScriptExit"

$repoRoot = Join-Path $ScriptRoot '..'
$evidenceDir = Join-Path $repoRoot 'docs\phase1d.1\evidence'
$verificationDir = Join-Path $repoRoot 'docs\verification'
New-Item -ItemType Directory -Path $evidenceDir, $verificationDir -Force | Out-Null

$cpFile = ($Checkpoint -replace '[^\w]', '')
$jsonPath = Join-Path $evidenceDir "market-open-$cpFile.json"
$payload = @{
    kind            = 'market-open'
    checkpoint      = $Checkpoint
    capturedAtIst   = $ist.ToString('o')
    environment     = $envLabel
    zoneHealth      = $zoneHealth
    zoneScriptExit  = $zoneScriptExit
    slo             = $slo
    summary         = @{ pass = $passCount; warn = $warnCount; fail = $failCount }
    symbols         = $rows
    failures        = $allFailures
    zoneScriptOutput = $zoneScriptOutput
}
$payload | ConvertTo-Json -Depth 8 | Set-Content -Path $jsonPath -Encoding UTF8
Write-Host "Evidence JSON: $jsonPath"

$reportPath = Join-Path $verificationDir "$dayStamp-open.md"
$appendReport = (Test-Path $reportPath) -and ($Checkpoint -match '^(09)?(20|30|45)$')
Write-VerificationReportMarkdown -ReportPath $reportPath -Title "Daily open verification — $dayStamp" -Phase 'market-open' `
    -Checkpoint $Checkpoint -Environment $envLabel -ZoneHealth $zoneHealth -Rows $rows -Slo $slo `
    -Failures $allFailures -ZoneScriptOutput $zoneScriptOutput -Append:$appendReport
Write-Host "Report: $reportPath"

$signoffPath = Join-Path $repoRoot 'docs\phase1d.1\MARKET-OPEN-SIGNOFF.md'
Update-MarketOpenSignoff -SignoffPath $signoffPath -Checkpoint $Checkpoint -Rows $rows

$sessionWorst = 'PASS'
foreach ($r in $rows) {
    if ($r.overall -eq 'FAIL') { $sessionWorst = 'FAIL'; break }
    if ($r.overall -eq 'WARN') { $sessionWorst = 'WARN' }
}
if ($zoneScriptExit -gt 0 -and $sessionWorst -eq 'PASS') { $sessionWorst = 'WARN' }
exit (Get-ProcessExitCode $sessionWorst)