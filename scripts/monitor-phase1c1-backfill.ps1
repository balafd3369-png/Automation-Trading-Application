# Phase 1C.1 — Timescale backfill progress (65 board equities × 3 intervals).
param(
    [switch]$Watch,
    [int]$IntervalSec = 60,
    [string]$LogPath,
    [switch]$SuggestResume
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$resumeFile = Join-Path $root "docs\phase1c.1\backfill-resume-point.txt"
$logDir = Join-Path $root "docs\phase1c.1"

# IndexUniverse.Equities (65)
$equities = @(
    "ADANIENT", "ADANIPORTS", "APOLLOHOSP", "ASIANPAINT", "AUBANK", "AXISBANK",
    "BAJAJ-AUTO", "BAJAJFINSV", "BAJFINANCE", "BANKBARODA", "BEL", "BHARTIARTL",
    "BPCL", "CANBK", "CHOLAFIN", "CIPLA", "COALINDIA", "DRREDDY", "EICHERMOT",
    "FEDERALBNK", "GRASIM", "HCLTECH", "HDFCAMC", "HDFCBANK", "HDFCLIFE",
    "HEROMOTOCO", "HINDALCO", "HINDUNILVR", "ICICIBANK", "ICICIGI", "ICICIPRULI",
    "IDFCFIRSTB", "INDUSINDBK", "INFY", "ITC", "JIOFIN", "JSWSTEEL", "KOTAKBANK",
    "LICHSGFIN", "LT", "M&M", "MARUTI", "MUTHOOTFIN", "NESTLEIND", "NTPC", "ONGC",
    "PFC", "PNB", "POWERGRID", "RECLTD", "RELIANCE", "SBICARD", "SBILIFE", "SBIN",
    "SHRIRAMFIN", "SUNPHARMA", "TATACONSUM", "TATAMOTORS", "TATASTEEL", "TCS",
    "TECHM", "TITAN", "TRENT", "ULTRACEMCO", "WIPRO"
)
$requiredIntervals = @("minute", "5minute", "15minute")
$symList = ($equities | ForEach-Object { "'$_'" }) -join ","

function Get-BackfillProgress {
    $sql = @"
SELECT symbol, interval, COUNT(*)::bigint AS bars
FROM candles
WHERE symbol IN ($symList)
GROUP BY symbol, interval
ORDER BY symbol, interval;
"@
    $raw = docker exec automation-trading-application-timescaledb-1 psql -U platform -d charts -t -A -F '|' -c $sql 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "Timescale query failed. Is docker/Timescale up?`n$raw"
    }

    $bySymbol = @{}
    foreach ($sym in $equities) {
        $bySymbol[$sym] = @{ minute = 0; '5minute' = 0; '15minute' = 0 }
    }
    foreach ($line in ($raw -split "`n")) {
        $line = $line.Trim()
        if (-not $line) { continue }
        $p = $line -split '\|', 3
        if ($p.Count -lt 3) { continue }
        $sym = $p[0].Trim()
        $iv = $p[1].Trim()
        $bars = [long]$p[2]
        if ($bySymbol.ContainsKey($sym) -and $bySymbol[$sym].ContainsKey($iv)) {
            $bySymbol[$sym][$iv] = $bars
        }
    }

    $complete = [System.Collections.Generic.List[string]]::new()
    $partial = [System.Collections.Generic.List[string]]::new()
    $missing = [System.Collections.Generic.List[string]]::new()

    foreach ($sym in $equities) {
        $h = $bySymbol[$sym]
        $ok = ($requiredIntervals | ForEach-Object { $h[$_] -gt 0 }) -notcontains $false
        if ($ok) {
            $complete.Add($sym) | Out-Null
        }
        elseif (($requiredIntervals | ForEach-Object { $h[$_] -gt 0 }) -contains $true) {
            $partial.Add($sym) | Out-Null
        }
        else {
            $missing.Add($sym) | Out-Null
        }
    }

    [PSCustomObject]@{
        Total          = $equities.Count
        Complete       = $complete.Count
        Partial        = $partial.Count
        Missing        = $missing.Count
        CompleteList   = $complete
        PartialList    = $partial
        MissingList    = $missing
        BySymbol       = $bySymbol
        CheckedAt      = Get-Date
    }
}

