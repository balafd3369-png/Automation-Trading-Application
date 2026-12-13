# Agent B — Phase 1D.1: Equity live Platform pipeline

**Prerequisite:** Phase **1C.1** PASS — all `IndexUniverse.Equities` have Platform **historical** minute / 5minute / 15minute in Timescale + Redis  
**Read:** `docs/day4/WORKER-AND-SIGNALR.md`, `docs/day0.6/NIFTY-PLATFORM-CANDLE-PROVENANCE.md`, `docs/phases/PHASE-1A.1-PLATFORM-HISTORY-STRATEGY.md`  
**Verifier (Agent C):** `docs/phase1d.1/AGENT-C-CHECKLIST.md` (create with implementation PR)

**Rule:** Reuse **index** live path — **minimal diff**, no chart UI refactor in this phase (frontend `ChartHub` wiring is **1D.2**).

---

## Problem (today)

| Layer | Indices (4) | Equities (65) |
|-------|-------------|---------------|
| Historical Platform | Timescale + Redis | Timescale + Redis (1C.1) |
| Live durable pipeline | `MarketDataWorker` → `PlatformCandlePipeline` | **None** |
| Live UI path | `ChartHub.CandleUpdated` (unused by SPA) + mixed `chartLive` | Board poll + in-memory `IntradayTickBuilder` + Dhan LTP patch |

Equity charts show **static Platform history** plus **ephemeral** live updates that are **not** upserted to Timescale/Redis. After restart, today’s forming session is lost unless rebuilt from ticks in memory.

---

## Target architecture (north star)

For **all** Platform symbols (indices + full board equities):

```text
m.Stock WebSocket (primary)
  → Equity / index tick ingest
  → PlatformCandlePipeline
  → IntradayTickBuilder (1m / 5m / 15m)
  → Timescale upsert
  → Redis chart series refresh
  → ChartHub CandleUpdated  (+ unified UI event in 1D.2)
  → UI
```

**Broker policy (product):**

| Role | Broker |
|------|--------|
| **Primary** live + historical Platform | **m.Stock** (tokens, backfill, WS — already proven in 1C.1) |
| **Fallback** | **Dhan** — quote backup, daily OHLC / zones when m.Stock thin; **not** primary realtime candle writer |

Phase **1D.1** implements the **backend durable path** for equities. Phases **1D.2** (unified SignalR) and **1D.3** (eliminate Platform history + Dhan live split-brain) are sequenced immediately after.

---

## Scope — Phase 1D.1 only

### In scope

1. Route **live m.Stock ticks** for `IndexUniverse.Equities` into `PlatformCandlePipeline.ProcessTickAsync` (same as NIFTY today).
2. Persist **today’s** bars to Timescale and refresh Redis keys `chart:{SYMBOL}:{interval}:{fast|mid|full}` on each material update (same warmer as indices).
3. Emit **`ChartHub.CandleUpdated`** per symbol/interval (existing hub; frontend subscription deferred to 1D.2).
4. Feature flag + safe rollout (indices unchanged; equities gated).
5. Tests + Agent C evidence (SQL tail bar moves during session; Redis hit after tick).

### Out of scope (explicit)

| Item | Phase |
|------|-------|
| Merge `chartLive` and `CandleUpdated` in the SPA | **1D.2** |
| `PublishChartLiveAsync` Platform tail from pipeline (no Dhan patch for watched Platform charts) | **1D.3** |
| Disable or repurpose `MockMarketService` equity intraday for chart persistence | **1D.3** |
| `60minute` / `day` live aggregation | backlog |
| Second WS connection if single-socket subscribe limit forces split | spike only; document in PR |
| SENSEX BSE-only names without m.Stock token | document exclusions |

---

## Current code anchors (do not reinvent)

