<#
.SYNOPSIS
  Market-open platform health audit (read-only). Zones, completeness, chart parity.

.PARAMETER Checkpoint
  Label for evidence (e.g. 09:20, 09:30, fleet).

.PARAMETER PriorityOnly
  NIFTY + BANKNIFTY only (signoff symbols).

.PARAMETER FullBoard
  Every symbol on board (slower).

.PARAMETER TodaySession
  Completeness uses today's IST date (live session bar growth). Default = last closed session.

.PARAMETER BaseUrl
  API root (default http://127.0.0.1:45211).
#>
param(
    [string] $Checkpoint = (Get-Date -Format 'yyyy-MM-dd HH:mm'),
    [switch] $PriorityOnly,
    [switch] $FullBoard,
    [switch] $TodaySession,
    [string] $BaseUrl = 'http://127.0.0.1:45211',
    [string] $Symbols = '',
    [string] $Interval = '5minute'
)

$ErrorActionPreference = 'Stop'

$Priority = @(
    'NIFTY', 'BANKNIFTY', 'FINNIFTY', 'MIDCPNIFTY', 'SENSEX',
    'RELIANCE', 'HDFCBANK', 'ICICIBANK', 'INFY', 'TCS', 'SBIN'
)

function Round2([decimal]$v) {
    [Math]::Round($v, 2, [MidpointRounding]::AwayFromZero)
}

function Get-ExpectedZones($row) {
    $o = [decimal]$row.todayOpen
    $yH = [decimal]$row.yesterdayHigh
    $yL = [decimal]$row.yesterdayLow
    $h2 = [decimal]$row.highTwoDaysAgo
    $l2 = [decimal]$row.lowTwoDaysAgo
    @{
        b2 = Round2(($h2 + $yH) / 2)
        b1 = Round2(($yH + $o) / 2)
        s  = Round2(($yH + $yL + $o) / 3)
        s1 = Round2(($yL + $o) / 2)
        s2 = Round2(($l2 + $yL) / 2)
    }
}

function Get-ParityVerdict([decimal]$a, [decimal]$b) {
    if ($a -le 0 -or $b -le 0) { return 'FAIL' }
    $pct = [Math]::Abs($a - $b) / [Math]::Max($a, $b) * 100
  if ($pct -le 0.1) { return 'PASS' }
  if ($pct -le 0.5) { return 'WARN' }
    return 'FAIL'
}

function Get-WorstVerdict([string[]]$items) {
    if ($items -contains 'FAIL') { return 'FAIL' }
    if ($items -contains 'WARN') { return 'WARN' }
    if ($items -contains 'SKIP') { return 'SKIP' }
    return 'PASS'
}

Write-Host "=== MARKET OPEN PLATFORM HEALTH AUDIT ===" -ForegroundColor Cyan
Write-Host "Checkpoint: $Checkpoint"
Write-Host "BaseUrl:    $BaseUrl"
Write-Host ""

$board = Invoke-RestMethod -Uri "$BaseUrl/api/board" -TimeoutSec 120
$zoneHealth = Invoke-RestMethod -Uri "$BaseUrl/api/board/zone-health" -TimeoutSec 120
$failMap = @{}
foreach ($r in $zoneHealth.rows) {
    if (-not $r.zonesVerified) {
        $failMap[$r.name] = $r.failReason
    }
}

Write-Host "--- Phase A: Zone fleet ---" -ForegroundColor Yellow
Write-Host "Zone health: verified=$($zoneHealth.verifiedCount) failed=$($zoneHealth.failedCount) oracleHealthy=$($zoneHealth.oracleHealthy)"
$zoneOk = 0
$zoneBad = @()
$formulaOkByName = @{}
foreach ($sym in $board.symbols) {
    if (-not $sym.zonesVerified) {
        $reason = $failMap[$sym.name]
        $formulaOkByName[$sym.name] = $false
        $zoneBad += [pscustomobject]@{ name = $sym.name; issue = 'zonesVerified=false'; reason = $reason }
        continue
    }
    if ($sym.todayOpen -le 0 -or $sym.yesterdayHigh -le 0 -or $sym.yesterdayLow -le 0 -or $sym.highTwoDaysAgo -le 0 -or $sym.lowTwoDaysAgo -le 0) {
        $formulaOkByName[$sym.name] = $false
        $zoneBad += [pscustomobject]@{ name = $sym.name; issue = 'missing-ohlc'; reason = $null }
        continue
    }
    $exp = Get-ExpectedZones $sym
    $mismatch = $false
    foreach ($f in @('b2','b1','s','s1','s2')) {
        $got = Round2([decimal]$sym.$f)
        $want = [decimal]$exp[$f]
        if ($got -ne $want) { $mismatch = $true }
    }
    if ($mismatch) {
        $formulaOkByName[$sym.name] = $false
        $zoneBad += [pscustomobject]@{ name = $sym.name; issue = 'formula-mismatch'; reason = $null }
    } else {
        $formulaOkByName[$sym.name] = $true
        $zoneOk++
    }
}
Write-Host "Formula match (verified rows): $zoneOk / $($board.symbols.Count)"
if ($zoneBad.Count -gt 0) {
    Write-Host "Zone FAIL/WARN rows: $($zoneBad.Count)"
    $zoneBad | Format-Table -AutoSize
}

$targetNames = if ($Symbols) {
    $Symbols.Split(',') | ForEach-Object { $_.Trim().ToUpperInvariant() } | Where-Object { $_ }
} elseif ($FullBoard) {
    $board.symbols.name
} elseif ($PriorityOnly) {
    @('NIFTY', 'BANKNIFTY')
} else {
    $Priority
}

$sessionDate = $null
if ($TodaySession) {
    $sessionDate = (Get-Date).ToString('yyyy-MM-dd')
    Write-Host "Completeness session date (IST calendar): $sessionDate"
}

$results = @()
foreach ($name in $targetNames) {
    $row = $board.symbols | Where-Object { $_.name -eq $name } | Select-Object -First 1
    if (-not $row) {
        $results += [pscustomobject]@{
            symbol = $name; chart = 'FAIL'; zones = 'FAIL'; priceParity = 'FAIL'; completeness = 'SKIP'; overall = 'FAIL'
            detail = 'not on board'
        }
        continue
    }

    $zoneVerdict = if ($row.zonesVerified -and $formulaOkByName[$row.name] -eq $true) { 'PASS' } else { 'FAIL' }

    # Chart
    $chartVerdict = 'FAIL'
    $chartSource = ''
    $firstBar = $null
    $lastBar = $null
    $chartLastClose = [decimal]0
    $chartLastField = [decimal]0
    try {
        $chartUri = '{0}/api/board/chart/{1}?interval={2}&depth=fast' -f $BaseUrl, [uri]::EscapeDataString($name), $Interval
        $chart = Invoke-RestMethod -Uri $chartUri -TimeoutSec 90
        $chartSource = "$($chart.chartSource)"
        $chartLastField = [decimal]$chart.last
        if ($chart.candles -and $chart.candles.Count -gt 0) {
            $firstBar = $chart.candles[0]
            $lastBar = $chart.candles[-1]
            $chartLastClose = [decimal]$lastBar.close
            $chartVerdict = 'PASS'
        } else {
            $chartVerdict = 'FAIL'
        }
    } catch {
        $chartVerdict = 'FAIL'
    }

    # Parity: board last vs chart API last vs latest candle close (UI header uses board + chart rules)
    $pBoardChart = Get-ParityVerdict ([decimal]$row.last) $chartLastField
    $pCandleInternal = Get-ParityVerdict $chartLastField $chartLastClose
    $pBoardCandle = Get-ParityVerdict ([decimal]$row.last) $chartLastClose
    $priceParity = Get-WorstVerdict @($pBoardChart, $pCandleInternal, $pBoardCandle)

    # Completeness
    $compVerdict = 'SKIP'
    $compPct = $null
    $compDetail = ''
    try {
        $compUri = '{0}/api/platform/chart-completeness/{1}?interval={2}' -f $BaseUrl, [uri]::EscapeDataString($name), $Interval
        if ($sessionDate) { $compUri = '{0}&date={1}' -f $compUri, $sessionDate }
        $comp = Invoke-RestMethod -Uri $compUri -TimeoutSec 60
        $compPct = $comp.completenessPercent
        $compDetail = "$($comp.actualBars)/$($comp.expectedBars) $($comp.verdict)"
        $compVerdict = switch ($comp.verdict) {
            'Pass' { 'PASS' }
            'Warn' { 'WARN' }
            default { 'FAIL' }
        }
    } catch {
        $compVerdict = 'SKIP'
        $compDetail = $_.Exception.Message
    }

    $overall = Get-WorstVerdict @($chartVerdict, $zoneVerdict, $priceParity, $compVerdict)

    $results += [pscustomobject]@{
        symbol         = $name
        boardLast      = $row.last
        todayOpen      = $row.todayOpen
        zonesVerified  = $row.zonesVerified
        zoneSource     = $row.zoneSource
        zoneFail       = $failMap[$name]
        b2             = $row.b2
        b1             = $row.b1
        sLevel         = $row.s
        s1             = $row.s1
        s2             = $row.s2
        chartSource    = $chartSource
        first5mOpen    = if ($firstBar) { $firstBar.open } else { $null }
        first5mTime    = if ($firstBar) { $firstBar.time } else { $null }
        last5mClose    = $chartLastClose
        chartLast      = $chartLastField
        priceParity    = $priceParity
        completeness   = $compVerdict
        compDetail     = $compDetail
        compPct        = $compPct
        chart          = $chartVerdict
        zones          = $zoneVerdict
        overall        = $overall
    }
}

Write-Host ""
Write-Host "--- Results ($($targetNames.Count) symbols) ---" -ForegroundColor Yellow
$results | Format-Table symbol, overall, chart, zones, priceParity, completeness, boardLast, last5mClose, chartSource, zonesVerified, zoneFail -AutoSize

$pass = ($results | Where-Object overall -eq 'PASS').Count
$warn = ($results | Where-Object overall -eq 'WARN').Count
$fail = ($results | Where-Object overall -eq 'FAIL').Count
Write-Host "Summary: PASS=$pass WARN=$warn FAIL=$fail (checkpoint=$Checkpoint)"

Write-Host ""
Write-Host "--- NIFTY / BANKNIFTY detail (if present) ---" -ForegroundColor Yellow
foreach ($n in @('NIFTY', 'BANKNIFTY')) {
    $r = $results | Where-Object symbol -eq $n | Select-Object -First 1
    if (-not $r) { continue }
    Write-Host "$n  overall=$($r.overall)  open=$($r.todayOpen)  B2=$($r.b2) B1=$($r.b1) S=$($r.sLevel) S1=$($r.s1) S2=$($r.s2)  verified=$($r.zonesVerified)  source=$($r.zoneSource)"
    Write-Host "     boardLast=$($r.boardLast)  last5mClose=$($r.last5mClose)  chartLast=$($r.chartLast)  parity=$($r.priceParity)  complete=$($r.completeness) $($r.compDetail)"
}

$outDir = Join-Path $PSScriptRoot '..\docs\phase1d.1\evidence'
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }
$safeCp = ($Checkpoint -replace '[^\w\-]', '_')
$outFile = Join-Path $outDir "market-open-audit-$safeCp-$(Get-Date -Format 'yyyyMMdd-HHmmss').json"
$payload = @{
    checkpoint = $Checkpoint
    capturedAtUtc = (Get-Date).ToUniversalTime().ToString('o')
    zoneHealth = @{
        verified = $zoneHealth.verifiedCount
        failed = $zoneHealth.failedCount
        oracleHealthy = $zoneHealth.oracleHealthy
    }
    summary = @{ pass = $pass; warn = $warn; fail = $fail }
    rows = $results
    zoneFailures = $zoneBad
}
$payload | ConvertTo-Json -Depth 6 | Set-Content -Path $outFile -Encoding UTF8
Write-Host ""
Write-Host "Evidence saved: $outFile"

if ($fail -gt 0) { exit 1 }
exit 0