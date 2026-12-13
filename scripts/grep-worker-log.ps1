# Extract MarketDataWorker lines from a tee'd backend log (see docs/phase1d.1/CAPTURE-WORKER-LOGS.md)
param(
    [Parameter(Mandatory = $false)]
    [string] $LogPath,
    [int] $TailLines = 0
)

$root = Split-Path -Parent $PSScriptRoot
if (-not $LogPath) {
    $dir = Join-Path $root 'docs\phase1d.1\evidence'
  $latest = Get-ChildItem -Path $dir -Filter 'worker-*.log' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $latest) {
        Write-Error "No worker-*.log under $dir. Start backend with Tee-Object (see CAPTURE-WORKER-LOGS.md)."
        exit 1
    }
    $LogPath = $latest.FullName
}

Write-Host "Log: $LogPath" -ForegroundColor Cyan

$logItem = Get-Item -LiteralPath $LogPath -ErrorAction SilentlyContinue
if ($logItem -and $logItem.Length -lt 4096) {
    Write-Warning "Log is very small ($($logItem.Length) bytes) — often a truncated tee. Use -LogPath on a full capture, or run .\scripts\start-backend-tee-session.ps1 (start-app.ps1 does not tee)."
}

if ($TailLines -gt 0) {
    $tmp = Join-Path $env:TEMP "worker-tail-$TailLines.txt"
    Get-Content $LogPath -Tail $TailLines | Set-Content $tmp
    $LogPath = $tmp
    Write-Host "Scoped to last $TailLines lines -> $tmp" -ForegroundColor Gray
}

$patterns = @(
    'MarketDataWorker subscribe:',
    'MarketDataWorker chart config',
    'MarketDataWorker m\.Stock WebSocket connected',
    'MarketDataWorker WebSocket',
    'Platform candle pipeline',
    'MarketDataWorker WS ingest',
    'ticksAccepted=',
    'unknownToken',
    'firstDrop=',
    'WS outbound login',
    'DROP-POINT',
    'idle|reconnect|failed|exception|WebSocket session ended'
)

foreach ($p in $patterns) {
    Write-Host "`n=== $p ===" -ForegroundColor Yellow
    Select-String -Path $LogPath -Pattern $p -CaseSensitive:$false -ErrorAction SilentlyContinue |
        ForEach-Object { $_.Line }
}