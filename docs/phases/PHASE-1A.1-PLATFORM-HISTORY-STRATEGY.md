# Phase 1A.1 — Platform historical data strategy

**Branch:** `feature/market-data-platform`  
**Prerequisite:** Phase 0.6 **PASS**; UI Platform chart **PASS**; provenance doc **approved** (`docs/day0.6/NIFTY-PLATFORM-CANDLE-PROVENANCE.md`)  
**Blocks:** Phase **1A** MIDCPNIFTY Agent C sign-off; Phase **1B** Nifty 50; production default `Chart:DataPlane=Platform`  
**Process:** Agent A (this doc) → **stakeholder approval** → Agent B (implementation phase, TBD brief) → Agent C

---

## Goal

Define **what a Platform chart means** for users and operators.

```text
Platform chart ≠ “synthetic dev chart” (unless explicitly labeled)

Production expectation:
  Real historical market candles through the last traded session
  + live session aggregation from worker (mstock-worker)
  No unlabeled demo-worker or seed bars for end users
```

---

## Central question (must be answered before symbol expansion)

**When a user opens a chart on Saturday or Sunday, what should they see?**

| Answer | Policy |
|--------|--------|
| **Synthetic / demo bars** | Acceptable **only** in Development, or with visible **DEMO DATA** / **SIMULATED MARKET DATA** badge |
| **Real historical only** | **Recommended for production** — last traded session (and prior history) from Timescale; **no new synthetic candles** when market is closed |

**Stakeholder recommendation (pre-approval):** **Real historical candles only. No synthetic candles** for production users.

---

## Decision 1 — History source

### Options

| Option | Description | Pros | Cons |
|--------|-------------|------|------|
| **A — m.Stock historical API** | Chart reads call m.Stock REST on cache miss | Matches primary live feed | Broker coupling; rate limits; latency on miss |
| **B — Dhan historical API** | Chart reads call Dhan (Legacy path today) | Existing `MockMarketService` / Dhan pipeline | Same coupling; Platform path explicitly avoided Phase 0–4 |
| **C — Timescale after backfill** | One-time (and incremental) broker download → **Timescale** → chart **only** Redis/Timescale | Broker independence; warm path matches Day 3–4; offline/weekend reads | Backfill job + retention ops; initial build effort |

### Recommended architecture (pre-approval)

```text
Broker historical API (m.Stock and/or Dhan — pick primary ingest)
        ↓
  Backfill / gap-fill worker (idempotent upsert)
        ↓
      Timescale (source column: mstock-historical | dhan-historical | mstock-worker)
        ↓
  Redis warm cache (unchanged keys)
        ↓
  GET /api/board/chart/* (Chart:DataPlane=Platform, chartSource: Platform)
```

**Read path rule:** Platform chart HTTP handler **never** calls broker historical APIs directly after backfill is in place. Reuse existing `RedisTimescaleChartHistoryProvider`.

**Ingest rule (APPROVED):** **Dual ingest for backfill only** — **primary m.Stock**, **fallback Dhan** when m.Stock returns empty/error for a chunk. Chart API **never** calls brokers; users always read **Redis → Timescale → Platform**.

**Legacy path:** `Chart:DataPlane=Legacy` remains rollback and parity reference until Platform Timescale coverage matches golden / Dhan for scoped symbols.

### Reuse in repo (implementation hints — not Phase 1A.1 scope)

- Dhan historical POST: `backend/Broker/DhanReferenceFeed.cs` (`charts/historical`)
- Session/today backfill patterns: `MockMarketService.cs` (`TryLoadTodaySessionBarsAsync`, backfill logging)
- Platform write/read: `TimescaleCandleStore.cs`, `PlatformCandlePipeline.cs`, `PlatformChartSeedRunner`

---

## Decision 2 — Weekend / closed-market behaviour

| Environment | `Chart:PlatformWorkerDemoTicks` | Worker behaviour | User-visible chart |
|-------------|--------------------------------|------------------|-------------------|
| **Development** | `true` (default in Development profile) | Demo ticks + seed allowed for CI/local | Synthetic OK **if** UI disclosure enabled (see Decision 3) |
| **Production** | **`false`** | No `demo-worker` writes when market closed; live WS → `mstock-worker` only in session | **Last real session + historical backfill** only |
| **Production (pre-backfill)** | `false` | No demo | Show history from Timescale if present; else empty state + message — **not** Legacy Dhan unless explicit fallback flag |

**Additional production gates (recommended):**

- Do not run `PlatformChartSeedDefaults` / `--seed-platform-charts` against production stores (or restrict `source=seed` from API responses).
- `MarketDataWorker`: when `!NseCashSession.IsLiveIntradayWindowNow()` and `PlatformWorkerDemoTicks=false`, **skip** `RunDemoTicksAsync` entirely.

---

## Decision 3 — UI disclosure

If **any** candle in the loaded window has `source` in `seed`, `demo-worker`, or unknown synthetic:

- Show a persistent badge: **`DEMO DATA`** or **`SIMULATED MARKET DATA`**
- Optional tooltip: “Not exchange OHLC; for development and testing only.”

