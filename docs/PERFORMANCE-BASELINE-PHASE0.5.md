# Performance baseline — Phase 0.5

**Purpose:** Record **current system** chart load times **before** the market-data platform refactor.  
**Do not edit historical rows** after Day 4; add an **“After refactor”** section instead.

**Environment (fill in):**

| Field | Value |
|-------|--------|
| Date | 2025-11-22 (IST) |
| Machine | Windows dev (local) |
| Backend version / commit | `feature/market-data-platform` (pre-baseline commit; rebuild after `ChartPlatformMetrics`) |
| `Chart:DataPlane` | `Legacy` |
| `Dhan.PreferDhanForDisplay` | true (typical dev) |
| Market open? (Y/N) | N (weekend / closed — empty Dhan candles) |
| Tester | Agent C automated HTTP + documented pre-rebuild probe |

---

## `/metrics` verification

| Check | Result |
|-------|--------|
| `GET http://127.0.0.1:45211/metrics` | **200** (821 bytes Prometheus stub) |
| Pre-rebuild | **404** (old DLL — documented blocker, resolved) |

---

## Automated measurement (k6)

| Run date | SYMBOL | VUs | p50 (ms) | p95 (ms) | p99 (ms) | avg (ms) | errors % | Commit |
|----------|--------|-----|----------|----------|----------|----------|----------|--------|
| 2025-11-22 | — | — | — | — | — | — | — | k6 **not installed**; used `scripts/perf-baseline.ps1` / inline HTTP sampling below |

---

## API chart load — warm (10 samples, `5minute`, `depth=full`)

**Method:** `Invoke-WebRequest` after backend restart; **no optimization** in Phase 0.5.

| Symbol | p50 (ms) | p95 (ms) | p99 (ms) | avg (ms) | errors % | Bar count | Notes |
|--------|----------|----------|----------|----------|----------|-----------|-------|
| NIFTY | 14 | 67 | 67 | 20 | 0 | **0** | `chartSource: Dhan`, ~99 B JSON |
| BANKNIFTY | 18 | 51 | 51 | 18 | 0 | **0** | ~103 B JSON |
| FINNIFTY | 17 | 31 | 31 | 20 | 0 | **0** | ~102 B JSON |

Golden snapshots: `docs/baseline/Golden-Candles/` (1m / 5m / 15m × 3 symbols).

---

## API chart load — cold (record exactly)

| Symbol | Cold (ms) | Cold (s) | Response | Notes |
|--------|-----------|----------|----------|-------|
| NIFTY | **22096** | **22.1** | HTTP 200, **99 bytes**, `candles:[]` | **Pre-rebuild** binary (old process); significant baseline finding |
| NIFTY | 20 | 0.02 | HTTP 200, 99 bytes | First request **post-rebuild** (5m full) — output cache / empty Dhan fast path |
| BANKNIFTY | 77 | 0.08 | HTTP 200, 103 bytes | Post-rebuild first 5m request in capture batch |
| FINNIFTY | 21 | 0.02 | HTTP 200, 102 bytes | Post-rebuild first 5m request in capture batch |

---

## Single-user baseline — UI cold / warm (optional)

| Symbol | Cold (s) UI | Warm (s) UI | Notes |
|--------|-------------|-------------|-------|
| NIFTY | *pending* | *pending* | Defer to manual DevTools or Day 1 if needed |
| BANKNIFTY | *pending* | *pending* | API evidence above is gate for Phase 0.5 |
| FINNIFTY | *pending* | *pending* | |

---

## Key finding (do not fix in 0.5)

Legacy path can return **HTTP 200 with zero candles** and **`last` only** when Dhan history unavailable / rate-limited — proves need for **Platform** worker + store.

---

## After refactor (Day 4 — same table)

| Symbol | Cold (s) | Warm (s) | vs Phase 0.5 warm |
|--------|----------|----------|-------------------|
| NIFTY | | | target warm **&lt;0.8 s** |
| BANKNIFTY | | | |
| FINNIFTY | | | |

**Targets:** warm **&lt;0.8 s**; cold **&lt;2 s** with preload (see `PHASE0-LOCKED-ARCHITECTURE-AND-IMPLEMENTATION.md`).

---

## Load test baseline — Phase 0.6

**Prerequisite:** Day 4 PASS; `Chart:DataPlane=Platform`; worker + Redis preload warm.  
**Runbook:** `docs/phases/DAY-0.6-AGENT-B-BRIEF.md` · **Verifier:** `docs/day0.6/AGENT-C-CHECKLIST.md`

Warm-up before k6:

```powershell
.\scripts\run-phase06-k6.ps1   # includes warm-up; or collect only:
.\scripts\collect-phase06-evidence.ps1
```

### Cold / warm (ms, per symbol)

| Symbol | Cold (`nocache=1`) | Warm p50 | Warm p95 | Warm p99 | X-Chart-Source |
|--------|-------------------|----------|----------|----------|----------------|
| NIFTY | 12 | 9 | 33 | 33 | Platform (JSON) |
| BANKNIFTY | 9 | 9 | 13 | 13 | Platform (JSON) |
| FINNIFTY | 10 | 8 | 9 | 9 | Platform (JSON) |

*Collected 2026-11-22 UTC via `collect-phase06-evidence.ps1` (localhost LAN).*

### k6 matrix — `chart_load_ms` (rotate 3 symbols)

| VUs | Duration | p50 (med) | p95 | p99 (max≈) | http_req_failed | req/s | PASS p95 &lt; 1s? |
|-----|----------|-----------|-----|------------|-----------------|-------|------------------|
| 10 | 30s | 1 | 1 | 4 | 0% | 49.7 | ✅ |
| 50 | 30s | 1 | 2 | 12 | 0% | 248.4 | ✅ |
| **100** | 30s | 1 | **3** | 11 | 0% | 496.0 | **✅ GATE** |
| 250 | 30s | 1 | 3 | 24 | 0.12% | 1238 | ✅ |
| 500 | 30s | 1 | 4 | 40 | 0.35% | 2470 | ✅ |

Artifacts: `docs/phase0.6/k6/*.txt`, `tests/perf/last-chart-load-summary.txt`

### Redis + Timescale + SignalR

| Check | Value | Target |
|-------|-------|--------|
| `redis_hit_rate` (`/metrics`) | **1.00** | **&gt; 0.90** |
| Redis `evicted_keys` | **0** | flat / 0 |
| Redis `used_memory` | **1.38M** | stable |
| SignalR fan-out (1/10/50/100) | **failureRate 0** | disconnect rate **&lt; 0.5%** |
| `candles` total rows | **369** | grows with worker |
| NIFTY 5m read (`EXPLAIN ANALYZE`) | **1.63 ms** exec | &lt; 500 ms (document) |

Snapshots: `docs/phase0.6/redis-snapshot.txt`, `timescale-snapshot.txt`, `phase06-evidence.json`

---

## Sign-off

| Phase | Owner | Date | Pass? |
|-------|-------|------|-------|
| 0.5 single-user | Agent C | 2025-11-22 | **PASS** (HTTP + golden + metrics; k6 N/A; UI rows optional) |
| 0.6 load test | Agent C | 2026-11-22 | **PASS** (k6 10–500 VU; SLO gates met) |