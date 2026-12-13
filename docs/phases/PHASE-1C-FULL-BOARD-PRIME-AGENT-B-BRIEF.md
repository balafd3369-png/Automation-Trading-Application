# Agent B — Phase 1C: Full Board Quote + Zone Prime

**Read:** This brief (scope approved 2026-11-22)  
**Prerequisite:** Phase **1B.1** Sabo zone parity (formula, Platform chart zones, rails wiring) — strategy and pipeline **proven** on pilot symbols  
**Blocks:** Full-board trading workflow parity with legacy app (pressure rails “full board” look)  
**Verifier gate:** `GET /api/board/zone-health` (see § Agent C gate below)

**Rule:** Reuse the **pilot** quote → zone → mark pipeline for **all** `IndexUniverse.Equities`. **No** new Sabo math, rail logic, classifiers, or UI rules.

---

## Problem (investigation closed)

```text
70 symbols on board
  → 13 zonesVerified
  → 57 failed (55 × placeholder-catalog)
  → ~9 rail-eligible equities
```

Legacy app showed **dozens** per rail because **most** names completed the pipeline. This phase expands coverage from **~13** to **65+ equities** — not a redesign.

**Existing pipeline (unchanged):**

```text
Quote (last > 0, not placeholder)
  → Zone verify (daily OHLC)
  → NiftyZoneFormula.Mark
  → refreshRailLists + symbolBoardPriceReady
```

---

## Goal

Make every name in `IndexUniverse.Equities` (65) behave like the pilot set:

`RELIANCE`, `TCS`, `INFY`, `HDFCBANK`, `ICICIBANK`, `ITC`, `LT`, `BHARTIARTL`, `KOTAKBANK`, `SBIN`

---

## Expected outcome

| Metric | Current (typical off-session) | Target |
|--------|------------------------------|--------|
| `verifiedCount` | 13 | **60–70** |
| `failedCount` | 57 | **≈ 0–5** |
| Placeholder equities | 55 | **0** |
| BUYING rail (equities) | ~2 | **~12–20** |
| SELLING rail | ~3 | **~18–25** |
| RANGE rail | ~4 | **~15–22** |

Rail counts are **session/market-dependent**; targets are order-of-magnitude vs old screenshots.

---

## Out of scope

- New `NiftyZoneFormula` or mark rules  
- New pressure-rail filters or UI classifiers  
- Platform history backfill for all 65 (optional follow-up; reuse `scripts/backfill-phase1b-pilot.ps1` pattern)  
- Phase **1A.2** SENSEX / BSE Platform history  
- Remaining Nifty-50 names **outside** `IndexUniverse.Equities` board union  

---

## Task 1 (P0) — Full token coverage

**Symptom:** 55 equities have `instrumentToken = 0`; only `RegisterPhase1bPilotInstrumentTokens()` (10 names) is bootstrapped at startup.

**Strategy:**

1. `IndexUniverse.TryGetEquityInstrumentToken` — cache hit → use  
2. Else `NseEquityInstrumentTokenResolver.ResolveAsync` via m.Stock `GetBoardQuoteAsync` → `instrument_token` (**requires** `Broker.HasSession` for bulk resolve)  
3. `IndexUniverse.RegisterEquityInstrumentToken` + set `LiveSymbol.InstrumentToken` on board rows  
4. Document in **`docs/phase1c/FULL-EQ-TOKENS.md`** (extend `docs/phase1b/PILOT-EQ-TOKENS.md` table to 65 rows)

**Optional:** After Dhan scrip `WarmUp()`, validate Dhan `securityId` matches m.Stock token for spot-check symbols before registering from Dhan alone.

| File | Action |
|------|--------|
| `Services/MarketData/NseEquityInstrumentTokenResolver.cs` | Add batched `ResolveAllEquitiesAsync(IReadOnlyList<string>, ct)` with rate limit + logging |
| `Services/MockMarketService.cs` | On `StartAsync` / `NotifyBrokerSessionEstablished`: loop `IndexUniverse.Equities`, resolve tokens, assign `InstrumentToken` |
| `Broker/IndexUniverse.cs` | Keep registry API; **do not** grow hardcoded `Phase1bPilotInstrumentTokens` — treat as bootstrap fallback only |

**Acceptance:**

