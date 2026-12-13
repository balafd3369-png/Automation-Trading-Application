# Agent C — Phase 1B.1 Sabo Zone Parity

**Scope:** `docs/phases/PHASE-1B.1-SABO-ZONE-PARITY-AGENT-A-BRIEF.md`  
**Gate:** Phase 1C / full Nifty-50 blocked until **PASS** here.  
**Chart plane:** `Chart:DataPlane=Platform` (unchanged).

---

## 1. Infra

```powershell
.\scripts\platform-infra.ps1
.\start-app.ps1
```

- [ ] m.Stock session **or** Dhan active (zone daily source)
- [ ] `Chart:DataPlane=Platform`

---

## 2. Zone health (P0)

```powershell
$h = Invoke-RestMethod http://127.0.0.1:45211/api/board/zone-health
$h.verifiedCount
$h.failedCount
$h.oracleHealthy
```

- [ ] `verifiedCount` **≫** 1 (target: majority of board; **minimum** all four indices + 10 pilot on session day)
- [ ] **NIFTY** row: `zonesVerified=true`, `b1>0`, `b2>0`, `s1>0`, `s2>0`
- [ ] **RELIANCE**, **ICICIBANK**: same
- [ ] Fail reasons not stuck on `awaiting-history` for sample trio after 3–5 min

---

## 3. Board API (sample matrix)

```powershell
$b = Invoke-RestMethod http://127.0.0.1:45211/api/board
foreach ($n in 'NIFTY','RELIANCE','ICICIBANK') {
  $b.symbols | Where-Object name -eq $n | Select name,last,b2,b1,s,s1,s2,mark,tightRange,zonesVerified,quoteQuality
}
```

- [ ] Non-zero zone ladder when `zonesVerified`
- [ ] `mark` ∈ `BUYING` \| `SELLING` \| `RANGE BOUND`
- [ ] `b1 > s1` (unless tight-range edge case documented)

---

## 4. Platform chart + zones (P0)

```powershell
foreach ($n in 'NIFTY','RELIANCE','ICICIBANK') {
  $c = Invoke-RestMethod "http://127.0.0.1:45211/api/board/chart/$n?interval=5minute&depth=full"
  [PSCustomObject]@{ name=$n; chartSource=$c.chartSource; bars=$c.candles.Count; b1=$c.b1; b2=$c.b2; s1=$c.s1; s2=$c.s2 }
}
```

- [ ] `chartSource` = **Platform**
- [ ] `candles.Count` > 0
- [ ] `b1,b2,s1,s2` match board (± rounding) when verified

---

## 5. UI (P1)

**Minimum:** NIFTY + RELIANCE on **5m**

- [ ] Header: **B2, B1, S, S1, S2** visible (not all zeros)
- [ ] TradingView **five zone price lines**
- [ ] Mark chip: BUYING / SELLING / RANGE BOUND
- [ ] **Buying Pressure**, **Selling Pressure**, **Range Bound** rails: populated when marks + quotes qualify (non-index stocks)
- [ ] No persistent zone toast blocking verified symbols

**Weekend note:** Document if rails use `VerifiedClose`/`FallbackClose` — must match legacy expectation per Agent B change.

---

## 6. Regression

- [ ] Platform charts still OK for NIFTY, BANKNIFTY, FINNIFTY, MIDCPNIFTY, pilot 10 (spot-check 2 EQ)
- [ ] Phase 1B Timescale rows still `mstock-historical` (no zone task regression)

---

## 7. Tests

```powershell
dotnet test backend/tests/TradeWithBeast.Tests --filter "Zone|Board"
```

- [ ] Board/chart zone integration tests green with Platform data plane in factory

---

## Sign-off

Append to `docs/PHASE-EXECUTION-LOG.md`:

```text
PHASE: 1B.1 SABO ZONE PARITY

Build Status: PASS / FAIL

Evidence:
- zone-health snapshot
- board + chart API for NIFTY, RELIANCE, ICICIBANK
- UI notes/screenshots (header + rails)
- chart merge commit ref

Regression: Platform intraday unchanged

Decision: PASS → Phase 1C planning | FAIL → Agent B
```