# NIFTY Platform chart — candle provenance

**Date:** 2026-11-22  
**Context:** Post Phase 0.6 UI fix. Charts **render** on Platform; this doc answers whether bars are **real market history** vs **synthetic / dev data**.

**Misconception (common until verified):**

```text
Platform chart = real market history
```

**Actual behavior today:**

```text
Platform chart
  = seed data (deterministic dev)
  + demo-worker candles (synthetic, when enabled)
  + mstock-worker live tick aggregation (session + WS, not historical backfill)

NOT:
  m.Stock historical REST bars
  Dhan historical bars
  Timescale rows imported from broker history
```

`chartSource: Platform` means **read path** (Redis → Timescale). It does **not** certify that candles are exchange-faithful historical OHLC.

---

## Source matrix (NIFTY 5m, `Chart:DataPlane=Platform`)

| Source | In pipeline? | Real market history? | Notes |
|--------|--------------|----------------------|--------|
| `seed` | ✅ | ❌ | `PlatformChartSeedRunner` / `PlatformChartSeedDefaults` |
| `demo-worker` | ✅ | ❌ | `MarketDataWorker.RunDemoTicksAsync` → `ProcessDemoTickAsync` |
| `mstock-worker` | ✅ (live session) | ⚠️ Intraday only | WebSocket ticks → `IntradayTickBuilder`; not past-session backfill |
| m.Stock historical bars | ❌ | — | Not used on Platform chart read path |
| Dhan historical bars | ❌ | — | Legacy composite path only |
| Timescale broker-history backfill | ❌ | — | No import job on Platform plane |

---

## Chart read path (API / UI)

```text
BoardController.GetChart
  → ChartDataPlaneChartHistoryProvider (when Chart:DataPlane = Platform)
  → RedisTimescaleChartHistoryProvider.GetChartAsync
       → Redis chart:{symbol}:{interval}:* (hit)
       → else TimescaleCandleStore.ReadCandlesAsync
  → response: chartSource = Platform
```

No Dhan or m.Stock historical candle HTTP call on this chain.

**Key files:**

- `backend/Controllers/BoardController.cs`
- `backend/Services/MarketData/ChartDataPlaneChartHistoryProvider.cs`
- `backend/Services/MarketData/RedisTimescaleChartHistoryProvider.cs`
- `backend/Services/MarketData/TimescaleCandleStore.cs`

---

## Chart write paths (what lands in Timescale / Redis)

### 1. `seed`

```text
PlatformChartSeedRunner / CLI --seed-platform-charts
  → PlatformChartSeedDefaults (flat anchors per symbol, e.g. NIFTY ~25800)
  → TimescaleCandleStore upsert (source = seed)
  → Redis preload / fan-out
```

### 2. `demo-worker`

```text
MarketDataWorker.RunDemoTicksAsync (when Chart:PlatformWorkerDemoTicks = true)
  → PlatformCandlePipeline.ProcessDemoTickAsync
  → flat OHLC near DemoLastBySymbol (e.g. NIFTY ~25_000) + jitter
  → source = demo-worker
```

Off-hours: worker often skips live WS; demo ticks can still publish **synthetic** bars while NSE/BSE are closed.

**Config:** `Chart:PlatformWorkerDemoTicks` (dev default often `true` in `appsettings.Development.json` / `start-app.ps1`).

### 3. `mstock-worker`

```text
MarketDataWorker.RunFeedLoopAsync (live session + m.Stock auth)
  → PlatformCandlePipeline.ProcessTickAsync
  → IntradayTickBuilder
  → source = mstock-worker
```

This **aggregates live ticks into the current session**. It does **not** load prior days from the broker into Timescale.

**Key files:**

- `backend/Services/MarketData/MarketDataWorker.cs`
- `backend/Services/MarketData/PlatformCandlePipeline.cs`

---

## Evidence (local, 2026-11-22)

Timescale `candles` for NIFTY / 5minute (grouped by `source`):

```text
source          | count
----------------+-------
seed            | 24
demo-worker     | 21
test-ist-upsert |  3
```

No `mstock-worker` rows at verification time — consistent with **closed market / weekend** and demo path dominating “new” bars.

Mixed price levels in API/UI (e.g. ~25800 older, ~25000 newer) match **seed + demo-worker**, not a single real NIFTY series.

```bash
docker exec automation-trading-application-timescaledb-1 psql -U platform -d charts -c \
  "SELECT source, COUNT(*) FROM candles WHERE symbol='NIFTY' AND interval='5minute' GROUP BY source ORDER BY 2 DESC;"
```

---

## Current weekend / closed-market behavior

With `PlatformWorkerDemoTicks=true`:

- Charts **may still render** and gain new 5m buckets.
- New bars are **synthetic** (`demo-worker`), not exchange session data.

**Platform validated** (infra, latency, UI) ≠ **Platform provides broker historical candles** (currently false).

---

## Product question (before MIDCPNIFTY / Nifty 50 / prod default Platform)

**What should a user see when the market is closed?**

| Option | Behavior | Pros | Cons |
|--------|----------|------|------|
| **A — Synthetic Platform** | Keep demo ticks; chart updates off-hours | Easy testing; continuous validation | Not market-faithful; misleads if unlabeled |
| **B — Last real session (recommended for production)** | No new demo candles; show last session only | Aligns with TradingView, Kite, Upstox, Dhan | Requires real historical storage or Legacy fallback |

---

## Technical recommendations (before large symbol expansion)

1. **Development:** Keep `PlatformWorkerDemoTicks=true` only in Development / explicit test profiles.
2. **Production path (pick one):**
   - **Gate:** `if MarketClosed → do not emit demo-worker candles`, or
   - **Label:** show **DEMO DATA** (or empty chart + message) when any bar in view has `source` in (`seed`, `demo-worker`).
3. **Historical fidelity (Phase 1A.1):** Decide whether Platform charts must be backed by **real historical bars** (m.Stock/Dhan API and/or Timescale backfill job) vs synthetic acceptable **only** for dev.

MIDCPNIFTY on today's pipeline would behave like NIFTY: **seed + demo-worker**, not broker historical candles, until strategy changes.

---

## Related docs

- `docs/day0.6/CHART-UI-BLANK-ROOT-CAUSE.md` — Legacy vs Platform **read** routing (empty Dhan vs populated Platform)
- `docs/day3/PLATFORM-DATA-PLANE.md` — Redis/Timescale plane
- `docs/day4/WORKER-AND-SIGNALR.md` — worker + demo vs live
- `docs/PHASE-EXECUTION-LOG.md` — phase gates and provenance summary

---

## Suggested next phase

**Phase 1A.1 — Platform historical data strategy** — see **`docs/phases/PHASE-1A.1-PLATFORM-HISTORY-STRATEGY.md`**.

**Pause:** Phase 1A MIDCPNIFTY Agent C sign-off until 1A.1 **APPROVED** (recommended: real historical only in production; no unlabeled synthetic on weekends).