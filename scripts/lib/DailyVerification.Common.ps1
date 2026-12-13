# Shared helpers for daily market verification (read-only; no strategy changes).

function Get-IstNow {
    $tz = [TimeZoneInfo]::FindSystemTimeZoneById('India Standard Time')
    [TimeZoneInfo]::ConvertTimeFromUtc([DateTime]::UtcNow, $tz)
}

function Get-TradingDayStamp {
    (Get-IstNow).ToString('yyyyMMdd')
}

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

function Get-CompletenessVerdictFromPercent($pct) {
    if ($null -eq $pct) { return 'SKIP' }
    if ($pct -ge 95) { return 'PASS' }
    if ($pct -ge 80) { return 'WARN' }
    return 'FAIL'
}

function Get-CompletenessVerdictFromApi($apiVerdict, $pct) {
    if ($apiVerdict) {
        switch ("$apiVerdict") {
            'Pass' { return 'PASS' }
            'Warn' { return 'WARN' }
            'Fail' { return 'FAIL' }
        }
    }
    Get-CompletenessVerdictFromPercent $pct
}

function Get-ParityVerdict([decimal]$a, [decimal]$b) {
    if ($a -le 0 -or $b -le 0) { return 'FAIL' }
    $pct = [Math]::Abs($a - $b) / [Math]::Max($a, $b) * 100
    if ($pct -le 0.1) { return 'PASS' }
    if ($pct -le 0.5) { return 'WARN' }
    return 'FAIL'
}

function Get-WorstVerdict([string[]]$items) {
    foreach ($v in $items) {
        if ($v -eq 'FAIL') { return 'FAIL' }
    }
    foreach ($v in $items) {
        if ($v -eq 'WARN') { return 'WARN' }
    }
    foreach ($v in $items) {
        if ($v -eq 'SKIP') { return 'SKIP' }
    }
    return 'PASS'
}

function Get-ProcessExitCode([string]$overallWorst) {
    switch ($overallWorst) {
        'FAIL' { return 2 }
        'WARN' { return 1 }
        default { return 0 }
    }
}

function Get-SessionExitCodeFromRows($rows) {
    $worst = 'PASS'
    foreach ($r in $rows) {
        $w = $r.overall
        if ($w -eq 'FAIL') { return 2 }
        if ($w -eq 'WARN' -and $worst -ne 'FAIL') { $worst = 'WARN' }
    }
    Get-ProcessExitCode $worst
}

function New-BoardFormulaMap($board, $zoneHealthRows) {
    $failMap = @{}
    foreach ($r in $zoneHealthRows) {
        if (-not $r.zonesVerified) {
            $failMap[$r.name] = $r.failReason
        }
    }
    $formulaOkByName = @{}
    foreach ($sym in $board.symbols) {
        if (-not $sym.zonesVerified) {
            $formulaOkByName[$sym.name] = $false
            continue
        }
        if ($sym.todayOpen -le 0 -or $sym.yesterdayHigh -le 0 -or $sym.yesterdayLow -le 0 -or $sym.highTwoDaysAgo -le 0 -or $sym.lowTwoDaysAgo -le 0) {
            $formulaOkByName[$sym.name] = $false
            continue
        }
        $exp = Get-ExpectedZones $sym
        $mismatch = (Round2([decimal]$sym.b2) -ne [decimal]$exp['b2'])
        $mismatch = $mismatch -or (Round2([decimal]$sym.b1) -ne [decimal]$exp['b1'])
        $mismatch = $mismatch -or (Round2([decimal]$sym.s) -ne [decimal]$exp['s'])
        $mismatch = $mismatch -or (Round2([decimal]$sym.s1) -ne [decimal]$exp['s1'])
        $mismatch = $mismatch -or (Round2([decimal]$sym.s2) -ne [decimal]$exp['s2'])
        $formulaOkByName[$sym.name] = -not $mismatch
    }
    @{ FailReason = $failMap; FormulaOk = $formulaOkByName }
}

