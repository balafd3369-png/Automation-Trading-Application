# Agent B — Phase 0.6 Brief (Load test harness & measurement)

**Read first:** `docs/phases/DAY-0.6-AGENT-A-BRIEF.md`, `docs/PRODUCTION-SLO.md`, `docs/day4/WORKER-AND-SIGNALR.md`  
**Verifier:** `docs/day0.6/AGENT-C-CHECKLIST.md`

Agent B ships **scripts + evidence capture only** — no architecture changes unless a test harness bug blocks measurement.

---

## Priority 1 — Chart API SLO validation

### Preconditions

```powershell
.\scripts\platform-infra.ps1
.\stop-app.ps1
cd backend
dotnet build
dotnet run
# Separate shell: enable Platform worker per WORKER-AND-SIGNALR.md
```

- `Chart:DataPlane=Platform`
- Worker running (or `Chart:PlatformWorkerDemoTicks=true` for closed-market synthetic ticks)
- Warm Redis: one GET per symbol **before** k6 (see warm-up below)

### Measure

| Case | How |
|------|-----|
| **Cold cache** | `nocache=1` or new depth/interval; single timed GET |
| **Warm cache** | 10× GET same URL; percentiles via `scripts/perf-baseline.ps1` |
| **Redis hit ratio** | Scrape `/metrics` → `redis_hit_rate` |
| **Concurrent users** | k6 VU ladder (Priority 2) |

### Targets (record; gate on bold rows)

| Metric | Target |
|--------|--------|
| Warm **p95** | **< 1 s** |
| Warm **p99** | **< 2 s** |
| `redis_hit_rate` | **> 0.90** |
| `http_req_failed` | **< 0.01** |
| SignalR disconnect rate | **< 0.005** |

### Cold / warm one-liners (PowerShell)

```powershell
# Cold — Timescale or first Redis fill
curl.exe -s -w "time_total=%{time_total}\n" -D - "http://127.0.0.1:45211/api/board/chart/NIFTY?interval=5minute&depth=full&nocache=1" -o NUL

# Warm ladder
.\scripts\perf-baseline.ps1 -Symbol NIFTY -Iterations 20
.\scripts\perf-baseline.ps1 -Symbol BANKNIFTY -Iterations 20
.\scripts\perf-baseline.ps1 -Symbol FINNIFTY -Iterations 20
```

---

## Priority 2 — Load test harness (k6)

### Scripts (repo)

| File | Purpose |
|------|---------|
| `tests/perf/chart-load.js` | Single symbol, constant VUs (Phase 0.5 compatible) |
| `tests/perf/chart-load-scenarios.js` | **Phase 0.6** — rotates 3 symbols; configurable VUs |
| `scripts/run-phase06-k6.ps1` | Runs **10 → 50 → 100 → 250 → 500** VUs; writes summaries under `docs/phase0.6/k6/` |

### Install

```powershell
winget install GrafanaLabs.k6
# New shell required after install
```

### Warm-up (mandatory before each scenario tier)

```powershell
$base = "http://127.0.0.1:45211"
foreach ($s in "NIFTY","BANKNIFTY","FINNIFTY") {
  curl.exe -s "$base/api/board/chart/$s?interval=5minute&depth=full" | Out-Null
}
Start-Sleep -Seconds 2
```

### Run full matrix

```powershell
.\scripts\run-phase06-k6.ps1
# Or single step:
k6 run -e BASE_URL=http://127.0.0.1:45211 -e VUS=100 -e DURATION=60s tests/perf/chart-load-scenarios.js
```

### Record per run

| Field | Source |
|-------|--------|
| p50, p95, p99 | k6 `chart_load_ms` |
| Throughput | `http_reqs` rate |
| Error % | `http_req_failed` rate |
| Iterations | k6 summary |

Paste into `docs/PERFORMANCE-BASELINE-PHASE0.5.md` § **Phase 0.6**.

### SLO checklist (k6)

- [ ] 10 VUs × 30s — baseline noise floor  
- [ ] 50 VUs — no error spike  
- [ ] **100 VUs** — **p95 < 1000 ms** (PASS gate)  
- [ ] 250 VUs — document degradation (not blocking unless errors > 1%)  
- [ ] 500 VUs — document ceiling (inform capacity planning)  
- [ ] Each tier: NIFTY, BANKNIFTY, FINNIFTY covered (matrix script rotates per iteration)

---

## Priority 3 — Redis validation

### Container name

Compose project may vary; resolve dynamically:

```powershell
$redis = docker ps --filter "ancestor=redis:7-alpine" --format "{{.Names}}" | Select-Object -First 1
```

Or typical: `automation-trading-application-redis-1`

### Commands

```powershell
docker exec $redis redis-cli INFO memory
docker exec $redis redis-cli INFO stats
docker exec $redis redis-cli DBSIZE
docker exec $redis redis-cli KEYS "chart:*" | Select-Object -First 20
```

