# Agent A — Phase 1B: Nifty 50 Pilot (10 equities)

**Branch:** `feature/market-data-platform`  
**Prerequisite:** Phase 1A.1 **PASS**, Phase 1A MIDCPNIFTY **PASS** (`docs/PHASE-EXECUTION-LOG.md`)  
**Process:** Agent A → Agent B → Agent C (same as 1A / 1A.1)

**Goal:** Extend the **validated** Platform history pipeline from **four NSE indices** to a **controlled pilot** of **10 Nifty 50 constituents** — mirror 1A.1 backfill → Timescale → Redis → API → UI. **No architecture change.**

**తెలుగు:** ఇప్పుడు మూడు ఇంటర్వల్స్‌లో హిస్టారికల్ డేటా — 10 స్టాక్‌లకు అదే పైప్‌లైన్.

---

## Pilot batch 1 (10 symbols)

Do **not** backfill all 50 in this phase.

| Symbol | Sector (representative) |
|--------|-------------------------|
| RELIANCE | Energy |
| TCS | IT |
| INFY | IT |
| HDFCBANK | Banking |
| ICICIBANK | Banking |
| SBIN | Banking |
| ITC | FMCG |
| LT | Industrials |
| BHARTIARTL | Telecom |
| KOTAKBANK | Banking |

Constants for scripts/tests:

```text
PHASE_1B_PILOT_SYMBOLS = RELIANCE,TCS,INFY,HDFCBANK,ICICIBANK,SBIN,ITC,LT,BHARTIARTL,KOTAKBANK
PHASE_1B_INTERVALS = minute,5minute,15minute
PHASE_1B_LOOKBACK_DAYS = 30
```

---

## Objective

```text
m.Stock historical (NSE EQ instrument token)
  → PlatformHistoryBackfillService (per symbol × interval)
  → Timescale upsert (source=mstock-historical)
  → Redis warm chart:{SYMBOL}:{minute|5minute|15minute}:full
  → GET /api/board/chart/{SYMBOL}?interval=… (Chart:DataPlane=Platform)
  → UI chart from board/search (platformFaithful)
```

**Read path rule (unchanged):** Platform API reads **Redis → Timescale only** — no broker calls on chart GET.

---

## Scope — In

| # | Area | Deliverable |
|---|------|-------------|
| 1 | **Instrument tokens** | Resolve **NSE EQ** `instrument_token` per pilot symbol for m.Stock historical API (today `IndexUniverse.DefaultInstrumentToken` is **index-only** → returns 0 for equities) |
| 2 | **Historical backfill** | Pilot × 3 intervals via existing `scripts/backfill-platform-history.ps1` (or batch wrapper); clear synthetic per symbol+interval |
| 3 | **Redis** | `chart:{SYMBOL}:{minute\|5minute\|15minute}:full` for each pilot |
| 4 | **Chart API** | `chartSource: Platform`, non-empty `candles` for each pilot × interval |
| 5 | **UI** | Open chart from board/search; 1m/5m/15m paint; SMA/EMA; no drop-all `[INTRADAY-BAR-REJECT]` on Platform payloads |
| 6 | **Tests** | At least one integration test (token resolve and/or chart read for one pilot symbol) |
| 7 | **Regression** | NIFTY, BANKNIFTY, FINNIFTY, MIDCPNIFTY — still Platform + historical on 1m/5m/15m |
| 8 | **Docs** | `docs/phase1b/BACKFILL-PILOT-RUNBOOK.md` (tokens + loop commands); optional `docs/phase1b/{SYMBOL}-TOKEN.md` one-liners |

### Live worker (optional for 1B pilot)

Weekend/history gate does **not** require live WS for equities. If live session coverage is desired in the same PR:

- Extend `PlatformCandlePipeline.PlatformSymbols` + worker routing for pilot list only (mirror MIDCPNIFTY).
- **Minimum PASS for 1B:** historical path above; worker may be Phase 1B.1 follow-up.

---

## Scope — Out

