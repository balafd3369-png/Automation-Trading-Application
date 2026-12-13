# Stage 2 session card

**→ Printable one-page runbook:** [`STAGE-2-ONE-PAGE-RUNBOOK.md`](./STAGE-2-ONE-PAGE-RUNBOOK.md)  
**→ Sign-off ticks:** [`STAGE-2-SIGN-OFF-CHECKLIST.md`](./STAGE-2-SIGN-OFF-CHECKLIST.md)  

**Governance:** [`PHASE-1D.1-ROLLOUT-STATUS.md`](./PHASE-1D.1-ROLLOUT-STATUS.md) · `feature/market-data-platform` @ `40a278f`  
**Mode:** Controlled rollout validation — measurement and sign-off only; failed gate only (no scope expansion).

## Official state

| Item | Status |
|------|--------|
| 1C | ✅ PASS |
| 1C.1 | ✅ PASS |
| 1D.1 Stage 1 | ✅ PASS |
| **1D.1 Stage 2** | 🎯 **THIS SESSION** |
| 1D.1 Stage 3 | ⏳ WAITING |
| 1D.2 | 🔒 FROZEN |

## Freeze (do not do)

❌ `MaxSymbols=65` · 1D.2 · ChartHub/Angular · auto-refresh · architecture · parser · new backend features

## Startup

```powershell
cd Automation-Trading-Application
.\stop-app.ps1

$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Chart__DataPlane = 'Platform'
$env:Chart__PlatformWorkerEnabled = 'true'
$env:Chart__PlatformEquityLiveEnabled = 'true'
$env:Chart__PlatformEquityLiveMaxSymbols = '10'
$env:Chart__PlatformWorkerDemoTicks = 'false'

.\scripts\start-backend-tee-session.ps1
```

OTP → **m.Stock CONNECTED**

## Execution sequence

```text
Startup → OTP → T0 → ~5 min → T1 → SignalR (10) → sign-off template → evidence archive
```

## Pilots (10)

`RELIANCE` `TCS` `INFY` `HDFCBANK` `ICICIBANK` `SBIN` `ITC` `LT` `BHARTIARTL` `KOTAKBANK`

## Collect

```powershell
.\scripts\collect-phase1d1-gates.ps1 -Stage 2 -Label T0
# ~5 minutes (cash session, flags unchanged)
.\scripts\collect-phase1d1-gates.ps1 -Stage 2 -Label T1
```

## SignalR (45s each, `tests\perf`)

```powershell
foreach ($s in 'RELIANCE','TCS','INFY','HDFCBANK','ICICIBANK','SBIN','ITC','LT','BHARTIARTL','KOTAKBANK') {
  node signalr-fanout.mjs -BaseUrl http://127.0.0.1:45211 -Symbol $s -Clients 1 -DurationSec 45
}
```

## PASS bar

| Gate | Pass when |
|------|-----------|
| SQL 1A | **30** rows today; T0→T1 advance |
| SQL 1B | **30** tails; `mstock-worker` |
| API | `chartSource=Platform`; today for all **10** |
| Redis | `payloadSha16` changes T0→T1 (all 10) |
| SignalR | `CandleUpdated` / `messages` > 0 for all **10** |
| Metrics | `market_ticks_total`, `worker_candle_builds_total` rise; `market_feed_freshness_seconds` low; **no regressions** |

## Sign-off

1. Fill [`PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md`](./PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md)  
2. Archive → `evidence/session-YYYY-MM-DD-stage2-gates.md`  
3. On PASS → `PHASE-EXECUTION-LOG.md` + update `PHASE-1D.1-ROLLOUT-STATUS.md`

**If a gate fails:** investigate **that gate only**; do not broaden scope.

## Rollout path (after this session)

```text
Stage 2 PASS → Stage 3 (65) → Stage 3 PASS → 1D.2 → ChartHub → Angular → broker-style live charts
```