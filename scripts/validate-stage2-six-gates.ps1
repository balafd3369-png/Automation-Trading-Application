# Compare T0/T1 collect-phase1d1-gates.ps1 -Stage 2 captures; print six-gate PASS/FAIL hints.
param(
    [Parameter(Mandatory = $true)]
    [string] $T0Path,
    [Parameter(Mandatory = $true)]
    [string] $T1Path
)

$ErrorActionPreference = 'Stop'
$t0 = Get-Content -LiteralPath $T0Path -Raw
$t1 = Get-Content -LiteralPath $T1Path -Raw

function Get-Metric($text, $name) {
    if ($text -match "${name}\s+(\d+(?:\.\d+)?)") { return [decimal]$Matches[1] }
    return $null
}

function Get-SqlRowCount($text) {
    $m = [regex]::Matches($text, '\((\d+) rows\)', 'IgnoreCase')
    if ($m.Count -ge 1) { return [int]$m[0].Groups[1].Value }
    return $null
}

function Get-RedisShas($text) {
    $map = @{}
    foreach ($line in ($text -split "`n")) {
        if ($line -match '^(\w+):\s+TTL=\S+\s+payloadSha16=([0-9A-Fa-f]+)') {
            $map[$Matches[1]] = $Matches[2].ToUpper()
        }
    }
    return $map
}

function Test-AllPlatform($text) {
    $bad = @()
    foreach ($line in ($text -split "`n")) {
        if ($line -match '^\s*\w+\s+Platform\s') { continue }
        if ($line -match '^\s*(RELIANCE|TCS|INFY|HDFCBANK|ICICIBANK|SBIN|ITC|LT|BHARTIARTL|KOTAKBANK)\s+\S+\s') {
            if ($line -notmatch 'Platform') { $bad += $line.Trim() }
        }
    }
    return ($bad.Count -eq 0)
}

function Test-MstockWorker($text) {
    if ($text -notmatch 'SQL 1B') { return $null }
    $block = ($text -split 'SQL 1B')[1]
    if ($block -match 'mstock-worker') {
        $non = [regex]::Matches($block, '\|\s+mstock-worker\s*\|').Count
        return $non
    }
    return 0
}

Write-Host "=== Stage 2 six-gate validation ===" -ForegroundColor Cyan
Write-Host "T0: $T0Path"
Write-Host "T1: $T1Path"
Write-Host ""

# SQL 1A
$r0 = Get-SqlRowCount $t0
$r1 = Get-SqlRowCount $t1
$g1 = ($r0 -eq 30 -and $r1 -eq 30)
Write-Host "Gate SQL 1A: $(if ($g1) { 'PASS hint' } else { 'FAIL hint' }) (T0 rows=$r0 T1 rows=$r1; expect 30)" -ForegroundColor $(if ($g1) { 'Green' } else { 'Yellow' })

# SQL 1B
$w1 = Test-MstockWorker $t0
$w2 = Test-MstockWorker $t1
$r1b = Get-SqlRowCount (($t1 -split 'SQL 1B')[1])
$g2 = ($w2 -ge 1 -and $t1 -match 'mstock-worker' -and ($r1b -eq 30 -or $null -eq $r1b))
Write-Host "Gate SQL 1B: $(if ($g2) { 'PASS hint' } else { 'FAIL hint' }) (mstock-worker tails; expect 30 rows in 1B block)" -ForegroundColor $(if ($g2) { 'Green' } else { 'Yellow' })

# API
$g3 = (Test-AllPlatform $t0) -and (Test-AllPlatform $t1)
Write-Host "Gate API: $(if ($g3) { 'PASS hint' } else { 'FAIL hint' }) (chartSource=Platform for pilots in table)" -ForegroundColor $(if ($g3) { 'Green' } else { 'Yellow' })

# Redis
$h0 = Get-RedisShas $t0
$h1 = Get-RedisShas $t1
$pilots = @('RELIANCE','TCS','INFY','HDFCBANK','ICICIBANK','SBIN','ITC','LT','BHARTIARTL','KOTAKBANK')
$changed = 0
$missing = 0
foreach ($p in $pilots) {
    if (-not $h0.ContainsKey($p) -or -not $h1.ContainsKey($p)) { $missing++ }
    elseif ($h0[$p] -ne $h1[$p]) { $changed++ }
}
$g4 = ($missing -eq 0 -and $changed -eq $pilots.Count)
Write-Host "Gate Redis: $(if ($g4) { 'PASS hint' } else { 'FAIL hint' }) (payloadSha16 changed $changed/10; missing $missing)" -ForegroundColor $(if ($g4) { 'Green' } else { 'Yellow' })

# SignalR — not in collect output; manual
Write-Host "Gate SignalR: MANUAL (run signalr-fanout x10; messages > 0 each)" -ForegroundColor Gray

# Metrics
$mt0 = Get-Metric $t0 'market_ticks_total'
$mt1 = Get-Metric $t1 'market_ticks_total'
$cb0 = Get-Metric $t0 'worker_candle_builds_total'
$cb1 = Get-Metric $t1 'worker_candle_builds_total'
$ff1 = Get-Metric $t1 'market_feed_freshness_seconds'
$g6 = ($null -ne $mt0 -and $null -ne $mt1 -and $mt1 -gt $mt0 -and $cb1 -gt $cb0 -and $null -ne $ff1 -and $ff1 -lt 60)
Write-Host "Gate Metrics: $(if ($g6) { 'PASS hint' } else { 'FAIL hint' }) (ticks $mt0->$mt1 builds $cb0->$cb1 freshness@T1=$ff1)" -ForegroundColor $(if ($g6) { 'Green' } else { 'Yellow' })

Write-Host ""
Write-Host "Hints only — confirm six gates in STAGE-2-SIX-GATES-VALIDATION.md and archive STAGE-2-SIGN-OFF-EVIDENCE-TEMPLATE.md" -ForegroundColor Cyan