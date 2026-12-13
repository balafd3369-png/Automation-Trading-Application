# Agent A — Phase 1A: MIDCPNIFTY Expansion

**Branch:** `feature/market-data-platform`  
**Prerequisite:** Phase 0.6 **PASS** + UI Platform chart **PASS** (`docs/PHASE-EXECUTION-LOG.md`)  
**Process:** Agent A → Agent B → Agent C (same as Day 1–4 / 0.6)

**Goal:** Extend the **validated** Platform chart stack from **NIFTY / BANKNIFTY / FINNIFTY** to include **MIDCPNIFTY** — one symbol, mirror existing patterns, no architecture change.

**తెలుగు:** ఒకే సింబల్ — MIDCPNIFTY — మిగిలిన మూడు ఇండెక్స్‌ల లాగే వర్కర్ + Redis + API + UI.

---

## Objective

```text
m.Stock WS (MIDCPNIFTY token)
  → MarketDataWorker (subscribe list + demo tick)
  → PlatformCandlePipeline (aggregate 1m / 5m / 15m)
  → Timescale upsert + Redis keys chart:MIDCPNIFTY:*
  → GET /api/board/chart/MIDCPNIFTY (Chart:DataPlane=Platform)
  → UI tab + chart (platformFaithful)
```

---

## Scope — In

| # | Area | Deliverable |
|---|------|-------------|
| 1 | **Feed mapping** | m.Stock instrument token + quote alias for `MIDCPNIFTY` in `IndexUniverse` (and related board resolution) |
| 2 | **Worker subscription** | Add token to `MarketDataWorker` `PlatformIndexTokens`; pipeline `PlatformSymbols` |
| 3 | **Redis preload** | `chart:MIDCPNIFTY:{minute\|5minute\|15minute}:{fast\|mid\|full}` — same format as Day 3 |
| 4 | **Timescale** | Rows for `MIDCPNIFTY` × 3 intervals; idempotent upsert unchanged |
| 5 | **Chart API** | `GET /api/board/chart/MIDCPNIFTY` → `chartSource: Platform`, `candles.length > 0` |
| 6 | **UI** | Index tab + routing + watchlists (minimal set — see B brief) |
| 7 | **Tests** | One **golden-row** integration test (Timescale or chart provider) |
| 8 | **k6 smoke** | Single run `SYMBOL=MIDCPNIFTY` VUS=10 (reuse `chart-load.js`) |

---

## Scope — Out

| Item | Reason |
|------|--------|
| Nifty 50 equities | Phase 1B+ |
| Additional indices / stocks | After 1A PASS |
| Architecture / cache key format | Frozen |
| Refactoring unrelated code | Not in scope |
| Full Phase 0.6 VU ladder re-run | Optional smoke only |
| Dhan chart history on Platform read | Zero tolerance |

---

## Touchpoints (Builder reference — do not invent new patterns)

| File / area | Change |
|-------------|--------|
| `PlatformCandlePipeline.PlatformSymbols` | Add `MIDCPNIFTY`; demo last price map |
| `MarketDataWorker.PlatformIndexTokens` | Add m.Stock token (verify live; document in PR) |
| `IndexUniverse` | `IndexNames`, `DefaultInstrumentToken`, `NseInstrumentTokens`, `QuoteKeys` |
| `PlatformChartSeedDefaults` | Optional seed row for empty-store dev (match 3-index pattern) |
| `SeedStore` / board snapshot | Board row for MIDCPNIFTY if missing (display only) |
| **Frontend** | `app-navigation.util.ts` `MARKET_INDEX_SYMBOLS`, `app.component.ts` `indexTabs`, `trading-ui.util.ts` `INDEX_NAMES`, styles tab class, symbol search aliases |
| `tests/perf/chart-load.js` | Document `SYMBOL=MIDCPNIFTY` in `tests/perf/README.md` |

**Token note:** Confirm **m.Stock NSE index token** for MIDCPNIFTY (NIFTY MIDCAP SELECT) via broker docs or one live WS probe before merge. Document chosen token in `docs/phase1a/MIDCPNIFTY-FEED.md` (one paragraph).

---

## Success criteria (all required for PASS)

1. Redis keys exist:
   - `chart:MIDCPNIFTY:minute:full`
   - `chart:MIDCPNIFTY:5minute:full`
   - `chart:MIDCPNIFTY:15minute:full`
2. API:
   ```json
   { "name": "MIDCPNIFTY", "chartSource": "Platform", "candles": [ "... non-empty ..." ] }
   ```
3. UI: **MIDCPNIFTY** tab → 5m chart paints; no `[INTRADAY-BAR-REJECT]` drop-all for Platform.
4. Worker: `market_ticks_total` / `worker_candle_builds_total` include MIDCPNIFTY activity (or demo ticks documented).
5. Golden integration test **green**.
6. k6 smoke: `http_req_failed` = 0, `chart_load_ms` p95 &lt; 1s @ 10 VU (warm).
7. Regression: NIFTY / BANKNIFTY / FINNIFTY charts still Platform + non-empty.

---

## Rollback plan

| Level | Action |
|-------|--------|
| **Config** | `Chart:DataPlane=Legacy` — unchanged escape hatch |
| **Code** | Revert 1A commit: remove MIDCPNIFTY from arrays only; Redis/Timescale rows harmless |
| **UI** | Remove tab from `indexTabs` — symbol hidden; API 404 acceptable if reverted |

No migration rollback needed for Timescale (extra rows per PK).

---

## Acceptance checklist (Agent C)

See `docs/phase1a/AGENT-C-CHECKLIST.md`.

---

## Handoff to Agent B

Execute **`docs/phases/PHASE-1A-MIDCPNIFTY-AGENT-B-BRIEF.md`** (ordered tasks).

1. Confirm m.Stock token → update `IndexUniverse` + worker token array  
2. Extend `PlatformSymbols` + demo prices  
3. Seed optional + worker warm  
4. Frontend tab + navigation sets  
5. Golden test + k6 smoke  
6. `docs/phase1a/MIDCPNIFTY-FEED.md`  
7. Hand off to Agent C — **do not** mark PASS

---

## Sign-off template

```text
PHASE: 1A MIDCPNIFTY

Build Status: PASS / FAIL

Evidence:
- Redis KEYS chart:MIDCPNIFTY:*
- API JSON chartSource Platform + bar count
- UI screenshot / console candleCount > 0
- k6 smoke summary
- dotnet test (golden)

Regression:
- NIFTY/BANKNIFTY/FINNIFTY unchanged

Decision: PASS -> Phase 1B (Nifty 50 planning only) | FAIL -> Agent B
```