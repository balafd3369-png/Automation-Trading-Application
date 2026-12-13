# Agent C — Phase 0.6 verification checklist

**Gate:** Symbol expansion blocked until **PASS** here + `docs/PHASE-EXECUTION-LOG.md`.  
**Scope:** `docs/phases/DAY-0.6-AGENT-A-BRIEF.md`, `docs/phases/DAY-0.6-AGENT-B-BRIEF.md`

---

## 1. Infra & config (subset of Day 4)

```powershell
.\scripts\platform-infra.ps1
```

- [ ] Redis **6379**, Timescale **5433**
- [ ] API `/metrics` **200**
- [ ] `Chart:DataPlane=Platform`
- [ ] Worker running (live or demo ticks documented)
- [ ] `docker exec … redis-cli KEYS "chart:*"` non-empty

---

## 2. Cold / warm chart API (3 symbols)

```powershell
.\scripts\collect-phase06-evidence.ps1
```

- [ ] Cold latency recorded (`nocache=1`) per symbol
- [ ] Warm p50/p95/p99 recorded (≥10 samples)
- [ ] Response headers when applicable: `X-Chart-Source`, `X-Chart-Data-Age`

---

## 3. k6 load matrix

```powershell
.\scripts\run-phase06-k6.ps1
```

Record in `docs/PERFORMANCE-BASELINE-PHASE0.5.md` § Phase 0.6:

| VUs | NIFTY/BANKNIFTY/FINNIFTY | p95 | p99 | err% | throughput |
|-----|---------------------------|-----|-----|------|------------|
| 10 | | | | | |
| 50 | | | | | |
| **100** | | | | | **GATE** |
| 250 | | | | | |
| 500 | | | | | |

- [ ] **100 VUs:** `chart_load_ms` **p95 < 1000 ms**
- [ ] **100 VUs:** **p99 < 2000 ms**
- [ ] **100 VUs:** `http_req_failed` **< 0.01**

---

## 4. Redis SLO

```powershell
.\scripts\phase06-redis-snapshot.ps1
```

- [ ] `used_memory` captured
- [ ] `evicted_keys` not climbing during test
- [ ] Hit ratio: `keyspace_hits / (hits+misses)` **> 0.90** OR `/metrics` `redis_hit_rate` **> 0.90**

---

## 5. SignalR fan-out

```powershell
cd tests\perf
npm install @microsoft/signalr --no-save
node signalr-fanout.mjs -BaseUrl http://127.0.0.1:45211 -Clients 10 -Symbol NIFTY -DurationSec 60
```

- [ ] `signalr_connections` ≥ client count during run
- [ ] Disconnect / failure rate **< 0.5%**
- [ ] Optional: repeat @ 50 / 100 — document CPU

---

## 6. Timescale throughput

```powershell
.\scripts\phase06-timescale-snapshot.ps1
```

- [ ] `SELECT COUNT(*) FROM candles` recorded (before + after worker window)
- [ ] Group-by symbol/interval rows present for NIFTY, BANKNIFTY, FINNIFTY
- [ ] Sample `EXPLAIN ANALYZE` read **< 500 ms** (document if over)

---

## 7. Regression guards

- [ ] `Chart:DataPlane=Legacy` rollback still OK (spot check one golden symbol)
- [ ] No broker chart REST on Platform read path (audit logs / headers)
- [ ] `dotnet test` backend — no new failures from harness-only commits

---

## Sign-off

Append to `docs/PHASE-EXECUTION-LOG.md`:

```text
PHASE: 0.6 LOAD & SLO

Build Status: PASS / FAIL

Evidence:
- docs/phase0.6/phase06-evidence.json
- docs/phase0.6/k6/*.txt
- PERFORMANCE-BASELINE-PHASE0.5.md §0.6

SLO @ 100 VUs warm:
- p95: ___ ms
- p99: ___ ms
- redis_hit_rate: ___
- http_req_failed: ___

Decision: PASS -> MIDCPNIFTY expansion brief | FAIL -> Agent B
```