function Test-BoardPresence($row) {
    if (-not $row) {
        return @{ verdict = 'FAIL'; reasons = @('not-on-board') }
    }
    $reasons = @()
    if ([decimal]$row.last -le 0) { $reasons += 'last-missing' }
    if ([decimal]$row.todayOpen -le 0) { $reasons += 'today-open-missing' }
    if (-not $row.zonesVerified) { $reasons += 'zones-not-verified' }
    if ($row.zonesVerified -and [string]::IsNullOrWhiteSpace($row.zoneSource)) { $reasons += 'zone-source-empty' }
    $verdict = if ($reasons.Count -eq 0) { 'PASS' } else { 'FAIL' }
    @{ verdict = $verdict; reasons = $reasons }
}

function Invoke-ChartFetch($BaseUrl, $name, $Interval = '5minute') {
    $chartUri = '{0}/api/board/chart/{1}?interval={2}&depth=fast' -f $BaseUrl, [uri]::EscapeDataString($name), $Interval
  $chart = Invoke-RestMethod -Uri $chartUri -TimeoutSec 90
    $lastClose = [decimal]0
    $firstOpen = $null
    $firstTime = $null
    $count = 0
    if ($chart.candles) {
        $count = @($chart.candles).Count
        if ($count -gt 0) {
            $lastClose = [decimal]$chart.candles[-1].close
            $firstOpen = $chart.candles[0].open
            $firstTime = $chart.candles[0].time
        }
    }
    @{
        chartSource   = "$($chart.chartSource)"
        chartLast     = [decimal]$chart.last
        lastClose     = $lastClose
        candleCount   = $count
        firstOpen     = $firstOpen
        firstTime     = $firstTime
        chartVerdict  = if ($count -gt 0) { 'PASS' } else { 'FAIL' }
    }
}

function Invoke-CompletenessFetch($BaseUrl, $name, $Interval = '5minute', $sessionDate = $null) {
    $compUri = '{0}/api/platform/chart-completeness/{1}?interval={2}' -f $BaseUrl, [uri]::EscapeDataString($name), $Interval
    if ($sessionDate) { $compUri = '{0}&date={1}' -f $compUri, $sessionDate }
    $comp = Invoke-RestMethod -Uri $compUri -TimeoutSec 60
    $pct = [decimal]$comp.completenessPercent
    $verdict = Get-CompletenessVerdictFromApi $comp.verdict $pct
    @{
        expectedBars     = $comp.expectedBars
        actualBars       = $comp.actualBars
        completenessPct  = $pct
        platformTrusted  = [bool]$comp.platformTrusted
        apiVerdict       = "$($comp.verdict)"
        verdict          = $verdict
        sessionDateIst   = $comp.sessionDateIst
        detail           = $comp.detail
    }
}

$script:FailureCatalog = @{
    'not-on-board'           = @{ file = 'BoardController'; method = 'GetBoard / MockMarketService.Snapshot'; fix = 'Ensure symbol on board universe; check MaxSymbols and catalog.' }
    'last-missing'             = @{ file = 'MockMarketService'; method = 'ToSnapshot / quote resolution'; fix = 'Restore broker/Dhan session; check quote feed.' }
    'today-open-missing'       = @{ file = 'MockMarketService'; method = 'ApplyHistory / RepairIndexTodayOpenIfCorrupt'; fix = 'Wait for session open tick or Dhan daily; verify todayOpen anchor.' }
    'zones-not-verified'       = @{ file = 'ZoneOhlcConsistency.cs'; method = 'Verify'; fix = 'Inspect zone-health failReason; fix OHLC inputs only (no formula change).' }
    'zone-source-empty'        = @{ file = 'MockMarketService'; method = 'ApplyVerifiedZoneInputs'; fix = 'Zone verify path did not complete; check ApplyHistory source.' }
    'formula-mismatch'         = @{ file = 'NiftyZoneFormula.cs'; method = 'ToSnapshot + ZonesMatchFormula'; fix = 'Audit inputs on board; compare verify-board-zones.ps1 (do not change formula).' }
    'today-open-off-scale'     = @{ file = 'ZoneOhlcConsistency.cs'; method = 'Verify (~L126)'; fix = 'Correct todayOpen vs live anchor; often first tick at open.' }
    'session-ohlc-off-scale'   = @{ file = 'ZoneOhlcConsistency.cs'; method = 'Verify (~L140)'; fix = 'Refresh Dhan daily / broker day candles for symbol.' }
    'missing-ohlc'             = @{ file = 'ZoneOhlcConsistency.cs'; method = 'Verify'; fix = 'Backfill daily OHLC via zone prime or Dhan.' }
    'chart-empty'              = @{ file = 'ChartDataPlaneChartHistoryProvider'; method = 'GetChartAsync'; fix = 'Check Platform completeness fallback; backfill 5m session.' }
    'completeness-fail'        = @{ file = 'PlatformChartCompletenessService'; method = 'EvaluateLastSessionAsync'; fix = 'Run backfill-closed-session-5m.ps1 after OTP.' }
    'parity-fail'              = @{ file = 'app.component.ts'; method = 'displayLast'; fix = 'Compare board last vs chart tail; UI rule during open vs closed.' }
    'platform-not-trusted'     = @{ file = 'ChartSessionCompleteness.cs'; method = 'PlatformChartTrusted'; fix = 'Completeness must be ≥95%; see CHART-COMPLETENESS-GATE.md.' }
}