- `IndexUniverse.EquityInstrumentTokenSnapshot()` contains **≥ 60** equity symbols after session prime  
- Pilot symbols retain known tokens (e.g. RELIANCE 2885)

---

## Task 2 (P0) — Full quote prime

**Symptom:** `quoteQuality: Placeholder`, `last: 0` for 55 equities; `BoardQuoteVerification` fail reason `placeholder-catalog`.

**Root cause (Dhan-primary):** `PrimeAllBoardQuotesAsync` **returns immediately** when `PreferDhanForDisplay && Dhan.IsActive` (`MockMarketService.cs`). Non-pilot rows never get m.Stock LTP; Dhan bootstrap must populate **all** 65 or an equivalent unified prime must run.

**Strategy:**

**Path A — Dhan primary (current default feed: `Dhan (prices/charts)`):**

1. `DhanScripMaster.WarmUp()`  
2. `RefreshMarketQuotesAsync(GetBoardEquitySymbolsForDhanPoll(), …)`  
3. `ApplyDhanReferenceQuotesAsync(CachedQuotesSnapshot())` for **every** symbol where `PreferDhanLtpFor(name)`  

**Path B — m.Stock session:**

1. `PrimeAllBoardQuotesAsync` (chunked LTP)  
2. `RefreshUnpricedSeedQuotesAsync` + per-symbol `GetBoardQuoteAsync` fallback  

**Deliverable:** Single entry point e.g. `PrimeBoardEquityQuotesAsync` called from bootstrap and broker session notify.

| File | Action |
|------|--------|
| `Services/MockMarketService.cs` | Extract `PrimeBoardEquityQuotesAsync`; wire Dhan + m.Stock branches |
| `Services/MockMarketService.cs` | `BootstrapDhanMarketAsync` — ensure full equity quote apply (not only indices) |
| `Services/DhanReferenceFeedHostedService.cs` | No change unless bootstrap incomplete — verify poll list = all 65 |
| `Broker/DhanReferenceFeed.cs` | Confirm `BuildEquityPollBatches` includes all scrip-resolvable board names |

**Acceptance:**

```powershell
$b = Invoke-RestMethod http://127.0.0.1:45211/api/board
($b.symbols | Where-Object { $_.quoteQuality -eq 'Placeholder' -and $_.name -notin @('NIFTY','SENSEX','BANKNIFTY','FINNIFTY','MIDCPNIFTY') }).Count
# expect 0 after bootstrap + one poll cycle
```

---

## Task 3 (P0) — Immediate full-board zone verify

**Symptom:** Only `Phase1b1ZonePriority` (indices + 10 pilot) and deferred `DeferredEquityZonePrimeAsync` (**+4 min**) prime most equities late or not at all. `BootstrapDhanMarketAsync` runs `PrimeIndexZonesFromDhanAsync` only — **not** `PrimeEquityZonesFromDhanAsync`.

**Strategy:**

After quotes are non-placeholder for equities:

1. `PrimeIndexZonesFromDhanAsync`  
2. **`PrimeEquityZonesFromDhanAsync`** over **all** `GetBoardEquitySymbolsForDhanPoll()` (existing loop — ensure it runs eagerly)  
3. `RunZoneConsistencyPassAsync(fullPass: true)` once (same pattern as `ZoneDailyVerificationHostedService` startup)  
4. Keep `DeferredEquityZonePrimeAsync` as **retry** only — do not depend on +4 min for PASS

**Edge fixes (same PR if small):**

- **SBIN:** `today-open-off-scale` — open vs daily OHLC consistency  
- **BANKNIFTY:** `session-ohlc-off-scale` — index verify (counts toward 70, not equity rails)

| File | Action |
|------|--------|
| `Services/MockMarketService.cs` | `BootstrapDhanMarketAsync` → call `PrimeEquityZonesFromDhanAsync` after quotes |
| `Services/MockMarketService.cs` | Widen `Phase1b1ZonePriority` **or** document that full equity list = `PrimeEquityZonesFromDhanAsync` |
| `Services/DhanBootstrapHostedService.cs` | After bootstrap, trigger full equity zone prime + optional `RunZoneConsistencyPassAsync(true)` |
| `Services/ZoneOhlcConsistency.cs` / open repair | SBIN open-off-scale if still failing after full prime |

