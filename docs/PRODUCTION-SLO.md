# Production SLOs — Trade with Beast (v1 / 500 users)

**Status:** Active targets from **Phase 0 execution** onward  
**Architecture:** Frozen — see `PHASE0-LOCKED-ARCHITECTURE-AND-IMPLEMENTATION.md` (do not reopen design)  
**తెలుగు:** ఇవి **లక్ష్య సంఖ్యలు** — ర్యాండమ్ ఆప్టిమైజేషన్ కాకుండా ఇవే చూడండి.

---

## Why SLOs exist

Without defined SLOs, teams optimize **random** issues (“feels faster”) instead of **measurable** product goals.

After Day 4 you should prove:

```
Before: NIFTY warm ~5.8 s  (Phase 0.5 baseline)
After:  NIFTY warm ~0.7 s  (Platform + Redis)
```

Record “before” in `docs/PERFORMANCE-BASELINE-PHASE0.5.md`.

---

## Service level objectives (v1)

| SLO | Target | Measurement |
|-----|--------|-------------|
| **Chart open (end-to-end)** | **p95 &lt; 1 s** | Phase 0.6 k6 + UI warm load; indices preloaded |
| **Chart API** (`GET /api/board/chart/...`) | **p95 &lt; 100 ms** | k6 `chart_load_ms`; Prometheus `chart_load_ms` histogram |
| **Redis hit rate** (Platform plane) | **&gt; 90%** | Prometheus `redis_hit_rate` during market hours |
| **SignalR reconnect** | **&lt; 5 s** | Client `chart-stream.service.ts` + `signalr_connections` / reconnect metrics |
| **MarketDataWorker availability** | **&gt; 99.5%** | Heartbeat / health check; `ws_reconnects` not flooding |
| **API availability** | **&gt; 99.9%** | Uptime monitor on `/api/health` or deployment readiness |

### Error budget (practical)

- Chart API **5xx + timeouts**: &lt; **0.1%** of chart requests in a trading session  
- **Broker chart calls on read path**: **0** per user (worker + platform only)

---

## Response headers (operations SLO)

For **Platform** `Chart:DataPlane`, most index chart requests during market hours should show:

| Header | Healthy typical |
|--------|-----------------|
| `X-Chart-Source` | `redis` (fallback `timescale` acceptable) |
| `X-Chart-Data-Age` | **&lt; 5 s** during live session |

Support rule: stale report → read **Source + Age** first (§5.5 in architecture doc).

---

## Day 4 success picture (three users open NIFTY)

```
Desktop → API → Redis   ✅
```

**Must NOT happen:**

```
Desktop → Broker
User → m.Stock REST (for chart history)
User → Dhan Chart API
```

---

## Highest implementation risk (watch this)

**Not** Redis. **Not** Timescale. **Not** SignalR alone.

**Risk:** `MarketDataWorker` candle pipeline:

```
Tick → Build Candle → Interval Close → Persist (Redis + Timescale)
```

If candle generation is wrong → Redis wrong → Timescale wrong → all charts wrong.

**Mitigation (order matters):**

1. **Golden candle fixtures** + unit tests **before** production Redis/Timescale writes (see architecture §5.5 P1).  
2. **Idempotent upsert** PK `(symbol, interval, bar_time)` with OHLC merge rules.  
3. Then scale worker + Redis.

---

## How to measure (tools in repo)

| Activity | Tool / doc |
|----------|------------|
| p50 / p95 / p99 / errors | `k6 run ... tests/perf/chart-load.js` → `docs/PERFORMANCE-BASELINE-PHASE0.5.md` |
| Cold / warm UI | Same baseline doc (manual) |
| Prometheus | `/metrics` on API (and worker when live) |
| Rollback | `Chart:DataPlane=Legacy` — `docs/CONFIGURATION.md` |
| Compliance before paid users | `docs/COMPLIANCE-MARKET-DATA-REDISTRIBUTION.md` |

### Phase 0.5 k6 (tomorrow morning)

```bash
cd Automation-Trading-Application
k6 run -e BASE_URL=http://127.0.0.1:45211 -e SYMBOL=NIFTY -e VUS=10 tests/perf/chart-load.js
```

Record: **p50, p95, p99, avg, http_req_failed rate** (and per-symbol runs for BANKNIFTY / FINNIFTY).

---

## Execution milestones (not architecture)

| Milestone | Done when |
|-----------|-----------|
| **Phase 0.5 baseline complete** | Baseline doc filled (k6 + cold/warm × 3 symbols) |
| **Day 1 complete** | Broker touchpoint audit; dependency map signed |
| **Interfaces in source control** | `backend/Services/MarketData/` — `IMarketDataFeed`, `IChartHistoryProvider`, `IInstrumentCatalog` |
| **Metrics endpoint alive** | `/metrics` returns 200 (minimal counters OK) |
| **Day 4 + Phase 0.6** | p95 &lt; 1 s @ 100 VUs warm; SLO table re-checked |

**తెలుగు:** తదుపరి పని **ఆర్కిటెక్చర్ కాదు** — **0.5 → Day 1 → … → Day 4** అమలు.

---

## Review cadence

- **Daily** during 4-day sprint: chart_load_ms p95, errors, `Chart:DataPlane` value  
- **Each release:** k6 row in `PERFORMANCE-BASELINE-PHASE0.5.md`  
- **Before commercial launch:** compliance doc signed; SLO dashboard or manual scrape documented

---

## Sign-off

| Role | SLO targets accepted | Date |
|------|----------------------|------|
| Engineering | | |
| Product | | |

**Architect note:** Phase 0 is **complete enough to implement**. Do not modify the frozen architecture document; execute and measure.