function Show-ProgressReport {
    param($Progress)

    $pct = [math]::Round(100.0 * $Progress.Complete / $Progress.Total, 1)
    Write-Host ""
    Write-Host ("Phase 1C.1 backfill progress  {0:yyyy-MM-dd HH:mm:ss}" -f $Progress.CheckedAt) -ForegroundColor Cyan
    Write-Host ("  Complete (3/3 intervals): {0} / {1}  ({2}%)" -f $Progress.Complete, $Progress.Total, $pct) -ForegroundColor Green
    Write-Host ("  Partial (1-2 intervals):  {0}" -f $Progress.Partial) -ForegroundColor Yellow
    Write-Host ("  Missing (0 intervals):    {0}" -f $Progress.Missing) -ForegroundColor $(if ($Progress.Missing -gt 0) { "Yellow" } else { "Green" })

    $partialSum = 0
    foreach ($ps in $Progress.PartialList) {
        $h = $Progress.BySymbol[$ps]
        $partialSum += ($requiredIntervals | Where-Object { $h[$_] -gt 0 }).Count
    }
    $jobsDone = $Progress.Complete * 3 + $partialSum
    $jobsTotal = $Progress.Total * 3
    Write-Host ("  Jobs (interval upserts):  ~{0} / {1}" -f $jobsDone, $jobsTotal) -ForegroundColor Gray

    if ($Progress.Partial.Count -gt 0) {
        Write-Host "  Partial symbols:" -ForegroundColor Yellow
        $Progress.PartialList | ForEach-Object { Write-Host "    $_" }
    }

    if ($Progress.Missing.Count -gt 0 -and $Progress.Missing.Count -le 20) {
        Write-Host "  Missing symbols:" -ForegroundColor Yellow
        $Progress.MissingList | ForEach-Object { Write-Host "    $_" }
    }
    elseif ($Progress.Missing.Count -gt 20) {
        Write-Host "  Missing: $($Progress.Missing) (first 10):" -ForegroundColor Yellow
        $Progress.MissingList | Select-Object -First 10 | ForEach-Object { Write-Host "    $_" }
        Write-Host "    ..." -ForegroundColor Gray
    }

    $resumeSym = $null
    if (Test-Path $resumeFile) {
        $line = Get-Content $resumeFile -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($line -match 'FromSymbol=(\S+)') { $resumeSym = $Matches[1] }
        elseif ($line -match 'SYMBOL=(\S+)') { $resumeSym = $Matches[1] }
    }
    if (-not $resumeSym) {
        $firstGap = $equities | Where-Object {
            $Progress.CompleteList -notcontains $_
        } | Select-Object -First 1
        $resumeSym = $firstGap
    }

    if ($SuggestResume -or $Progress.Complete -lt $Progress.Total) {
        Write-Host ""
        if ($resumeSym) {
            Write-Host "  Next resume (if session lost):" -ForegroundColor Cyan
            Write-Host "    .\stop-app.ps1" -ForegroundColor Gray
            Write-Host "    .\scripts\backfill-phase1c-equities.ps1 -SkipPilot -FromSymbol $resumeSym" -ForegroundColor Gray
        }
    }

    if ($LogPath -and (Test-Path $LogPath)) {
        $tail = Get-Content $LogPath -Tail 6 -ErrorAction SilentlyContinue
        Write-Host ""
        Write-Host "  Log tail ($LogPath):" -ForegroundColor DarkGray
        $tail | ForEach-Object { Write-Host "    $_" -ForegroundColor DarkGray }
    }
    elseif (-not $LogPath -and (Test-Path $logDir)) {
        $latest = Get-ChildItem $logDir -Filter "full-board-backfill-*.log" -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($latest) {
            $tail = Get-Content $latest.FullName -Tail 4 -ErrorAction SilentlyContinue
            Write-Host ""
            Write-Host "  Latest log ($($latest.Name)):" -ForegroundColor DarkGray
            $tail | ForEach-Object { Write-Host "    $_" -ForegroundColor DarkGray }
        }
    }
}

do {
    $p = Get-BackfillProgress
    Show-ProgressReport -Progress $p
    if ($Watch) {
        Write-Host ""
        Write-Host "  (refresh in ${IntervalSec}s — Ctrl+C to stop)" -ForegroundColor DarkGray
        Start-Sleep -Seconds $IntervalSec
    }
} while ($Watch)

return $p