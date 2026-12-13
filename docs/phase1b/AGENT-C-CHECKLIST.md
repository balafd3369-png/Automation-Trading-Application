# Agent C — Phase 1B (Nifty 50 pilot) verification

**Scope:** `docs/phases/PHASE-1B-NIFTY50-AGENT-A-BRIEF.md`  
**Gate:** Phase 1B batch 2 (more names) blocked until **PASS** here.

---

## Pilot symbols

```text
RELIANCE, TCS, INFY, HDFCBANK, ICICIBANK, SBIN, ITC, LT, BHARTIARTL, KOTAKBANK
```

**Intervals:** `minute`, `5minute`, `15minute`

---

## 1. Infra

```powershell
.\scripts\platform-infra.ps1
.\start-app.ps1   # Chart:DataPlane=Platform
```

- [ ] m.Stock session valid (backfill already run by B)

---

## 2. Timescale (sample + matrix)

```sql
SELECT symbol, interval, source, COUNT(*)
FROM candles
WHERE symbol IN ('RELIANCE','TCS','HDFCBANK','ICICIBANK','SBIN')
  AND interval IN ('minute','5minute','15minute')
GROUP BY symbol, interval, source
ORDER BY symbol, interval;
```

- [ ] Each cell: `mstock-historical` **> 0**
- [ ] Spot-check all 10 symbols (script or full SQL) — no pilot interval dominated by `seed`/`demo-worker`

---

## 3. Redis

```powershell
docker exec automation-trading-application-redis-1 redis-cli KEYS "chart:RELIANCE:*"
```

- [ ] For **each** pilot symbol: `minute:full`, `5minute:full`, `15minute:full`

---

## 4. Chart API (matrix)

For each pilot symbol and interval:

```powershell
$r = Invoke-RestMethod "http://127.0.0.1:45211/api/board/chart/RELIANCE?interval=5minute&depth=full"
```

- [ ] `chartSource` = **Platform**
- [ ] `candles.Count` **> 0**
- [ ] Last close plausible (not flat 25000 demo)

**Minimum spot-check:** 3 banks, 2 IT, RELIANCE — all 3 intervals.

---

## 5. UI

- [ ] RELIANCE + one bank — 5m chart paints multi-session history
- [ ] SMA 20 / EMA 9 render
- [ ] No persistent chart-loading error toast
- [ ] No drop-all `[INTRADAY-BAR-REJECT]` for Platform payloads

---

## 6. Regression (indices)

- [ ] NIFTY, BANKNIFTY, FINNIFTY, MIDCPNIFTY — Platform, non-empty 1m/5m/15m

---

## 7. Tests (optional if API stopped)

```powershell
dotnet test backend/tests/TradeWithBeast.Tests --filter "Phase1b"
```

---

## Sign-off

Append to `docs/PHASE-EXECUTION-LOG.md`:

```text
PHASE: 1B NIFTY 50 PILOT (10)

Build Status: PASS / FAIL

Evidence:
- Timescale matrix (10×3)
- Redis sample keys
- API spot-checks
- UI notes/screenshots
- PILOT-EQ-TOKENS.md

Regression: four indices OK

Decision: PASS -> batch 2 planning | FAIL -> Agent B
```