**Acceptance:**

```powershell
$h = Invoke-RestMethod http://127.0.0.1:45211/api/board/zone-health
$h.verifiedCount   # >= 60
$h.failedCount     # <= 5
($h.rows | Where-Object { -not $_.zonesVerified }).failReason | Group-Object
```

---

## Task 4 (P1) — Dhan quote coverage audit

**Deliverable:** `scripts/audit-dhan-scrip-coverage.ps1` **or** unit test that after `DhanScripMaster.WarmUp()` every `IndexUniverse.Equities` name exists in `EquityMapSnapshot()`.

**Watch symbols:**

| Symbol | Note |
|--------|------|
| `TATAMOTORS` | `EquityQuoteAliasOverrides` — TMCV/TMPV |
| `ICICIPRULI` | Quote alias override |
| `BAJAJ-AUTO`, `M&M` | Hyphenated tickers vs scrip `SEM_TRADING_SYMBOL` |
| `JIOFIN` | Newer listing — confirm in live scrip master |

**Acceptance:** Audit reports **0 misses** or explicit allowlist with fail reason in `docs/phase1c/DHAN-SCRIP-GAPS.md`.

---

## Task 5 (P1) — Ops + docs

| Artifact | Purpose |
|----------|---------|
| `scripts/prime-board-phase1c.ps1` | m.Stock session → wait for zone-health targets (operator) |
| `docs/phase1c/FULL-EQ-TOKENS.md` | 65-row token table |
| `docs/phase1c/AGENT-C-CHECKLIST.md` | Verifier steps (zone-health gate + rail spot-check) |

---

## Files to change (summary)

| Area | Primary files |
|------|----------------|
| Tokens | `NseEquityInstrumentTokenResolver.cs`, `IndexUniverse.cs`, `MockMarketService.cs` |
| Quotes | `MockMarketService.cs` (`PrimeBoardEquityQuotesAsync`, `BootstrapDhanMarketAsync`) |
| Zones | `MockMarketService.cs`, `DhanBootstrapHostedService.cs`, optional `ZoneOhlcConsistency.cs` |
| Audit | `scripts/audit-dhan-scrip-coverage.ps1`, `DhanScripMasterTests` |
| Ops | `scripts/prime-board-phase1c.ps1`, `docs/phase1c/*` |

---

## Agent C gate (success criteria)

**Primary (before UI screenshots):**

```powershell
$h = Invoke-RestMethod http://127.0.0.1:45211/api/board/zone-health
# verifiedCount >= 60
# failedCount <= 5
# oracleHealthy: true when NIFTY + index set verified
```

**Secondary:**

```powershell
$b = Invoke-RestMethod http://127.0.0.1:45211/api/board
# No equity Placeholder quoteQuality
# Pilot trio RELIANCE, ICICIBANK, TCS: zonesVerified, b1>0, mark set
```

**UI (after API PASS):** Ctrl+F5 — BUYING / SELLING / RANGE rails each show **many** non-index names (order-of-magnitude per Expected outcome table).

**Regression:** Phase 1B.1 — Platform chart zones, NIFTY header ladder, buying rail pill = `buying().length`.

---

## Tests

- `NseEquityInstrumentTokenResolverTests` — batch resolve smoke  
- `DhanScripMasterTests` — coverage for sample + watch-list symbols  
- Integration (optional): bootstrap leaves non-pilot `last > 0` with mocked Dhan OHLC  

---

## Handoff

1. Agent B implements Tasks 1–3 (P0) first, then audit + ops (P1).  
2. Agent C runs `docs/phase1c/AGENT-C-CHECKLIST.md` when present (else § Agent C gate above).  
3. **Do not** set Phase 1C PASS in `PHASE-EXECUTION-LOG.md` until Agent C signs off.  

---

## Reference (investigation)

- Pilot tokens: `docs/phase1b/PILOT-EQ-TOKENS.md`  
- Gap analysis: `docs/phase1b.1/ZONE-PARITY-GAP-ANALYSIS.md` (1C deferred item)  
- Token resolver: `docs/phase1b/BACKFILL-PILOT-RUNBOOK.md`  
- Board universe: `IndexUniverse.Equities` in `Broker/IndexUniverse.cs` (**65** distinct equities on the board)