| Component | Location | Today |
|-----------|----------|--------|
| Platform live symbols | `PlatformCandlePipeline.PlatformSymbols` | 4 indices only |
| WS subscribe (platform worker) | `MarketDataWorker.RunConnectionAsync` | Tokens `26000`, `26009`, `26037`, `26074` |
| Tick → pipeline gate | `ProcessTickAsync` | Rejects non-`PlatformSymbols` |
| Board WS (separate) | `MStockMarketDataWebSocketService` | All tokens → `MockMarketService` (not Timescale) |
| Candle build | `IntradayTickBuilder` | Shared |
| Store + cache | `TimescaleCandleStore`, `PlatformChartCacheWarmer`, `RedisChartSeriesCache` | Used by pipeline |
| SignalR | `ChartHub` `/hubs/chart` | `CandleUpdated` after worker |
| Equity universe | `IndexUniverse.Equities` | 65 board names |
| Tokens | `IndexUniverse.RegisterKnownEquityInstrumentTokens`, `NseEquityInstrumentTokenResolver` | 1C.1 / ICICIPRULI fixes |

---

## Task 1 — Expand live symbol set

**Option A (recommended):** keep `PlatformSymbols` for **indices**; add `PlatformLiveEquitySymbols` = `IndexUniverse.Equities` (or single helper `PlatformLiveSymbols` = indices ∪ equities).

**Option B:** extend `PlatformSymbols` array — breaks tests that assert `Length == 4`; update `MidcpNiftyPlatformExpansionTests` and docs.

Add configuration (extend `ChartOptions`):

```json
{
  "Chart": {
    "PlatformEquityLiveEnabled": false,
    "PlatformEquityLiveMaxSymbols": 65
  }
}
```

| Flag | Behavior |
|------|----------|
| `PlatformEquityLiveEnabled` | When `true` + `PlatformWorkerEnabled`, equities enter `ProcessTickAsync` and WS subscribe set. |
| `PlatformEquityLiveMaxSymbols` | Safety cap for staged rollout (e.g. start `10` pilot list, then `65`). |

**Verify:** unit test — `ProcessTickAsync("RELIANCE", …)` upserts when flag on; no-op when flag off.

---

## Task 2 — m.Stock WebSocket subscribe (platform worker)

Today `MarketDataWorker` subscribes only to `PlatformIndexTokens`.

**Change:**

1. Build subscribe list = **index tokens** + **equity instrument tokens** for symbols in live equity set (resolved via `IndexUniverse` / in-memory registration — same as backfill).
2. Refresh subscribe every 20s (existing) with updated token list when new tokens register after m.Stock session connect.
3. On each Type-A tick: `TryResolveBoardByInstrumentToken` → if board ∈ live set → `ProcessTickAsync(board, last, open, ct)`.

**Constraints:**

- m.Stock may limit tokens per `subscribe` message — if ingest fails or drops ticks, **batch** into chunks (e.g. 50 tokens) and document in `docs/phase1d.1/WS-SUBSCRIBE-NOTES.md`.
- Worker requires **valid m.Stock session** during cash session (same as indices). Dhan-primary display must **not** disable this worker (only `MStockMarketDataWebSocketService` stands down when `PreferDhanForDisplay`).

**Do not** route equity platform ticks through `MockMarketService.IngestWebSocketTicksAsync` for persistence — single writer = `PlatformCandlePipeline`.

---

## Task 3 — Pipeline behavior for equities

Reuse existing `ProcessTickAsync` body:

- `IntradayTickBuilder.Record` / `BuildBars` for `minute`, `5minute`, `15minute`
- `UpsertCandlesAsync` full intraday series tail (same as indices)
- `RefreshRedisAsync` per interval
- `BroadcastCandleAsync` → `ChartHub`

**Warm on startup:** extend `WarmPreloadAllAsync` to include equity live set when enabled (may lengthen startup — acceptable; log duration).

**Demo ticks:** `ProcessDemoTickAsync` remains **indices only** unless Agent C requests equity demo (default: off).

---

## Task 4 — De-duplication / single writer

While 1D.1 ships, legacy paths still run:

| Path | Action in 1D.1 |
|------|----------------|
| `MStockMarketDataWebSocketService` → equity ticks | Keep for **board LTP**; optional: skip `RecordIntradayTick` for symbols in platform live set (micro-optimization — **1D.3**) |
| Dhan WS → equity | Keep for LTP fallback; **do not** write Platform Timescale from Dhan in this phase |

