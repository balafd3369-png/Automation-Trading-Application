# Phase 1C.1 — all board equities × Platform intervals (reuse Phase 1B pipeline)
param(
    [int]$Days = 30,
    [switch]$SkipPilot,
    # Resume after session expiry — first symbol in list order (e.g. EICHERMOT)
    [string]$FromSymbol,
    # 0 = exit on first session failure (default). See docs/phase1c.1/SESSION-RETRY-RULES.md
    [int]$MaxSessionRetries = 0,
    [int]$SessionRetryWaitSec = 120,
    [string[]]$ExcludeSymbols = @()
)

$ErrorActionPreference = "Stop"
$pilot = @(
    "RELIANCE", "TCS", "INFY", "HDFCBANK", "ICICIBANK",
    "SBIN", "ITC", "LT", "BHARTIARTL", "KOTAKBANK"
)
# Matches IndexUniverse.Equities on board (65)
$all = @(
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
$intervals = @("minute", "5minute", "15minute")
$symbols = if ($SkipPilot) {
    $all | Where-Object { $pilot -notcontains $_ }
} else {
    $all
}
if ($ExcludeSymbols -and $ExcludeSymbols.Count -gt 0) {
    $ex = $ExcludeSymbols | ForEach-Object { $_.Trim().ToUpperInvariant() }
    $symbols = @($symbols | Where-Object { $ex -notcontains $_ })
    Write-Host "Excluding: $($ex -join ', ')" -ForegroundColor Yellow
}
if ($FromSymbol) {
    $from = $FromSymbol.Trim().ToUpperInvariant()
    $idx = [Array]::IndexOf(@($symbols), $from)
    if ($idx -lt 0) {
        Write-Error "FromSymbol '$from' not in current symbol set (check -SkipPilot)."
    }
    $symbols = $symbols[$idx..($symbols.Count - 1)]
    Write-Host "Resuming from $from ($($symbols.Count) symbols)" -ForegroundColor Yellow
}
$scriptDir = $PSScriptRoot
$backfill = Join-Path $scriptDir "backfill-platform-history.ps1"
$repoRoot = Split-Path $scriptDir -Parent
$logDir = Join-Path $repoRoot "docs\phase1c.1"
$resumeFile = Join-Path $logDir "backfill-resume-point.txt"
$logName = "full-board-backfill-$(Get-Date -Format 'yyyyMMdd-HHmmss').log"
$logPath = Join-Path $logDir $logName

function Test-SessionFailureOutput {
    param([string]$Text)
    return $Text -match 'm\.Stock session missing|session missing|Unknown symbol or instrument token'
}

function Write-ResumePoint {
    param([string]$Symbol, [string]$Interval)
    $ts = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    @(
        "FAILED_AT=$ts"
        "SYMBOL=$Symbol"
        "INTERVAL=$Interval"
        "FromSymbol=$Symbol"
        "COMMAND=.\scripts\backfill-phase1c-equities.ps1 -SkipPilot -FromSymbol $Symbol"
    ) | Set-Content -Path $resumeFile -Encoding UTF8
}

if (-not (Test-Path $logDir)) {
    New-Item -ItemType Directory -Path $logDir -Force | Out-Null
}

Write-Host "Phase 1C.1 equity backfill: $($symbols.Count) symbols × $($intervals.Count) intervals, $Days days" -ForegroundColor Cyan
Write-Host "Log: $logPath" -ForegroundColor Gray
Write-Host "Requires m.Stock session (see docs/phase1c.1/BACKFILL-FULL-BOARD-RUNBOOK.md)" -ForegroundColor Yellow

$jobs = 0
$ok = 0
foreach ($sym in $symbols) {
    foreach ($iv in $intervals) {
        $jobs++
        $line = "=== $sym $iv ==="
        Write-Host "`n$line" -ForegroundColor Cyan
        Add-Content -Path $logPath -Value $line
        $attempt = 0
        $jobOk = $false
        $jobOutput = ""
        do {
            $attempt++
            $jobOutput = & $backfill -Symbol $sym -Interval $iv -Days $Days 2>&1 | Tee-Object -FilePath $logPath -Append | Out-String
            if ($LASTEXITCODE -eq 0) {
                $jobOk = $true
                break
            }
            $sessionFail = Test-SessionFailureOutput $jobOutput
            if ($sessionFail -and $attempt -le $MaxSessionRetries) {
                $wait = "Session failure — retry $attempt / $MaxSessionRetries in ${SessionRetryWaitSec}s (refresh m.Stock)"
                Write-Host $wait -ForegroundColor Yellow
                Add-Content -Path $logPath -Value $wait
                Start-Sleep -Seconds $SessionRetryWaitSec
                continue
            }
            break
        } while ($true)

        if (-not $jobOk) {
            $fail = "FAILED $sym $iv (exit $LASTEXITCODE)"
            Write-Host $fail -ForegroundColor Red
            Add-Content -Path $logPath -Value $fail
            Write-ResumePoint -Symbol $sym -Interval $iv
            Write-Host "Resume point: $resumeFile" -ForegroundColor Yellow
            Write-Host "  .\scripts\backfill-phase1c-equities.ps1 -SkipPilot -FromSymbol $sym" -ForegroundColor Gray
            exit $LASTEXITCODE
        }
        $ok++
        Add-Content -Path $logPath -Value "OK $sym $iv"
    }
}

Write-Host "`nPhase 1C.1 backfill complete. $ok / $jobs OK" -ForegroundColor Green
Write-Host "LOG=$logPath" -ForegroundColor Gray