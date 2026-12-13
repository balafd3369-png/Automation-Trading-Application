# Phase 1D.1 Stage 1 — signed PASS (2026-11-23)

| Field | Value |
|-------|-------|
| Date (IST) | 2026-11-23 |
| Market window | NSE cash session |
| Validator | Agent C |
| `PlatformEquityLiveMaxSymbols` | **3** |
| Canaries | RELIANCE, TCS, INFY |
| m.Stock session | CONNECTED |
| Evidence bundle | [session-2026-11-23-stage1-gates.md](./session-2026-11-23-stage1-gates.md) |

## Verdict

**Stage 1 (max symbols = 3):** ☑ **PASS**

- [x] SQL **1A** — 9 rows today; buckets advance T0 → T1  
- [x] SQL **1B** — tail `close` moves; `source` = `mstock-worker`  
- [ ] SQL **1D** — post-restart durability (deferred; not blocking Stage 1)  
- [x] API — `chartSource=Platform`, tail today, close moves  
- [x] Redis — keys live; `payloadSha16` changed T0 → T1  
- [x] SignalR — `CandleUpdated` for RELIANCE, TCS, INFY  

**1D.2:** OPEN — browser refresh / ChartHub UI merge **not** required for this PASS.

## Engineering notes (resolved before PASS)

- m.Stock WS `LOGIN:{access_token}` handshake  
- Type A parser: big-endian wire, `[count][length][payload]*` layout  

## Next rollout

| Stage | `PlatformEquityLiveMaxSymbols` | When |
|-------|-------------------------------|------|
| **2** | **10** | **Next NSE cash session** |
| 3 | 65 | After stage 2 PASS |

See [STAGE-2-AGENT-C.md](../STAGE-2-AGENT-C.md).

**Signed:** Agent C (automated collection) **Date:** 2026-11-23