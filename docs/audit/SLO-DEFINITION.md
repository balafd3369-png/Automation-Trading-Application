# SLO definition — Day 1 targets (documentation)

**Binding SLOs for operations:** `docs/PRODUCTION-SLO.md`  
**This file:** Day 1 agreed **future-phase targets** — **no implementation** in Day 1.

---

## Chart API (post-Platform — target state)

| Metric | Target | Measurement |
|--------|--------|---------------|
| Chart API **P95** | **&lt; 300 ms** | `chart_load_ms` / k6 warm, Platform path |
| Chart API **P99** | **&lt; 500 ms** | same |
| Error rate | **&lt; 1%** | 5xx + timeout / chart requests |
| Chart open E2E **P95** | **&lt; 1 s** | UI or API per `PRODUCTION-SLO.md` |

**Phase 0.5 actual (Legacy):** NIFTY cold **~22 s**; warm API **~14–67 ms** with **0 bars** — baseline only.

---

## Platform freshness (Day 4+)

| Metric | Target |
|--------|--------|
| Worker data age | **&lt; 2 s** (`X-Chart-Data-Age`) |
| SignalR push delay | **&lt; 500 ms** (aggregated ticks) |

---

## Availability

| Component | Target |
|-----------|--------|
| API | **99.9%** market hours |
| MarketDataWorker | **99.5%** |

---

## Redis / Timescale (Day 3+)

| Metric | Target |
|--------|--------|
| `redis_hit_rate` | **&gt; 90%** index charts (market hours) |
| Timescale restore | RPO documented in `CONFIGURATION.md` |

---

## Verdict use

- Day 1: **no SLO enforcement** — inventory + logging only  
- Phase 0.6: **p95 &lt; 1 s** @ 100 VUs warm  
- Post Day 4: compare to this table + `PRODUCTION-SLO.md`