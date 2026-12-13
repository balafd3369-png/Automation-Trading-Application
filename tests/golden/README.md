# Golden candle fixtures — before Redis/Timescale writes

**Priority:** Implement and pass **builder tests** against these files **before** Day 3 Redis write logic.

**Pipeline under test:**

```
Tick stream (JSON) → IntradayTickBuilder.BuildBars (or future worker builder)
  → expected OHLC (JSON)
```

**Code reference today:** `backend/Services/IntradayTickBuilder.cs`  
**Future:** same rules inside `MarketDataWorker` candle close.

---

## Files

| File | Scenario |
|------|----------|
| `nifty-full-session.json` | Reference bars (sanity / regression baseline) |
| `nifty-partial-candle.json` | Mid-bucket ticks → single incomplete 5m bar |
| `nifty-market-close.json` | Session end — no bars after 15:30 IST |

---

## Test plan (Day 1–2)

1. Add `TradeWithBeast.Tests` test: load `nifty-partial-candle.json`, run `BuildBars`, assert `expectedBars[0]` OHLC.  
2. Add test: `nifty-market-close.json` ticks → `BuildBars` returns `[]` when outside live window (or frozen per session rules).  
3. When worker exists: same fixtures against worker builder — **one** golden source.

---

## OHLC rules (locked — match §5.5 idempotent upsert)

| Field | Rule |
|-------|------|
| Open | First tick in bucket (or session open for first bucket) |
| High | max(open, ticks) |
| Low | min(open, ticks) |
| Close | Last tick in bucket |

---

## Related

- `docs/PRODUCTION-SLO.md` — candle correctness = top risk  
- `docs/CHART-DATA-FLOW-AUDIT.md` — live tick path