| Item | Track |
|------|--------|
| Remaining 40 Nifty 50 names | Phase 1B batch 2+ |
| SENSEX / BANKEX | `PHASE-1A.2-BSE-PLATFORM-HISTORY.md` |
| `60minute`, `day` on Platform | Backlog (Legacy may still serve Daily in UI) |
| FnO universe | Later |
| Redis key format / Timescale schema change | Frozen |
| Dhan on Platform **read** path | Forbidden |
| Full Nifty 50 worker subscribe | After pilot PASS |

---

## Known gap (Builder must close)

```text
PlatformHistoryBackfillService → IndexUniverse.DefaultInstrumentToken(symbol)
```

Returns **0** for all equities today → backfill fails with “Unknown symbol or instrument token.”

**Acceptable fixes (pick one, document in runbook):**

1. **Dictionary** — extend `IndexUniverse` (or `EquityInstrumentTokens`) with pilot tokens from m.Stock instrument master / one-time probe.
2. **Lookup service** — resolve `NSE:{symbol}-EQ` via existing m.Stock search/instruments API at backfill start.
3. **Board snapshot** — read `InstrumentToken` from ensured symbol row when user has run `POST /api/board/symbols/{name}/ensure`.

Agent A does **not** mandate implementation; Agent B must ship **one** approach and record tokens.

---

## Success criteria (Agent C — all required)

### Per pilot symbol × `minute`, `5minute`, `15minute`

1. **Timescale:** `source = mstock-historical`, count **> 0** (no `seed` / `demo-worker` dominant for that interval after backfill).
2. **Redis:** keys exist for all three intervals (`full` depth minimum).
3. **API:**
   ```json
   { "name": "RELIANCE", "chartSource": "Platform", "candles": [ "... non-empty ..." ] }
   ```
4. **UI:** Chart renders; indicators render; no chart-load fatal errors on Platform source.

### Regression (four indices)

- `GET …/chart/NIFTY|BANKNIFTY|FINNIFTY|MIDCPNIFTY` — `chartSource: Platform`, non-empty on 1m/5m/15m.

### Optional smoke

- k6 `SYMBOL=RELIANCE` VUS=10 — `http_req_failed` = 0 (reuse `tests/perf/chart-load.js`).

---

## Touchpoints (reference — no new patterns)

| Area | Notes |
|------|--------|
| `PlatformHistoryBackfillService` | EQ token resolution hook |
| `IndexUniverse` | Quote keys already include `NSE:{equity}-EQ`; tokens likely new map |
| `scripts/backfill-platform-history.ps1` | Unchanged CLI; add `scripts/backfill-phase1b-pilot.ps1` loop wrapper (B) |
| `docs/phase1a.1/BACKFILL-RUNBOOK.md` | Chunk sizes: minute=1d, 5m=8d, 15m=20d |
| `RedisTimescaleChartHistoryProvider` | Symbol-agnostic |
| Frontend | Stocks already searchable; verify `platformFaithful` for EQ charts |

---

## Rollback

| Level | Action |
|-------|--------|
| Config | `Chart:DataPlane=Legacy` |
| Data | Extra Timescale rows harmless; delete pilot rows by symbol if needed |
| Code | Revert token map / batch script only |

---

## Acceptance checklist (Agent C)

See `docs/phase1b/AGENT-C-CHECKLIST.md`.

---

## Handoff to Agent B

Execute **`docs/phases/PHASE-1B-NIFTY50-AGENT-B-BRIEF.md`**.

1. Implement EQ instrument token resolution for backfill  
2. Document tokens + run `backfill-phase1b-pilot.ps1` (10 × 3 intervals)  
3. Verify Redis keys + API matrix  
4. UI spot-check 2–3 names; regression four indices  
5. Tests + runbook  
6. Hand off to Agent C — **do not** mark PASS  

---

## Sign-off template

```text
PHASE: 1B NIFTY 50 PILOT (10)

Build Status: PASS / FAIL

Evidence:
- Timescale source breakdown (10 symbols × 3 intervals)
- Redis KEYS chart:RELIANCE:* (sample) + pilot matrix
- API samples per sector (bank + IT + energy)
- UI screenshots (optional)
- dotnet test (pilot filter)

Regression:
- Four indices unchanged

Decision: PASS -> Phase 1B batch 2 (next 10 names) or worker expansion | FAIL -> Agent B
```