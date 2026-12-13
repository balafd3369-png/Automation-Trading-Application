# Agent B — Phase 1A: MIDCPNIFTY Implementation Brief

**Read:** `PHASE-1A-MIDCPNIFTY-AGENT-A-BRIEF.md`, `day4/WORKER-AND-SIGNALR.md`, `day0.6/CHART-UI-BLANK-ROOT-CAUSE.md`  
**Verifier:** `docs/phase1a/AGENT-C-CHECKLIST.md`

**Rule:** Copy the **NIFTY pattern** — minimal diff, no refactors.

---

## Task 1 — Feed mapping (`IndexUniverse`)

- Add `MIDCPNIFTY` to `IndexNames`.
- `DefaultInstrumentToken("MIDCPNIFTY")` → verified m.Stock token.
- `NseInstrumentTokens[token] = "MIDCPNIFTY"`.
- `QuoteKeys["MIDCPNIFTY"]` → NSE quote alias (e.g. `NSE:NIFTY MID SELECT` or broker-documented key).
- `TryResolveBoardByInstrumentToken` must resolve ticks to `MIDCPNIFTY`.

**Verify token:** One WS subscribe message or existing m.Stock index table — record in `docs/phase1a/MIDCPNIFTY-FEED.md`.

---

## Task 2 — Worker + pipeline

**`PlatformCandlePipeline.cs`**

```csharp
// Extend PlatformSymbols: add "MIDCPNIFTY"
// Extend DemoLastBySymbol: realistic midcap level (~12k–14k — match board if present)
```

**`MarketDataWorker.cs`**

```csharp
// PlatformIndexTokens: add MIDCPNIFTY token alongside 26000, 26009, 26037
```

No change to aggregation, Redis key format, or SignalR event shape.

---

## Task 3 — Seed / board (dev only)

- `PlatformChartSeedDefaults` — optional fourth symbol (9 rows: 3 intervals).
- `SeedStore` or bundled board — MIDCPNIFTY row if users need LTP on board without live feed.

Skip if worker demo ticks populate within 30s on fresh DB.

---

## Task 4 — Chart API

No controller change expected — `RedisTimescaleChartHistoryProvider` is symbol-agnostic.

**Verify:**

```powershell
Invoke-RestMethod 'http://127.0.0.1:45211/api/board/chart/MIDCPNIFTY?interval=5minute&depth=full'
```

---

## Task 5 — UI (minimal)

Add `MIDCPNIFTY` to **at least**:

| File | Constant |
|------|----------|
| `app-navigation.util.ts` | `MARKET_INDEX_SYMBOLS` |
| `app.component.ts` | `indexTabs` (after FINNIFTY or per product order) |
| `trading-ui.util.ts` | `INDEX_NAMES` |
| `app.component.scss` | `.tab-index-MIDCPNIFTY` accent (optional) |
| `symbol-search.util.ts` | alias keys `midcp`, `midcpnifty` |

**Do not** update every strategy/universe string unless required for chart route — scope = **chart tab + hash route** `/market/index/MIDCPNIFTY`.

---

## Task 6 — Golden integration test

Add **one** test in `TradeWithBeast.Tests`:

- Pattern: extend `TimescaleCandleStoreUpsertIntegrationTests` or new `MidcpNiftyPlatformChartTests.cs`.
- Assert: upsert + read returns `MIDCPNIFTY` / `5minute` row; or HTTP chart returns Platform + bars when Platform plane on.

---

## Task 7 — k6 smoke

```powershell
$env:Path = "C:\Program Files\k6;" + $env:Path
k6 run -e BASE_URL=http://127.0.0.1:45211 -e SYMBOL=MIDCPNIFTY -e VUS=10 tests/perf/chart-load.js
```

Append one line to `docs/PERFORMANCE-BASELINE-PHASE0.5.md` or new `docs/phase1a/k6-midcpnifty.txt`.

---

## Task 8 — Redis verification

```powershell
docker exec automation-trading-application-redis-1 redis-cli KEYS "chart:MIDCPNIFTY:*"
```

Expect 9+ keys (3 intervals × 3 depths) after worker preload.

---

## Ordered checklist (max 8)

1. Token + `IndexUniverse`  
2. `PlatformSymbols` + worker tokens + demo price  
3. Run worker; confirm Timescale `GROUP BY` includes MIDCPNIFTY  
4. Redis keys  
5. Frontend tab + route  
6. Golden test  
7. k6 smoke  
8. Hand off to Agent C

---

## Out of scope reminders

- No Nifty 50 loop  
- No `IInstrumentCatalog` JSON file unless already stubbed — arrays OK for 1A  
- No performance ladder re-run