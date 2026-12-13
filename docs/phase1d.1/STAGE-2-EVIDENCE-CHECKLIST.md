# Phase 1D.1 Stage 2 — evidence checklist (10 symbols)

**Prerequisite:** [Stage 1 PASS](./evidence/PHASE-1D.1-STAGE-1-SIGN-OFF-2026-11-23.md)  
**When:** NSE cash **09:15–15:30 IST**, m.Stock **CONNECTED**  
**Sign-off form:** [PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md](./PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md)  
**Runbook:** [STAGE-2-AGENT-C.md](./STAGE-2-AGENT-C.md)

**Pilot set** (`IndexUniverse.Phase1bPilotSymbols`, first 10):

`RELIANCE` `TCS` `INFY` `HDFCBANK` `ICICIBANK` `SBIN` `ITC` `LT` `BHARTIARTL` `KOTAKBANK`

**Out of scope this session:** `MaxSymbols=65`, 1D.2, ChartHub wiring, auto-refresh UI, architecture/parser/backend feature work — **measurement only** unless a gate FAILs.

---

## Before session

- [ ] New cash session (do not reuse Stage 1 flag state mid-stream)
- [ ] `.\stop-app.ps1` then env block with **`PlatformEquityLiveMaxSymbols=10`**
- [ ] `ASPNETCORE_ENVIRONMENT=Development` (tee script sets this)
- [ ] `.\scripts\start-backend-tee-session.ps1` or `start-app.ps1` per runbook
- [ ] m.Stock OTP — `GET /api/broker/session` → connected / `restSessionValid`
- [ ] Worker log line: `MarketDataWorker subscribe: tokenCount=... equitiesMissingToken=0` (expect **14** tokens: 10 equity + 4 index)
- [ ] Metrics baseline: `market_ticks_total`, `worker_candle_builds_total`, `market_feed_freshness_seconds`

---

## T0 capture (~session start + 2 min after OTP)

```powershell
.\scripts\collect-phase1d1-gates.ps1 -Stage 2 -Label T0
```

Save console output (or tee to `docs/phase1d.1/evidence/stage2-YYYYMMDD-T0.txt`).

| Check | T0 | PASS criterion |
|-------|-----|----------------|
| SQL 1A row count | | **30** rows (10 × minute/5m/15m) |
| SQL 1A `latest_bucket` | | **Today** (IST date in DB) for all 30 |
| SQL 1B row count | | **30** rows |
| SQL 1B `source` | | **`mstock-worker`** on all tails |
| API (10 symbols) | | `chartSource=Platform`; tail **today** |
| Redis (10 keys) | | TTL > 0; note each `payloadSha16` |
| Metrics freshness | | `market_feed_freshness_seconds` low |
| WS ingest (grep) | | No sustained `unknownToken`; `ticksAccepted` > 0 |

---

## Wait interval

- [ ] **~5 minutes** during active cash session (do not change env flags)

---

## T1 capture

```powershell
.\scripts\collect-phase1d1-gates.ps1 -Stage 2 -Label T1
```

| Check | T0 → T1 | PASS |
|-------|---------|------|
| SQL 1A | `latest_bucket` and/or `bars_today` | Increases for symbols with ticks |
| SQL 1B | `close` on minute / 5m | Moves on liquid names |
| API | `close` / tail time | Advances or changes |
| Redis | `payloadSha16` per symbol | **Different** from T0 for active symbols |
| Metrics | counters | `market_ticks_total` / `worker_candle_builds_total` **higher** than T0 |

---

## SignalR (per symbol, 5minute, 45s)

```powershell
cd tests\perf
$symbols = 'RELIANCE','TCS','INFY','HDFCBANK','ICICIBANK','SBIN','ITC','LT','BHARTIARTL','KOTAKBANK'
foreach ($s in $symbols) {
  node signalr-fanout.mjs -BaseUrl http://127.0.0.1:45211 -Symbol $s -Clients 1 -DurationSec 45
}
```

| Symbol | `messages` > 0 | PASS |
|--------|----------------|------|
| RELIANCE | | ☐ |
| TCS | | ☐ |
| INFY | | ☐ |
| HDFCBANK | | ☐ |
| ICICIBANK | | ☐ |
| SBIN | | ☐ |
| ITC | | ☐ |
| LT | | ☐ |
| BHARTIARTL | | ☐ |
| KOTAKBANK | | ☐ |

---

## Health watches (optional but recommended)

```powershell
.\scripts\grep-worker-log.ps1
Invoke-WebRequest http://127.0.0.1:45211/metrics -UseBasicParsing | Select-String 'market_ticks_total|worker_candle_builds|ws_reconnects|unknownToken'
```

| Watch | PASS |
|-------|------|
| `ws_reconnects_total` | Stable (no storm) |
| `unknownToken` in ingest flush | Not growing without bound |
| Text `Max allowed subscription reached` | Absent or rare (triage if frequent) |

---

## SQL 1D (recommended, not blocking Stage 2)

- [ ] Backend restart with same flags; re-run SQL 1A — still **30** today rows

---

## Sign-off handoff

- [ ] Fill [PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md](./PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md)
- [ ] Archive evidence: `docs/phase1d.1/evidence/session-YYYY-MM-DD-stage2-gates.md`
- [ ] On PASS: entry in `PHASE-EXECUTION-LOG.md`; open **Stage 3** planning only after sign-off

**1D.2:** Chart auto-refresh / Angular ChartHub merge — **not** a gate here.