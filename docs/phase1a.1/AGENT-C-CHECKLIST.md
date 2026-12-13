# Agent C — Phase 1A.1 (Platform historical data) verification

**Scope:** `docs/phases/PHASE-1A.1-PLATFORM-HISTORY-STRATEGY.md` (APPROVED 2026-11-22)  
**Builder brief:** `docs/phases/PHASE-1A.1-AGENT-B-BRIEF.md`  
**Blocks:** Phase **1A** MIDCPNIFTY sign-off until **PASS** here.

---

## Gate question (one sentence)

```text
On Saturday or Sunday (NSE cash closed), does NIFTY 5m on Chart:DataPlane=Platform
show the last real market session — not new synthetic demo-worker or unfiltered seed bars?
```

**Expected:** **YES** under production-style config (`PlatformWorkerDemoTicks=false` + synthetic excluded from reads).

---

## 1. Infra & config (production-style)

```powershell
.\scripts\platform-infra.ps1
```

- [ ] Timescale + Redis up
- [ ] Backfill run completed per `docs/phase1a.1/BACKFILL-RUNBOOK.md` for NIFTY/BANKNIFTY/FINNIFTY × 3 intervals
- [ ] API started with **`Chart:PlatformWorkerDemoTicks=false`** (Production overlay or explicit env)
- [ ] `Chart:DataPlane=Platform`
- [ ] `Chart:PlatformExcludeSyntheticSources=true` if implemented (or equivalent Production read filter)

---

## 2. Timescale provenance (NIFTY 5m)

```powershell
docker exec automation-trading-application-timescaledb-1 psql -U platform -d charts -c \
  "SELECT source, COUNT(*) FROM candles WHERE symbol='NIFTY' AND interval='5minute' GROUP BY source ORDER BY 2 DESC;"
```

- [ ] `mstock-historical` and/or `dhan-historical` **> 0**
- [ ] After 10+ min API idle (weekend): **no increase** in `demo-worker` count
- [ ] Chart API response bars **not** dominated by flat demo anchors (~25000) unless dev-only test explicitly enabled

---

## 3. Chart API — weekend / closed market

```powershell
$r = Invoke-RestMethod 'http://127.0.0.1:45211/api/board/chart/NIFTY?interval=5minute&depth=full'
```

- [ ] `chartSource` = **Platform**
- [ ] `candles.Count` **> 0**
- [ ] Latest bars align with **last traded cash session** (Friday close window — manual spot-check vs broker chart or Dhan Legacy comparison)
- [ ] No new forming bar from demo-worker after wait period (compare last bar time to session calendar)

Optional parity (reference only):

```powershell
# Legacy comparison — not a FAIL if Platform differs slightly; log for analyst
$env:Chart__DataPlane='Legacy'
# restart API, same endpoint, compare last session tail
```

---

## 4. Production gate — synthetic exclusion

- [ ] With prod-style config, API candles **exclude** `seed` / `demo-worker` sources (spot-check via SQL: latest bar_time in API should match non-synthetic source in DB)
- [ ] `PlatformChartSeedRunner` cannot poison Production store without explicit dev flag (per B brief)

---

## 5. Development — DEMO DATA badge

Restart with **Development** profile (`PlatformWorkerDemoTicks=true` if synthetic present in response):

- [ ] UI shows **DEMO DATA** badge when chart includes synthetic sources
- [ ] Badge **absent** when only historical/worker sources (after backfill, demo off)

---

## 6. Regression

- [ ] Phase 0.6 warm chart load smoke: NIFTY p95 still &lt; 1s @ 10 VU (optional quick k6)
- [ ] `dotnet test` — backfill / chart filter tests green
- [ ] Frontend `chart-ui.util.spec.ts` still green

---

## 7. Sign-off (log only)

Copy to `docs/PHASE-EXECUTION-LOG.md`:

```text
PHASE: 1A.1 PLATFORM HISTORICAL DATA

Build Status: PASS | FAIL

Weekend NIFTY gate: last real session only — YES | NO

Evidence:
- Timescale source breakdown (NIFTY 5m)
- API bar count + last bar IST time
- demo-worker quiescent under prod config
- UI badge (dev synthetic case)
- BACKFILL-RUNBOOK run id / date

Regression: NIFTY/BANKNIFTY/FINNIFTY Platform charts non-empty

Decision: PASS -> Resume Phase 1A MIDCPNIFTY Agent C | FAIL -> Agent B
```

**Do not** resume MIDCPNIFTY verification unless **Weekend NIFTY gate = YES** and **PASS**.