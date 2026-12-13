# Chart completeness gate (Platform read path)

Platform **Timescale** candles are trusted for chart display only when the **last traded cash session** passes completeness.

## Policy

| Completeness | Verdict | Platform chart read |
|--------------|---------|---------------------|
| ≥ 95% | **PASS** | Allowed |
| 80–94% | **WARN** | Blocked → Legacy fallback |
| &lt; 80% | **FAIL** | Blocked → Legacy fallback |

Expected bars (full session): `375 min / step` → 5m = **75**, 1m = **375**, 15m = **25**.  
During live session, expected uses `ChartSessionMerger.MinExpectedTodayBars` (partial session).

## API (SQL-backed)

```http
GET /api/platform/chart-completeness/NIFTY?interval=5minute
GET /api/platform/chart-completeness/NIFTY?interval=5minute&date=2026-11-23
GET /api/platform/chart-completeness/audit/indices?interval=5minute
```

## Ops tonight / pre-market

1. m.Stock OTP  
2. `.\scripts\backfill-closed-session-5m.ps1`  
3. Confirm **PASS** on indices via audit endpoint  
4. Then treat Platform as primary for charts

Incomplete data: **backfill first** — do not rely on worker-only partial sessions.