function Get-FailureAnalysis($symbol, [string[]]$reasons, $evidence) {
    $items = @()
    foreach ($reason in $reasons) {
        $key = $reason
        if (-not $script:FailureCatalog.ContainsKey($key)) {
            foreach ($k in $script:FailureCatalog.Keys) {
                if ($reason -like "*$k*") { $key = $k; break }
            }
        }
        $cat = $script:FailureCatalog[$key]
        if (-not $cat) { $cat = @{ file = 'n/a'; method = 'n/a'; fix = 'See zone-health and backend logs.' } }
        $items += [pscustomobject]@{
            symbol         = $symbol
            reason         = $reason
            evidence       = $evidence
            responsibleFile = $cat.file
            responsibleMethod = $cat.method
            recommendedFix = $cat.fix
        }
    }
    $items
}

function New-SloSnapshot($zoneHealth, $rows) {
    $total = [int]$zoneHealth.verifiedCount + [int]$zoneHealth.failedCount
    $zonesPct = if ($total -gt 0) { [Math]::Round(100.0 * $zoneHealth.verifiedCount / $total, 1) } else { 0 }
    $compRows = @($rows | Where-Object { $_.completeness -ne 'SKIP' })
    $compPass = @($compRows | Where-Object { $_.completeness -eq 'PASS' }).Count
    $compPct = if ($compRows.Count -gt 0) { [Math]::Round(100.0 * $compPass / $compRows.Count, 1) } else { 0 }
    $parRows = @($rows | Where-Object { $_.parity -ne 'SKIP' })
    $parPass = @($parRows | Where-Object { $_.parity -eq 'PASS' }).Count
    $parityPct = if ($parRows.Count -gt 0) { [Math]::Round(100.0 * $parPass / $parRows.Count, 1) } else { 0 }
    $trusted = @($rows | Where-Object { $_.platformTrusted -eq $true }).Count
    $trustedPct = if ($rows.Count -gt 0) { [Math]::Round(100.0 * $trusted / $rows.Count, 1) } else { 0 }
    @{
        zonesVerifiedPercent   = $zonesPct
        completenessPassPercent = $compPct
        parityPassPercent      = $parityPct
        platformTrustedPercent = $trustedPct
        sloReference           = 'docs/PRODUCTION-SLO.md'
        notes                  = @(
            'Daily verification complements latency SLOs (k6 chart_load_ms).',
            'Target: zones verified → 100% on pilot universe; completeness ≥95% indices.'
        )
    }
}

