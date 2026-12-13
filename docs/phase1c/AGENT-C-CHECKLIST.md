# Agent C — Phase 1C Full Board Quote + Zone Prime

**Scope:** `docs/phases/PHASE-1C-FULL-BOARD-PRIME-AGENT-B-BRIEF.md`  
**Prerequisite:** Phase 1B.1 Sabo zone parity (formula + Platform chart zones + rails) — no regression  
**Chart plane:** `Chart:DataPlane=Platform` (unchanged)

---

## 1. Infra

```powershell
.\scripts\platform-infra.ps1
.\start-app.ps1
```

- [ ] Dhan **or** m.Stock active (per operator config)
- [ ] After backend up, allow **~2–5 min** for full-board bootstrap (quotes + zone prime) unless Agent B documents immediate eager pass

---

## 2. Zone health (P0 gate)

```powershell
$h = Invoke-RestMethod http://127.0.0.1:45211/api/board/zone-health
$h.verifiedCount
$h.failedCount
$h.oracleHealthy
```

- [ ] **`verifiedCount` ≥ 60**
- [ ] **`failedCount` ≤ 5**
- [ ] Fail reasons not dominated by `placeholder-catalog` (target: **0**)
- [ ] **NIFTY**, **RELIANCE**, **ICICIBANK**: `zonesVerified=true`, `b1>0`, non-zero ladder
- [ ] **SBIN** (pilot): verified or documented known fail with fix ticket

---

## 3. Quote quality (P0)

```powershell
$b = Invoke-RestMethod http://127.0.0.1:45211/api/board
$eq = $b.symbols | Where-Object { $_.name -notin @('NIFTY','SENSEX','BANKNIFTY','FINNIFTY','MIDCPNIFTY') }
($eq | Where-Object quoteQuality -eq 'Placeholder').Count
```

- [ ] **0** equity `Placeholder` rows (or explicit allowlist in `docs/phase1c/DHAN-SCRIP-GAPS.md`)

---

## 4. Tokens (P1)

- [ ] `docs/phase1c/FULL-EQ-TOKENS.md` has **≥ 60** symbols with m.Stock tokens (or session resolve log)
- [ ] Spot-check: **MARUTI**, **AXISBANK**, **ULTRACEMCO** — `instrumentToken > 0` on `/api/board`

---

## 5. Rails (P1)

**UI:** Ctrl+F5 on market board.

- [ ] **BUYING**, **SELLING**, **RANGE** side rails each show **many** equities (not 2–4 total)
- [ ] Rail header counts match list lengths (`buying().length`, etc.)
- [ ] Indices **not** listed on side rails (NIFTY in center only)

**Order-of-magnitude (session-dependent):**

- [ ] Combined rail names **≥ 45** equities with verified zones + quotes

---

## 6. Regression (1B.1)

- [ ] Platform chart **NIFTY** + **RELIANCE** 5m: `chartSource=Platform`, zone lines match board
- [ ] `GET /api/board/chart/RELIANCE?interval=5minute&depth=full` — `b1` matches board

---

## Decision

| Result | Next |
|--------|------|
| **PASS** | Log Phase 1C PASS in `PHASE-EXECUTION-LOG.md`; full-board trading workflow at parity with legacy rails |
| **FAIL** | File Agent B: attach `zone-health` JSON + list of `placeholder-catalog` / fail reasons |