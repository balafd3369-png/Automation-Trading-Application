# Agent B — Phase 1C.1: Platform Chart Coverage (all board equities)

**Prerequisite:** Phase **1C** PASS — quotes + zones on full `IndexUniverse.Equities`  
**Goal:** Every rail-qualified equity has **minute / 5minute / 15minute** history on Platform (same path as pilot).  
**Rule:** Reuse Phase **1B** backfill — **no** chart component, UI, or strategy changes.

---

## Problem

| Layer | Pilot (10 EQ) | Full board (65 EQ) |
|-------|----------------|---------------------|
| Quotes + zones (1C) | ✅ | ✅ |
| Timescale + Redis charts (1B) | ✅ | ❌ |

Rails show **APOLLOHOSP**, **MARUTI**, etc. with price, zones, and mark — but **Platform chart API** returns empty / miss because **no `candles` rows**.

**Architecture (unchanged):**

```text
m.Stock historical → Timescale → Redis → GET /api/board/chart/{sym}
→ TradingView (Chart:DataPlane=Platform)
```

---

## Proof (2026-11-22)

```sql
SELECT interval, COUNT(*) FROM candles WHERE symbol='APOLLOHOSP' GROUP BY interval;
-- (0 rows)

SELECT interval, COUNT(*) FROM candles WHERE symbol='RELIANCE' GROUP BY interval;
-- minute   ~7475
-- 5minute  ~1514
-- 15minute ~505
```

---

## Task 1 — Batch backfill script

Add `scripts/backfill-phase1c-equities.ps1`:

- Symbol set: **`IndexUniverse.Equities`** (65 names, same as board)
- Intervals: `minute`, `5minute`, `15minute`
- Days: **30** (default, match pilot)
- Switch **`-SkipPilot`**: skip 10 names already backfilled in Phase 1B (idempotent re-run)
- Calls existing `scripts/backfill-platform-history.ps1` per symbol×interval
- Fail fast on first error; emit log under `docs/phase1c.1/`

Operator doc: `docs/phase1c.1/BACKFILL-FULL-BOARD-RUNBOOK.md`

**Scale:** 65 × 3 = **195** jobs (pilot skip → **55 × 3 = 165** net new). Expect **multi-hour** wall clock; m.Stock session required.

---

## Task 2 — Token coverage

Backfill uses `NseEquityInstrumentTokenResolver` at runtime. Phase 1C registered Dhan scrip ids in-process; backfill CLI uses m.Stock session:

- Ensure `%AppData%\TradeWithBeast\mstock-session.json` valid **or** tokens resolve via quote on first symbol fetch
- Append newly resolved tokens to `docs/phase1c/FULL-EQ-TOKENS.md` (optional table extension)

No code change unless resolver fails on non-pilot names — then extend same resolver path used in 1B.

---

## Task 3 — Redis warm (post-backfill)

After batch completes (app **stopped** if DLL lock, same as pilot):

- Start app with `Chart:DataPlane=Platform`
- Optional: hit charts for spot-check symbols or run existing cache warmer if documented in 1A.1

Verify keys exist, e.g.:

```text
chart:APOLLOHOSP:5minute:full
chart:MARUTI:minute:full
```

---

## Task 4 — Tests / smoke

- Spot-check API:

```powershell
foreach ($n in 'APOLLOHOSP','MARUTI','COALINDIA','EICHERMOT') {
  $c = Invoke-RestMethod "http://127.0.0.1:45211/api/board/chart/$n?interval=5minute&depth=full"
  [PSCustomObject]@{ sym=$n; source=$c.chartSource; bars=$c.candles.Count; b1=$c.b1 }
}
```

- Expect `chartSource=Platform`, `candles.Count` > 0, zones from board merge when `zonesVerified`

---

## Out of scope

- New chart provider or TradingView changes
- `60minute` / `day` Platform rows (1A.1 backlog)
- SENSEX / BSE (1A.2)

---

## Agent C gate

See `docs/phase1c.1/AGENT-C-CHECKLIST.md`

**PASS:**

- SQL: **≥ 55** equities (excl. pilot already done) have rows for all three intervals **or** full 65 if single batch run
- API: sample **≥ 4** non-pilot names return Platform 5m with **bars > 0**
- UI: open rail name → chart loads (Ctrl+F5), zone lines present when verified

---

## Handoff

Agent B runs batch backfill + documents log path. Agent C signs `PHASE-EXECUTION-LOG.md` **1C.1 PASS** only after Timescale + API evidence.