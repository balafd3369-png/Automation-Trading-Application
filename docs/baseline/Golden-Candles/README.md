# Golden candle snapshots — Phase 0.5

**Captured:** API `GET /api/board/chart/{symbol}?interval=&depth=full` after backend rebuild (`/metrics` 200).

| File | Symbol | Interval |
|------|--------|----------|
| `NIFTY-1m.json` | NIFTY | minute |
| `NIFTY-5m.json` | NIFTY | 5minute |
| `NIFTY-15m.json` | NIFTY | 15minute |
| `BANKNIFTY-1m.json` | BANKNIFTY | minute |
| `BANKNIFTY-5m.json` | BANKNIFTY | 5minute |
| `BANKNIFTY-15m.json` | BANKNIFTY | 15minute |
| `FINNIFTY-1m.json` | FINNIFTY | minute |
| `FINNIFTY-5m.json` | FINNIFTY | 5minute |
| `FINNIFTY-15m.json` | FINNIFTY | 15minute |

**Note:** Phase 0.5 capture showed **`candles: []`** with `chartSource: Dhan` — record as-is (no optimization in 0.5).