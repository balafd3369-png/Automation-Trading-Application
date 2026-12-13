# Agent B — Phase 1B: Nifty 50 Pilot Implementation Brief

**Read:** `PHASE-1B-NIFTY50-AGENT-A-BRIEF.md`, `docs/phase1a.1/BACKFILL-RUNBOOK.md`  
**Verifier:** `docs/phase1b/AGENT-C-CHECKLIST.md`

**Rule:** Reuse 1A.1 backfill + warm path — **minimal diff**, no refactors.

---

## Task 1 — EQ instrument token resolution

- Implement lookup used by `PlatformHistoryBackfillService` when `DefaultInstrumentToken(symbol) == 0` and symbol is in pilot set (or all `IndexUniverse.Equities`).
- Record tokens in `docs/phase1b/PILOT-EQ-TOKENS.md` (table: symbol, token, verified date, source API).

**Verify:** `dotnet run -- --backfill-platform-history --symbol RELIANCE --interval 5minute --days 30` succeeds (mstock-historical > 0).

---

## Task 2 — Batch backfill script

Add `scripts/backfill-phase1b-pilot.ps1`:

- Loops `PHASE_1B_PILOT_SYMBOLS` × `minute`, `5minute`, `15minute`
- Calls existing `backfill-platform-history.ps1`
- Fails fast on first error; prints summary table

Operator doc: `docs/phase1b/BACKFILL-PILOT-RUNBOOK.md` (m.Stock session, stop-app if DLL locked, expect ~30× API calls for minute).

---

## Task 3 — Redis / API verify (local)

After batch:

```powershell
docker exec automation-trading-application-redis-1 redis-cli KEYS "chart:RELIANCE:*"
Invoke-RestMethod 'http://127.0.0.1:45211/api/board/chart/RELIANCE?interval=5minute&depth=full' | Select name, chartSource, @{n='bars';e={$_.candles.Count}}
```

Repeat spot-check: HDFCBANK, TCS.

---

## Task 4 — UI

- Open `/#/market` or stock route for RELIANCE, HDFCBANK — 5m and 15m.
- Confirm no mass `[INTRADAY-BAR-REJECT]` in console for Platform charts.

No mandatory new tabs (unlike indices); search/board path is enough for pilot.

---

## Task 5 — Tests

- Extend or add `Phase1bPilotTokenTests` / backfill smoke test for one symbol.
- Regression: existing `MidcpNifty` / platform tests still green.

---

## Task 6 — Optional (same PR if small)

- `PlatformCandlePipeline.PlatformSymbols` — **do not** add all 10 unless live worker scope approved; historical-only pilot is valid for PASS.

---

## Out of scope

- SENSEX, 60minute, day Platform backfill  
- Remaining 40 Nifty 50 names  
- k6 full ladder (optional 10 VU smoke documented in PR)  

---

## Handoff

Agent C runs `docs/phase1b/AGENT-C-CHECKLIST.md`. Do **not** update `PHASE-EXECUTION-LOG.md` to PASS.