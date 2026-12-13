# Phase 1D.1 Stage 2 — Agent C (10 symbols)

**Prerequisite:** [Stage 1 PASS](./evidence/PHASE-1D.1-STAGE-1-SIGN-OFF-2026-11-23.md)  
**When:** 09:15–15:30 IST, **new session** (do not change flags mid-session)  
**Checklist:** [STAGE-2-EVIDENCE-CHECKLIST.md](./STAGE-2-EVIDENCE-CHECKLIST.md)  
**Sign-off:** [PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md](./PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md)  
**Evidence archive:** copy [session-YYYY-MM-DD-stage2-gates-TEMPLATE.md](./evidence/session-YYYY-MM-DD-stage2-gates-TEMPLATE.md) → `session-<date>-stage2-gates.md`  
**Not in scope:** 1D.2 UI merge, ChartHub Angular work, jump to 65 symbols

## Config

```powershell
.\stop-app.ps1
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Chart__DataPlane = 'Platform'
$env:Chart__PlatformWorkerEnabled = 'true'
$env:Chart__PlatformEquityLiveEnabled = 'true'
$env:Chart__PlatformEquityLiveMaxSymbols = '10'
$env:Chart__PlatformWorkerDemoTicks = 'false'
.\scripts\start-backend-tee-session.ps1
```

Worker uses the first **10** entries of `IndexUniverse.Phase1bPilotSymbols`:

| # | Symbol |
|---|--------|
| 1 | RELIANCE |
| 2 | TCS |
| 3 | INFY |
| 4 | HDFCBANK |
| 5 | ICICIBANK |
| 6 | SBIN |
| 7 | ITC |
| 8 | LT |
| 9 | BHARTIARTL |
| 10 | KOTAKBANK |

*(Pilot list is code-defined; Stage 1 canaries remain in the set.)*

## PASS gates (same as Stage 1, wider surface)

| Gate | Stage 2 expectation |
|------|---------------------|
| **SQL 1A** | **30 rows** (10 symbols × minute/5m/15m); buckets advance T0 → T1 |
| **SQL 1B** | 30 tail rows; `source` = `mstock-worker` |
| **API** | `chartSource=Platform`, today’s tail for **all 10** |
| **Redis** | `chart:{SYM}:5minute:full` present; payload changes T0 → T1 |
| **SignalR** | `CandleUpdated` > 0 for **each** of the 10 (5m acceptable) |

## Collection

```powershell
.\scripts\collect-phase1d1-gates.ps1 -Stage 2 -Label T0
# ~5 min
.\scripts\collect-phase1d1-gates.ps1 -Stage 2 -Label T1
```

SignalR (45s each):

```powershell
cd tests\perf
foreach ($s in 'RELIANCE','TCS','INFY','HDFCBANK','ICICIBANK','SBIN','ITC','LT','BHARTIARTL','KOTAKBANK') {
  node signalr-fanout.mjs -BaseUrl http://127.0.0.1:45211 -Symbol $s -Clients 1 -DurationSec 45
}
```

## Health watches (tee / metrics)

- `market_ticks_total` and `worker_candle_builds_total` increasing  
- `market_feed_freshness_seconds` low (< few seconds)  
- `ws_reconnects_total` stable (no storm)  
- Worker ingest: no sustained `unknownToken` growth  
- `Max allowed subscription reached` text — triage if appears often (10 equities + 4 indices = 14 tokens)

## After Stage 2 PASS

Stage 3: `PlatformEquityLiveMaxSymbols=65` on a **later** session.  
1D.2 only after rollout stages per plan.