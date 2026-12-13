# Phase 1A.2 — BSE platform historical coverage (backlog)

**Status:** Backlog — **does not block** Phase 1A.1 or Phase 1A MIDCPNIFTY sign-off.

## Problem

**SENSEX** (BSE) shows live LTP on the board but **no Platform chart candles** on weekends because:

- Phase 1A.1 Task 1 backfill is **m.Stock / NSE indices** only (NIFTY, BANKNIFTY, FINNIFTY, MIDCPNIFTY).
- No `mstock-historical` (or equivalent) rows exist in Timescale for `SENSEX` × intraday intervals.

## Scope (when opened)

| Item | Notes |
|------|--------|
| History provider | BSE instrument mapping (`IndexUniverse` already routes SENSEX → BSE) |
| Ingest | m.Stock BSE historical and/or **Dhan-historical** fallback (per 1A.1 strategy) |
| Backfill CLI / script | Extend `backfill-platform-history` or dedicated BSE runbook |
| Redis warm | Same `RedisChartSeriesCache` keys as NSE indices |
| UI | Blank chart → multi-session 5m (parity with NIFTY) |

## Out of scope for 1A.2 draft

- Nifty 50 equity expansion (Phase 1B)
- Changing chart read path (still Redis → Timescale → API)
- **Platform `60minute` + `day`** for NSE indices (separate backlog — not BSE; extend 1A.1 backfill or Legacy fallback)

## Prerequisite

- Phase 1A.1 **PASS** (NSE index weekend history) — **met 2026-11-22**
- Valid broker session for BSE historical API (m.Stock token and/or Dhan)

## Acceptance (draft)

```text
On Saturday/Sunday, SENSEX 5m Chart:DataPlane=Platform shows last BSE cash session
with chartSource=Platform and candles NOT empty; source=mstock-historical and/or dhan-historical.
```

## References

- `docs/phases/PHASE-1A.1-PLATFORM-HISTORY-STRATEGY.md` (dual ingest decision)
- `docs/phase1a.1/BACKFILL-RUNBOOK.md`
- `backend/Broker/IndexUniverse.cs` (SENSEX / BSE)