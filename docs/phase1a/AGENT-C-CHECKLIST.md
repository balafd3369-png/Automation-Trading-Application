# Agent C — Phase 1A (MIDCPNIFTY) verification checklist

**Scope:** `docs/phases/PHASE-1A-MIDCPNIFTY-AGENT-A-BRIEF.md`  
**Gate:** Phase 1B (Nifty 50) blocked until **PASS** here.

---

## 1. Infra & Platform config

```powershell
.\scripts\platform-infra.ps1
.\start-app.ps1
```

- [ ] `Chart:DataPlane=Platform` (Development / start-app env)
- [ ] Worker running; `market_ticks_total` increasing

---

## 2. Feed + worker

- [ ] `docs/phase1a/MIDCPNIFTY-FEED.md` documents m.Stock token
- [ ] Logs show MIDCPNIFTY ticks or demo ticks processed (no silent drop)

---

## 3. Redis

```powershell
docker exec automation-trading-application-redis-1 redis-cli KEYS "chart:MIDCPNIFTY:*"
```

- [ ] `chart:MIDCPNIFTY:minute:full`
- [ ] `chart:MIDCPNIFTY:5minute:full`
- [ ] `chart:MIDCPNIFTY:15minute:full`

---

## 4. Timescale

```powershell
.\scripts\phase06-timescale-snapshot.ps1
```

- [ ] Rows for `MIDCPNIFTY` × `minute` / `5minute` / `15minute`

---

## 5. Chart API

```powershell
$r = Invoke-RestMethod 'http://127.0.0.1:45211/api/board/chart/MIDCPNIFTY?interval=5minute&depth=full'
```

- [ ] `chartSource` = **Platform**
- [ ] `candles.Count` **> 0**
- [ ] Headers when applicable: `X-Chart-Source` redis/timescale

---

## 6. UI

- [ ] Tab **MIDCPNIFTY** visible
- [ ] Route `/#/market/index/MIDCPNIFTY` loads
- [ ] 5m chart paints; console `candleCount > 0`
- [ ] No mass `[INTRADAY-BAR-REJECT]` for Platform payload

---

## 7. Tests & k6

```powershell
dotnet test backend/tests/TradeWithBeast.Tests --filter "MidcpNifty"
k6 run -e BASE_URL=http://127.0.0.1:45211 -e SYMBOL=MIDCPNIFTY -e VUS=10 tests/perf/chart-load.js
```

- [ ] Golden integration test **PASS**
- [ ] k6 smoke: `http_req_failed` = 0; p95 &lt; 1s warm

---

## 8. Regression (3-index)

- [ ] `GET .../chart/NIFTY` — Platform, bars &gt; 0
- [ ] `GET .../chart/BANKNIFTY` — Platform, bars &gt; 0
- [ ] `GET .../chart/FINNIFTY` — Platform, bars &gt; 0

---

## Sign-off

Append to `docs/PHASE-EXECUTION-LOG.md`:

```text
PHASE: 1A MIDCPNIFTY

Build Status: PASS / FAIL

Evidence:
- MIDCPNIFTY-FEED.md
- Redis keys
- API + UI
- k6 smoke + golden test

Decision: PASS -> Phase 1B planning | FAIL -> Agent B
```