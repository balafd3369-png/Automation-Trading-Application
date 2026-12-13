# Capture MarketDataWorker logs (1D.1 triage)

The platform worker logs to the **backend** console (`dotnet run` on port **45211**), not to a file unless you enable tee below.

---

## A. Current window (no restart)

1. Click inside the **backend** PowerShell window (not the frontend `npm start` window).
2. **Ctrl+F** and search (paste search terms one at a time):
   - `MarketDataWorker subscribe:`
   - `MarketDataWorker m.Stock WebSocket connected`
   - `MarketDataWorker chart config`
   - `idle` · `reconnect` · `failed` · `exception` · `pipeline`
3. Copy matched lines into chat or a text file.

### Save last ~200 lines from the console buffer (manual)

1. Right-click the **title bar** of the backend console → **Properties**.
2. Set **Screen Buffer Size → Height** to **9999** (optional, keeps more history).
3. Click the console → **Ctrl+A** → **Enter** (copies selection in many Windows terminals)  
   **or** right-click → **Mark** → drag → **Enter**.
4. Paste into Notepad, then keep the last 200 lines:

```powershell
@'
(paste full console text here)
'@ -split "`n" | Select-Object -Last 200 | Set-Content "$env:USERPROFILE\Desktop\backend-last200.txt"
```

Or after paste is already in a file:

```powershell
Get-Content "$env:USERPROFILE\Desktop\backend-console.txt" -Tail 200 |
  Out-File ".\docs\phase1d.1\evidence\worker-last200.txt"
```

---

## B. Next start with a log file (one controlled restart)

Use when the buffer is empty or you need shareable evidence. **Do not** restart in a loop—**once** with tee.

**Shortcut:**

```powershell
cd "...\Automation-Trading-Application"
.\scripts\start-backend-tee-session.ps1
```

Manual equivalent:

```powershell
cd "...\Automation-Trading-Application"
.\stop-app.ps1

$logDir = Join-Path $PWD "docs\phase1d.1\evidence"
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$log = Join-Path $logDir ("worker-{0:yyyyMMdd-HHmm}.log" -f (Get-Date))

$env:Chart__DataPlane = 'Platform'
$env:Chart__PlatformWorkerEnabled = 'true'
$env:Chart__PlatformEquityLiveEnabled = 'true'
$env:Chart__PlatformEquityLiveMaxSymbols = '3'
$env:Chart__PlatformWorkerDemoTicks = 'false'

Push-Location backend
dotnet build -v q
Write-Host "Logging to: $log" -ForegroundColor Cyan
dotnet run --no-launch-profile --urls http://0.0.0.0:45211 2>&1 | Tee-Object -FilePath $log
Pop-Location
```

Start **frontend** separately (`npm start` in `frontend`) if you still need the UI for m.Stock OTP.

After **m.Stock CONNECTED**, wait 1–2 minutes, then in a **second** PowerShell:

```powershell
$log = Get-ChildItem ".\docs\phase1d.1\evidence\worker-*.log" |
  Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName

# Worker lines only
Select-String -Path $log -Pattern 'MarketDataWorker|Platform candle pipeline|m\.Stock WebSocket'
```

### PowerShell: extract the three snippets Agent C needs

```powershell
$log = "C:\path\to\worker-YYYYMMDD-HHmm.log"

"=== SUBSCRIBE ==="
Select-String -Path $log -Pattern 'MarketDataWorker subscribe:' | ForEach-Object Line

"=== CONNECTED (+context) ==="
Select-String -Path $log -Pattern 'MarketDataWorker m\.Stock WebSocket connected' -Context 0,8 |
  ForEach-Object { $_.Line; $_.Context.PostContext }

"=== ERRORS / IDLE / RECONNECT ==="
Select-String -Path $log -Pattern 'idle|reconnect|failed|exception|pipeline|WebSocket session ended' -CaseSensitive:$false |
  Select-Object -First 40 | ForEach-Object Line
```

### Save last 200 log lines

```powershell
Get-Content $log -Tail 200 | Set-Content ".\docs\phase1d.1\evidence\worker-last200.txt"
Get-Content $log -Tail 200 | Set-Clipboard
```

---

## C. If **no** log lines match

| Situation | What it usually means |
|-----------|------------------------|
| No `MarketDataWorker` at all | Wrong window, or backend not this repo build |
| `chart config` shows `PlatformWorkerEnabled=False` | Worker idle by config |
| `PlatformEquityLiveEnabled=False` | Stage 1 flags not passed to child process |
| No `subscribe:` / no `connected` | `canWs` false: no m.Stock token on worker, or outside cash session with `DemoTicks=false` |
| Only `WebSocket idle; reconnecting` | **Case B** — connected but no ticks (matches `market_ticks_total=0`) |
| `idle`/`reconnect` only at **Debug** | Raise log level (see below) or use metrics |

Confirm worker state **without** console (same process):

```powershell
Invoke-RestMethod http://127.0.0.1:45211/metrics |
  Select-String 'market_ticks_total|worker_candle_builds|market_feed_freshness|ws_reconnects'
```

Optional: search startup line in console or log:

```text
Chart config: DataPlane=... PlatformWorkerEnabled=... PlatformEquityLiveEnabled=...
```

### Optional: more verbose worker logs (requires restart)

In `backend/appsettings.Development.json`:

```json
"Logging": {
  "LogLevel": {
    "TradeWithBeast.Services.MarketData.MarketDataWorker": "Debug"
  }
}
```

Then one restart with **tee** (section B). Search `idle` and `reconnect` again.

---

## D. Quick reference: log → A/B/C

| Pattern | Case |
|---------|------|
| No `subscribe:` or `tokenCount=0` | **A** tokens/subscription |
| High `equitiesMissingToken` | **A** token coverage |
| `connected` then `idle`/`reconnect`, metrics `market_ticks_total=0` | **B** no WS ticks |
| Tick activity in logs, metrics still 0 | **C** parse/routing |