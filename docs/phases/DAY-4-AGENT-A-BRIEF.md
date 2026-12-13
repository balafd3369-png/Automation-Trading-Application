# Agent A — Day 4 Handoff (Worker + Preload + SignalR)

**Branch:** `feature/market-data-platform`  
**Prerequisite:** Day 3 = **PASS** (`docs/PHASE-EXECUTION-LOG.md`)  
**Phase goal:** Live, self-feeding platform — **m.Stock WebSocket → worker → Timescale + Redis → SignalR**; **Dhan = orders only** on Platform chart path.

**తెలుగు:** చార్ట్‌లకు Dhan history కాదు — worker m.Stock ద్వారా క్యాండిల్స్ నింపుతుంది; API చదువుతోంది Redis/Timescale నుండి మాత్రమే.

---

## Objective

Remove chart dependence on **on-demand Dhan history** when `Chart:DataPlane=Platform`.

```text
m.Stock WebSocket
  → MarketDataWorker
  → Candle Aggregator (1m / 5m / 15m)
  → TimescaleDB (truth) + Redis preload (speed)
  → SignalR ChartHub
  → Chart clients

Dhan: trading / orders only — no Platform chart REST reads.
```

**Default remains:** `Chart:DataPlane=Legacy` until Day 4 proven; rollback **config-only**.

---

## Scope — In

| # | Deliverable | Notes |
|---|-------------|--------|
| 1 | **`MarketDataWorker`** | Separate process or hosted worker; m.Stock WS, reconnect, tick publish, freshness |
| 2 | **Candle aggregation** | NIFTY, BANKNIFTY, FINNIFTY × minute, 5minute, 15minute |
| 3 | **Timescale persistence** | `ICandleStore` / `TimescaleCandleStore` upsert idempotent |
| 4 | **Redis preload** | Warm keys compatible with Day 3 format (see below) |
| 5 | **`ChartHub` (SignalR)** | `subscribe(symbol)` / `unsubscribe`; `CandleUpdated` payload |
| 6 | **Metrics on `/metrics`** | Worker + API counters (see metrics table) |
| 7 | **`docs/day4/WORKER-AND-SIGNALR.md`** | Lifecycle, flows, failure handling |

### Metrics (minimum)

| Metric | Role |
|--------|------|
| `ws_reconnects_total` / `ws_reconnects` | Worker WS stability |
| `market_ticks_total` | Ingest volume |
| `market_feed_freshness_seconds` | Staleness SLO input |
| `worker_candle_builds_total` | Bars completed |
| `worker_candle_build_ms` | Build latency |
| `redis_preload_refresh_total` | Cache warming cycles |
| `signalr_connections` | Hub clients |
| Existing Day 3 | `redis_hit_rate`, `redis_chart_*`, `chart_load_ms` |

### Redis keys — **do not change Day 3 format**

Existing read path (`RedisChartSeriesCache`):

```text
chart:{SYMBOL}:{interval}:{fast|mid|full}
```

Examples: `chart:NIFTY:5minute:full`, `chart:BANKNIFTY:minute:fast`.

Worker preload must populate the same keys the API uses for `GetChart` depth suffixes.

---

## Scope — Out

| Item | Reason |
|------|--------|
| Broker order flow changes | Dhan orders smoke must stay green |
| Refactor Day 3 providers | Frozen unless bugfix for worker integration |
| Change Platform cache key format | Day 3 contract |
| Controller JSON contract changes | `ChartResponse` unchanged |
| Frontend chart schema changes | Optional wire-only for SignalR in Day 4 if already stubbed; no breaking JSON |
| Phase 0.6 load tests | After Day 4 PASS |
| MIDCPNIFTY preload | Phase 0 §P0-7 later; **Day 4 scope = 3 indices only** per this brief |

---

## Deliverables (Agent B)

### 1. MarketDataWorker

- Connect **m.Stock** market data WebSocket (credentials **worker only** — §5.5 P0-4).
- Auto-reconnect + backoff logging.
- Emit ticks to aggregator; track last-tick time for freshness metric.

### 2. Candle aggregation

- Build 1m / 5m / 15m from ticks (reuse `IntradayTickBuilder` / session rules where possible — §8 reuse map).
- Symbols: **NIFTY, BANKNIFTY, FINNIFTY** only.

### 3. Timescale writes

- On bar close / upsert: `ICandleStore.UpsertCandlesAsync` idempotent PK `(symbol, interval, bar_time)`.

### 4. Redis preload

- After write, refresh `chart:{sym}:{interval}:{fast|mid|full}` series for hot read.
- Target: Platform `GetChart` → **Redis hit** without Timescale read during normal warm operation.

### 5. SignalR `ChartHub`

Broadcast example:

```json
{
  "symbol": "NIFTY",
  "interval": "5minute",
  "close": 25812.4,
  "time": "..."
}
```

Hub: `subscribe(symbol)`, `unsubscribe(symbol)`; optional Redis pub/sub fan-in on API (§5.1-E aggregate 250–500 ms).

### 6. Documentation

Complete `docs/day4/WORKER-AND-SIGNALR.md` (Agent B fills implementation detail).

---

## Configuration / rollback

```json
{
  "Chart": {
    "DataPlane": "Legacy"
  }
}
```

| Mode | Chart behavior |
|------|----------------|
| `Legacy` | Day 2 Dhan/Legacy path (unchanged) |
| `Platform` | Redis → Timescale; fed by worker when running |

Rollback: `Chart__DataPlane=Legacy` + API restart. Worker may still run; chart API ignores Platform until re-enabled.

---

## Agent C verification

### Infrastructure

- [ ] Redis reachable (6379)
- [ ] Timescale reachable (5433)
- [ ] `platform-infra.ps1` up

### Worker

- [ ] `MarketDataWorker` started (process or service)
- [ ] `market_ticks_total > 0` (when market / feed active; document if closed market)
- [ ] `market_feed_freshness_seconds` within documented target

### Timescale

- [ ] New candle rows for NIFTY 5m (count increases after worker run)

### Redis

- [ ] `KEYS chart:*` includes warmed NIFTY/BANKNIFTY/FINNIFTY entries
- [ ] Platform chart GET → Redis hit (account for OutputCache — use cache-bust query per Day 3 notes)

### SignalR

- [ ] `signalr_connections > 0` with test client
- [ ] Client receives `CandleUpdated` (or hub equivalent)

### Rollback

- [ ] `Chart:DataPlane=Legacy` → golden-compatible Legacy behavior

### PASS criteria (all)

- Worker processes ticks (or documented market-closed exception with synthetic tick test hook)
- Timescale receives candles
- Redis preload active
- SignalR broadcasts active
- Metrics on `/metrics`
- No controller contract changes
- Legacy rollback verified

---

## Sign-off template

Append to `docs/PHASE-EXECUTION-LOG.md`:

```text
PHASE: DAY 4 WORKER + SIGNALR

Build Status: PASS / FAIL

Artifacts:
- MarketDataWorker
- ChartHub
- Redis preload
- WORKER-AND-SIGNALR.md

Verification:
- Tick ingestion verified
- Timescale writes verified
- Redis warm entries verified
- SignalR verified
- Rollback verified

Decision: PASS -> Open Phase 0.6 | FAIL -> Return to Builder
```

**Gate:** Phase 0.6 load/SLO **blocked** until Day 4 PASS.