function Write-VerificationReportMarkdown {
    param(
        [string]$ReportPath,
        [string]$Title,
        [string]$Phase,
        [string]$Checkpoint,
        [string]$Environment,
        $ZoneHealth,
        $Rows,
        $Slo,
        $Failures,
        $ZoneScriptOutput,
        [switch]$Append
    )
    $ist = Get-IstNow
    $sb = New-Object System.Text.StringBuilder
    if (-not $Append -or -not (Test-Path $ReportPath)) {
        [void]$sb.AppendLine("# $Title")
        [void]$sb.AppendLine('')
        [void]$sb.AppendLine("| Field | Value |")
        [void]$sb.AppendLine("|-------|-------|")
        [void]$sb.AppendLine("| Phase | $Phase |")
        [void]$sb.AppendLine("| Environment | $Environment |")
        [void]$sb.AppendLine("| Trading day (IST) | $($ist.ToString('yyyy-MM-dd')) |")
        [void]$sb.AppendLine('')
    }
    [void]$sb.AppendLine("## Checkpoint $Checkpoint — $($ist.ToString('yyyy-MM-dd HH:mm:ss')) IST")
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('### Summary table')
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('| Symbol | Chart | Zones | Parity | Completeness | Overall |')
    [void]$sb.AppendLine('|--------|-------|-------|--------|--------------|---------|')
    foreach ($r in $Rows) {
        [void]$sb.AppendLine("| $($r.symbol) | $($r.chart) | $($r.zones) | $($r.parity) | $($r.completeness) | $($r.overall) |")
    }
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('### SLO snapshot (vs docs/PRODUCTION-SLO.md)')
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine("- Zones verified: **$($Slo.zonesVerifiedPercent)%** ($($ZoneHealth.verifiedCount)/$($ZoneHealth.verifiedCount + $ZoneHealth.failedCount))")
    [void]$sb.AppendLine("- Completeness PASS rate (pilot set): **$($Slo.completenessPassPercent)%**")
    [void]$sb.AppendLine("- Parity PASS rate: **$($Slo.parityPassPercent)%**")
    [void]$sb.AppendLine("- Platform trusted: **$($Slo.platformTrustedPercent)%**")
    [void]$sb.AppendLine('')
    if ($ZoneScriptOutput) {
        [void]$sb.AppendLine('### verify-board-zones.ps1 output')
        [void]$sb.AppendLine('')
        [void]$sb.AppendLine('```text')
        [void]$sb.AppendLine($ZoneScriptOutput.TrimEnd())
        [void]$sb.AppendLine('```')
        [void]$sb.AppendLine('')
    }
    if ($Failures -and $Failures.Count -gt 0) {
        [void]$sb.AppendLine('### Failure analysis')
        [void]$sb.AppendLine('')
        [void]$sb.AppendLine('| Symbol | Reason | Evidence | File | Method | Recommended fix |')
        [void]$sb.AppendLine('|--------|--------|----------|------|--------|-----------------|')
        foreach ($f in $Failures) {
            $ev = "$($f.evidence)" -replace '\|', '/'
            [void]$sb.AppendLine("| $($f.symbol) | $($f.reason) | $ev | $($f.responsibleFile) | $($f.responsibleMethod) | $($f.recommendedFix) |")
        }
        [void]$sb.AppendLine('')
    }
    $content = $sb.ToString()
    $dir = Split-Path $ReportPath -Parent
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    if ($Append -and (Test-Path $ReportPath)) {
        Add-Content -Path $ReportPath -Value $content -Encoding UTF8
    } else {
        Set-Content -Path $ReportPath -Value $content -Encoding UTF8
    }
}

function Update-MarketOpenSignoff {
    param(
        [string]$SignoffPath,
        [string]$Checkpoint,
        $Rows
    )
    $nifty = $Rows | Where-Object symbol -eq 'NIFTY' | Select-Object -First 1
    $bank = $Rows | Where-Object symbol -eq 'BANKNIFTY' | Select-Object -First 1
    $ist = Get-IstNow
    $proceed = $false
    if ($nifty -and $bank) {
        $proceed = ($nifty.overall -eq 'PASS') -and ($bank.overall -eq 'PASS')
    }
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine('# Market open signoff (NIFTY + BANKNIFTY)')
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine("**Last checkpoint:** $Checkpoint · $($ist.ToString('yyyy-MM-dd HH:mm:ss')) IST")
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('## Signoff rule')
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('Proceed with Platform / Redis roadmap **only if** both reference symbols are **PASS** on chart, completeness, zones, and parity.')
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine("**Proceed?** $(if ($proceed) { 'YES — both PASS at this checkpoint' } else { 'NO — stop and triage blockers' })")
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('## Summary')
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('| Symbol | Chart | Completeness | Zones | Parity | Overall |')
    [void]$sb.AppendLine('|--------|-------|--------------|-------|--------|---------|')
    foreach ($sym in @($nifty, $bank)) {
        if (-not $sym) { continue }
        [void]$sb.AppendLine("| $($sym.symbol) | $($sym.chart) | $($sym.completeness) | $($sym.zones) | $($sym.parity) | $($sym.overall) |")
    }
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('_Generated by scripts/verify-market-open.ps1 — audit only._')
    $dir = Split-Path $SignoffPath -Parent
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    Set-Content -Path $SignoffPath -Value $sb.ToString() -Encoding UTF8
}