If **all** candles are `mstock-historical`, `dhan-historical`, `mstock-worker` (live session), **no** badge.

**API option (future):** expose `dataQuality: Live | Historical | Simulated` or per-response `candleSourcesSummary` so UI does not guess from OHLC shape.

---

## Decision 4 — Demo vs production policy (summary)

| Data class | Dev | Production |
|------------|-----|------------|
| `seed` | Allowed (empty DB bootstrap) | **Disallowed** on user-facing stores or filtered from chart API |
| `demo-worker` | Allowed with badge if demo ticks on | **Off** (`PlatformWorkerDemoTicks=false`) |
| `mstock-worker` | Live session | Live session |
| Broker historical in Timescale | Required before “production Platform” claim | **Required** |

---

## Deliverables (this phase)

| # | Deliverable | Owner | Status |
|---|-------------|-------|--------|
| 1 | **Historical source decision** (m.Stock vs Dhan vs dual for backfill only) | Stakeholder + Agent A | **OPEN** |
| 2 | **Weekend behaviour decision** (production = real only) | Stakeholder | **RECOMMENDED: real only** |
| 3 | **Demo vs production policy** (config matrix + seed policy) | Agent A | **DRAFT in this doc** |
| 4 | **Backfill architecture** (job boundaries, idempotency, `source` values) | Agent B brief (next) | **OPEN** |
| 5 | **Timescale retention** (how far back, per interval, compaction) | Agent A + ops | **OPEN** |
| 6 | **UI disclosure spec** (badge rules, empty states) | Agent B brief (next) | **OPEN** |

### Timescale retention (draft for approval)

| Topic | Proposal |
|-------|----------|
| **Retention window** | Indices: **2 years** 1m/5m/15m (adjust per disk); align with broker API max range |
| **Primary key** | Keep `(symbol, interval, bar_time)` upsert semantics |
| **Live vs historical** | Same table; distinguish via `source` |
| **Purge** | No auto-purge in v1; optional Timescale retention policy in v2 |
| **Compression** | Timescale hypertable compression after N days (ops follow-up) |

### Backfill architecture (draft for Agent B)

```text
PlatformHistoryBackfillService (hosted or CLI)
  - Inputs: symbol list (IndexUniverse), intervals, from/to IST session dates
  - Fetch: IHistoricalCandleProvider (m.Stock impl first; Dhan adapter optional)
  - Write: TimescaleCandleStore.UpsertAsync (source = mstock-historical | dhan-historical)
  - Post: RedisChartSeriesCache.InvalidateOrWarm(symbol, interval)
  - Schedule: one-time per symbol rollout; daily gap-fill after close (optional 1A.2)
```

**Idempotency:** Same as existing upsert (`ON CONFLICT` update). **Never** overwrite `mstock-worker` live bar with stale historical fetch for same `bar_time` without explicit merge policy (recommend: historical backfill only for `bar_time < session open today` or empty row).

---

## Out of scope (Phase 1A.1)

| Item | When |
|------|------|
| MIDCPNIFTY / Nifty 50 symbol expansion | After 1A.1 **APPROVED** + backfill plan for index set |
| Full Phase 0.6 ladder re-run | Optional after backfill |
| Changing Redis cache key format | Frozen |
| Removing Legacy plane | After Platform historical parity proven |

---

## Approval checklist (stakeholder sign-off)

**Status: APPROVED** — implementation opened via `PHASE-1A.1-AGENT-B-BRIEF.md`

```text
PHASE: 1A.1 PLATFORM HISTORICAL DATA STRATEGY

Approved: YES
Date: 2026-11-22
Approver: Product / Architecture Review

Decisions:
[X] History source: Dual ingest — Primary m.Stock; Secondary/Fallback Dhan (ingestion only)
[X] Production weekend: real historical only (no synthetic)
[X] PlatformWorkerDemoTicks: false in Production; true in Development only
[X] UI: DEMO DATA badge when synthetic sources present
[X] Timescale retention: 2 years for indices (1m, 5m, 15m)

Builder: docs/phases/PHASE-1A.1-AGENT-B-BRIEF.md
Verifier: docs/phase1a.1/AGENT-C-CHECKLIST.md
Gate: Phase 1A MIDCPNIFTY Agent C remains blocked until 1A.1 PASS
```

---

## Sequence after approval

```text
1A.1 APPROVED
  → Agent B: backfill + prod config gates + UI badge
  → Agent C: weekend NIFTY chart = broker-faithful OHLC; no demo-worker in prod profile
  → Resume 1A MIDCPNIFTY (same pipeline, same history rules)
  → 1B Nifty 50
```

---

## Related docs

- `docs/day0.6/NIFTY-PLATFORM-CANDLE-PROVENANCE.md` — as-built provenance (2026-11-22)
- `docs/day3/PLATFORM-DATA-PLANE.md` — Redis/Timescale read plane
- `docs/day4/WORKER-AND-SIGNALR.md` — live worker vs demo ticks
- `docs/PHASE-EXECUTION-LOG.md` — phase gates
- `docs/phases/PHASE-1A-MIDCPNIFTY-AGENT-A-BRIEF.md` — **paused** until 1A.1 approved