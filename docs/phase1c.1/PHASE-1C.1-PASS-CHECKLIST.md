# Phase 1C.1 PASS checklist (operational)

**Problem class:** operational (history backfill), not UI / TradingView / architecture.  
**Prerequisite:** Phase **1C** PASS (quotes + zones on full board).

---

## A. Before you declare done

| Step | Action | Done |
|------|--------|:----:|
| A1 | m.Stock **CONNECTED** (Broker panel) | [ ] |
| A2 | Backfill batch finished (`Phase 1C.1 backfill complete` in log) | [ ] |
| A3 | `.\start-app.ps1` (Chart `DataPlane=Platform`) | [ ] |

---

## B. Backfill completion (Timescale)

```powershell
.\scripts\monitor-phase1c1-backfill.ps1
```

| Gate | Target | Done |
|------|--------|:----:|
| Complete (3/3 intervals) | **65 / 65** (accept **≥ 60** if one symbol documented) | [ ] |
| Missing list | empty or only known exceptions | [ ] |

Spot SQL (optional):

```powershell
docker exec automation-trading-application-timescaledb-1 psql -U platform -d charts -c `
  "SELECT COUNT(DISTINCT symbol) FROM candles WHERE interval='5minute'
   AND symbol NOT IN ('NIFTY','BANKNIFTY','FINNIFTY','MIDCPNIFTY','SENSEX');"
```

- [ ] Count **≥ 60** (target **65**)

---

## C. Automated API — all 65 equities

**Do not** open 70 charts in the UI.

```powershell
.\scripts\verify-phase1c1-charts.ps1 -SqlCheck
```

| Gate | Target | Done |
|------|--------|:----:|
| `Total equities` | 65 | [ ] |
| `OK` | **≥ 60** | [ ] |
| `Missing` | **≤ 5** | [ ] |
| `chartSource` on OK rows | Platform | [ ] |

Export missing list if needed: `-ExportMissing`

---

## D. Manual UI — 9 symbols only (Ctrl+F5)

| Rail | Symbols |
|------|---------|
| **BUYING** | APOLLOHOSP, AXISBANK, MARUTI |
| **SELLING** | COALINDIA, ITC, RELIANCE |
| **RANGE** | TCS, ICICIBANK, INFY |

Per symbol:

- [ ] 5m chart loads (not blank)
- [ ] 15m chart loads
- [ ] Zone overlays when `zonesVerified` on board

These nine are **representative**; the script in §C is the authority for the other **56**.

---

## E. PASS record

Copy into `docs/PHASE-EXECUTION-LOG.md`:

```text
PHASE: 1C.1 PLATFORM CHART COVERAGE (65 EQUITIES)
Result: PASS
Backfill: complete (resume used: yes/no, FromSymbol: …)
Timescale 5m distinct equities: NN / 65
verify-phase1c1-charts.ps1: OK=XX ERROR=YY EMPTY=ZZ
Manual UI 9-sample: PASS
Blockers: none | [list]
NEXT: [per roadmap]
```

**FAIL** → attach latest `docs/phase1c.1/full-board-backfill-*.log`, resume point file, and monitor output.  
Retry rules: `SESSION-RETRY-RULES.md`