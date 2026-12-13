# Agent C — Phase 1C.1: validate Platform chart coverage for all board equities (excludes 5 indices).
# UI: manually spot-check 9 names only — see docs/phase1c.1/AGENT-C-CHECKLIST.md.
param(
    [string]$ApiBase = "http://127.0.0.1:45211",
    [string]$Interval = "5minute",
    [ValidateSet("fast", "mid", "full")]
    [string]$Depth = "fast",
    [int]$TimeoutSec = 120,
    [int]$PauseMs = 75,
    [switch]$SqlCheck,
    [switch]$ExportMissing
)

$ErrorActionPreference = "Stop"
$indexSkip = @("NIFTY", "BANKNIFTY", "FINNIFTY", "MIDCPNIFTY", "SENSEX")
$bypassCache = @{
    "Cache-Control" = "no-cache"
    "Pragma"        = "no-cache"
}

function Get-PlatformChart {
    param([string]$Symbol)
    $enc = [uri]::EscapeDataString($Symbol)
    # ${enc} required — "$enc?interval" parses as variable "$enc?" in PowerShell
    $uri = "$ApiBase/api/board/chart/${enc}?interval=$Interval&depth=$Depth"
    $resp = Invoke-WebRequest -Uri $uri -Headers $bypassCache -UseBasicParsing -TimeoutSec $TimeoutSec
    if ($resp.StatusCode -ne 200) {
        return $null
    }
    return ($resp.Content | ConvertFrom-Json)
}

$board = Invoke-RestMethod "$ApiBase/api/board" -TimeoutSec 30
$symbols = $board.symbols |
    Where-Object { $_.name -notin $indexSkip } |
    Select-Object -ExpandProperty name |
    Sort-Object

$results = foreach ($s in $symbols) {
    try {
        $c = Get-PlatformChart -Symbol $s
        if ($null -eq $c) {
            [PSCustomObject]@{ Symbol = $s; Bars = 0; ChartSource = $null; Status = "ERROR"; Detail = "No response" }
        }
        else {
            $bars = @($c.candles).Count
            $status = if ($bars -gt 0) { "OK" } else { "EMPTY" }
            [PSCustomObject]@{
                Symbol      = $s
                Bars        = $bars
                ChartSource = $c.chartSource
                Status      = $status
            }
        }
    }
    catch {
        [PSCustomObject]@{
            Symbol      = $s
            Bars        = 0
            ChartSource = $null
            Status      = "ERROR"
            Detail      = $_.Exception.Message
        }
    }
    if ($PauseMs -gt 0) {
        Start-Sleep -Milliseconds $PauseMs
    }
}

$sqlDistinct = $null
if ($SqlCheck) {
    $sql = @"
SELECT symbol, COUNT(*)::int AS bars
FROM candles
WHERE interval = '$Interval'
  AND symbol NOT IN ('NIFTY','BANKNIFTY','FINNIFTY','MIDCPNIFTY','SENSEX')
GROUP BY symbol
ORDER BY symbol;
"@
    $raw = docker exec automation-trading-application-timescaledb-1 psql -U platform -d charts -t -A -F '|' -c $sql 2>&1
    if ($LASTEXITCODE -eq 0) {
        $sqlDistinct = @{}
        foreach ($line in ($raw -split "`n")) {
            $line = $line.Trim()
            if (-not $line) { continue }
            $p = $line -split '\|', 2
            if ($p.Count -eq 2) {
                $sqlDistinct[$p[0].Trim()] = [int]$p[1]
            }
        }
        Write-Host ""
        Write-Host "Timescale distinct equities ($Interval): $($sqlDistinct.Count)" -ForegroundColor Cyan
        $sqlMissing = $symbols | Where-Object { -not $sqlDistinct.ContainsKey($_) -or $sqlDistinct[$_] -le 0 }
        if ($sqlMissing.Count -gt 0) {
            Write-Host "Timescale missing ($($sqlMissing.Count)):" -ForegroundColor Yellow
            $sqlMissing | ForEach-Object { Write-Host "  $_" }
        }
    }
    else {
        Write-Host "Timescale SQL check skipped (docker/psql failed)." -ForegroundColor Yellow
    }
}

$grouped = $results | Group-Object Status | Sort-Object Name
Write-Host ""
Write-Host "Total equities: $($symbols.Count)" -ForegroundColor Cyan
Write-Host "API interval=$Interval depth=$Depth (Cache-Control bypass)" -ForegroundColor Gray
foreach ($g in $grouped) {
    Write-Host ("{0,-8} {1}" -f $g.Name, $g.Count)
}

$ok = @($results | Where-Object Status -eq "OK")
$missing = @($results | Where-Object Status -ne "OK")
Write-Host ""
Write-Host "Chart history present (API): $($ok.Count)" -ForegroundColor Green
Write-Host "Missing chart history (API): $($missing.Count)" -ForegroundColor $(if ($missing.Count -eq 0) { "Green" } else { "Yellow" })
if ($missing.Count -gt 0) {
    Write-Host "Missing symbols (API):" -ForegroundColor Yellow
    $missing.Symbol | ForEach-Object { Write-Host "  $_" }
}

if ($ExportMissing -and $missing.Count -gt 0) {
    $out = Join-Path (Split-Path $PSScriptRoot -Parent) "docs\phase1c.1\chart-missing-$(Get-Date -Format 'yyyyMMdd-HHmmss').txt"
    $missing.Symbol | Set-Content -Path $out
    Write-Host "Wrote $out" -ForegroundColor Gray
}

Write-Host ""
Write-Host "Manual UI sample (9):" -ForegroundColor Cyan
Write-Host "  BUYING:  MARUTI, APOLLOHOSP, AXISBANK"
Write-Host "  SELLING: COALINDIA, ITC, RELIANCE"
Write-Host "  RANGE:   TCS, ICICIBANK, INFY"

return $results