### Focus fields

| Field | Healthy signal |
|-------|----------------|
| `used_memory` | Stable after preload; note human bytes |
| `evicted_keys` | **0** or flat during test |
| `keyspace_hits` / `keyspace_misses` | Hits dominate; aligns with `redis_hit_rate` |
| Key pattern | `chart:NIFTY:5minute:full` etc. (Day 3 format) |

### Automated snapshot

```powershell
.\scripts\phase06-redis-snapshot.ps1
```

Output: `docs/phase0.6/redis-snapshot.txt` (+ parsed JSON in `collect-phase06-evidence.ps1`).

---

## Priority 4 — SignalR fan-out

**Hub:** `ws://127.0.0.1:45211/hubs/chart`  
**Methods:** `Subscribe(symbol, interval)`  
**Event:** `CandleUpdated`

### Client counts to test

| Clients | Tool |
|---------|------|
| 1 | Browser devtools or `tests/perf/signalr-fanout.mjs` |
| 10 | Fan-out script `-Clients 10` |
| 50 | Fan-out script |
| 100 | Fan-out script (watch API CPU) |

### Track

| Metric | Source |
|--------|--------|
| `signalr_connections` | `/metrics` gauge |
| CPU | Task Manager / `Get-Process dotnet` |
| Message latency | Time from worker tick to client `CandleUpdated` (manual or logged) |
| Disconnect rate | failed connections / total |

### Fan-out script

```powershell
cd tests\perf
npm install @microsoft/signalr --no-save
node signalr-fanout.mjs -BaseUrl http://127.0.0.1:45211 -Clients 10 -Symbol NIFTY -DurationSec 120
```

**Note:** Day 3 **OutputCache** does not apply to SignalR; chart HTTP load and hub load are independent stress paths.

---

## Priority 5 — Timescale throughput

### Connection

- Host: `127.0.0.1:5433`, DB: `charts`, user: `platform`, password: `platform`

### SQL (baseline + after 30m worker)

```sql
SELECT COUNT(*) AS total_rows FROM candles;

SELECT symbol, interval, COUNT(*) AS rows
FROM candles
GROUP BY symbol, interval
ORDER BY symbol, interval;

-- Simple read latency (run via psql or script)
EXPLAIN ANALYZE
SELECT * FROM candles
WHERE symbol = 'NIFTY' AND interval = '5minute'
ORDER BY bar_time DESC
LIMIT 500;
```

### Track over time

| Metric | How |
|--------|-----|
| writes/sec | Δ`COUNT(*)` / Δtime while worker runs |
| Table size | `pg_total_relation_size('candles')` |
| Query latency | `EXPLAIN ANALYZE` ms |

```powershell
.\scripts\phase06-timescale-snapshot.ps1
```

---

## Aggregate evidence script

```powershell
.\scripts\collect-phase06-evidence.ps1 -BaseUrl http://127.0.0.1:45211
```

Writes `docs/phase0.6/phase06-evidence.json` (metrics scrape, warm percentiles, Redis/Timescale snapshots).

---

## Symbol expansion (planning only — no implementation)

After **PASS**:

1. **First:** `MIDCPNIFTY` — worker feed + Redis preload + k6 row in baseline  
2. **Second:** Nifty 50 liquid names (batch of 10, then 50) — same measurement loop

Do **not** add symbols in Agent B's 0.6 diff unless Analyst opens expansion phase.

---

## Acceptance criteria (Agent C uses)

All required for **PASS**:

1. Platform infra up; worker + Redis preload verified (Day 4 subset)  
2. Warm k6 @ **100 VUs**: **p95 < 1s** for combined symbol script (or worst symbol documented < 1s)  
3. `redis_hit_rate` **> 90%** during warm load window  
4. k6 `http_req_failed` **< 1%** at 100 VUs  
5. SignalR: **10 clients** stable; `signalr_connections` matches; no crash  
6. Timescale: `COUNT(*)` increases with worker; read query < 500 ms p95 on sample  
7. `docs/PERFORMANCE-BASELINE-PHASE0.5.md` Phase 0.6 section filled  
8. `PHASE-EXECUTION-LOG.md` sign-off block appended  

---

## Ordered tasks for Agent B (max 8)

1. Run Day 4 smoke subset (Platform on, keys present)  
2. Commit `chart-load-scenarios.js` + `run-phase06-k6.ps1` if not present  
3. Commit `collect-phase06-evidence.ps1`, redis/timescale snapshots, `signalr-fanout.mjs`  
4. Warm caches; run k6 matrix; save outputs to `docs/phase0.6/k6/`  
5. Run Redis + Timescale snapshots before/after load  
6. Run SignalR fan-out @ 10 clients minimum  
7. Hand off numbers + file paths to Agent C  
8. **Do not** mark phase PASS