Document in PR: **Timescale source** for live equity bars = `mstock-worker` (match existing index `Source` column pattern).

---

## Task 5 — Observability

- Extend `ChartPlatformMetrics` / logs: `PlatformEquityLiveTick`, symbol label on upsert (debug).
- Health: worker log line on subscribe — `equityTokenCount`, `indexTokenCount`.
- Optional script `scripts/monitor-phase1d1-live.ps1`: poll Timescale `MAX(time)` for RELIANCE minute where `date = today`.

---

## Task 6 — Tests

1. **Unit:** `PlatformCandlePipeline` accepts RELIANCE when `PlatformEquityLiveEnabled`.
2. **Unit:** `MarketDataWorker` subscribe builder includes known equity token (mock options).
3. **Integration (if harness exists):** one synthetic tick → row in `candles` for today’s bucket.
4. Regression: index live tests unchanged; `MidcpNiftyPlatformExpansionTests` updated if symbol list changes.

---

## Task 7 — Operator runbook (stub)

Add `docs/phase1d.1/LIVE-EQUITY-RUNBOOK.md`:

```powershell
# Enable (local)
$env:Chart__DataPlane = 'Platform'
$env:Chart__PlatformWorkerEnabled = 'true'
$env:Chart__PlatformEquityLiveEnabled = 'true'
$env:Chart__PlatformWorkerDemoTicks = 'false'
.\start-app.ps1
# m.Stock OTP on UI — session required for WS
```

Session: **09:15–15:30 IST**, m.Stock **CONNECTED**.

---

## Success criteria (Agent C PASS)

| # | Criterion | Evidence |
|---|-----------|----------|
| 1 | **RELIANCE** (and spot-check **TCS**, **INFY**) receive live ticks in pipeline | Worker log + metric |
| 2 | **No page refresh** — tail bar **close** changes during session | Manual or `monitor-phase1d1-live.ps1` |
| 3 | **Persisted** — after backend restart, Timescale has **today’s** minute/5m buckets for RELIANCE (not only pre-session backfill) | SQL before/after restart |
| 4 | **Redis** — `chart:RELIANCE:5minute:full` updates TTL/content during session | `redis-cli` or API |
| 5 | **SignalR** — test client on `/hubs/chart` `Subscribe('RELIANCE','5minute')` receives `CandleUpdated` | `tests/perf/signalr-fanout.mjs` pattern |
| 6 | **65 equities** when `PlatformEquityLiveMaxSymbols=65` — subscribe list covers full board (minus documented no-token names) | Token table vs `IndexUniverse.Equities` |
| 7 | Indices **unchanged** — NIFTY live still upserts with flag on | Spot-check NIFTY |

**UI live without refresh** full PASS may require **1D.2** (SPA `ChartHub`); for **1D.1 PASS**, backend persistence + `CandleUpdated` + API tail after reload is sufficient.

---

## Rollout plan

| Stage | `PlatformEquityLiveMaxSymbols` | Purpose |
|-------|-------------------------------|---------|
| Dev | 3 (`RELIANCE`, `TCS`, `INFY`) | Prove pipeline |
| QA | 10 (reuse 1B pilot set) | Load / WS chunking |
| Prod gate | 65 | Full board parity with 1C.1 |

---

## Follow-on briefs (Agent A / product)

| Doc | Goal |
|-----|------|
| `PHASE-1D.2-UNIFIED-LIVE-SIGNALR-AGENT-B-BRIEF.md` | Single client event; Platform forming + historical indistinguishable |
| `PHASE-1D.3-PLATFORM-LIVE-PARITY-AGENT-B-BRIEF.md` | `PublishChartLiveAsync` reads Platform tail; Dhan display-only fallback |

---

## Handoff

- Agent B implements Tasks 1–7 on a feature branch; does **not** set `PHASE-EXECUTION-LOG.md` to PASS.
- Agent C runs `docs/phase1d.1/AGENT-C-CHECKLIST.md` during **live market window** with m.Stock session.
- On PASS, log **Phase 1D.1 — Equity live Platform pipeline** in `PHASE-EXECUTION-LOG.md`.