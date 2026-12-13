# Phase 1D.1 — equity live Platform pipeline (operator)

**Brief:** `docs/phases/PHASE-1D.1-EQUITY-LIVE-PIPELINE-AGENT-B-BRIEF.md`

## Staged rollout

| Stage | `PlatformEquityLiveMaxSymbols` | Live equity set |
|-------|-------------------------------|-----------------|
| 1 (first live session) | **3** | **RELIANCE**, **TCS**, **INFY** — do **not** start at 65 |
| 2 | **10** | `IndexUniverse.Phase1bPilotSymbols` |
| 3 | **65** | Full `IndexUniverse.Equities` |

Finish **1C.1** backfill before stage 1. After Agent C PASS at each stage, bump max and re-run checklist.

## Enable (local)

```powershell
$env:Chart__DataPlane = 'Platform'
$env:Chart__PlatformWorkerEnabled = 'true'
$env:Chart__PlatformEquityLiveEnabled = 'true'
$env:Chart__PlatformEquityLiveMaxSymbols = '3'   # start small
$env:Chart__PlatformWorkerDemoTicks = 'false'
.\start-app.ps1
```

- m.Stock **CONNECTED** during **09:15–15:30 IST**
- Watch backend log: `MarketDataWorker subscribe: tokenCount=... equitiesMissingToken=...`

## Verify

```powershell
# API tail
Invoke-RestMethod 'http://127.0.0.1:45211/api/board/chart/RELIANCE?interval=5minute&depth=fast' |
  Select-Object name, chartSource, @{n='bars';e={$_.candles.Count}}, @{n='last';e={$_.candles[-1]}}

# SignalR (adapt symbol in script if needed)
node tests/perf/signalr-fanout.mjs --hub http://127.0.0.1:45211/hubs/chart --symbol RELIANCE --clients 1
```

SQL (Timescale): today’s `MAX(time)` for RELIANCE minute / 5minute — see `AGENT-C-CHECKLIST.md`.

## Rollback

```powershell
$env:Chart__PlatformEquityLiveEnabled = 'false'
.\start-app.ps1
```

Legacy `chartLive` + board poll unchanged.