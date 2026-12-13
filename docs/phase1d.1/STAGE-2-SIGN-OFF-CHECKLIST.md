# Stage 2 — concise sign-off checklist

**Session date (IST):** __________ **Validator:** __________  
**Baseline:** `feature/market-data-platform` @ `40a278f`  
**Env:** `PlatformEquityLiveMaxSymbols=10`

## Preconditions

- [ ] Cash window; flags set once; no mid-session changes  
- [ ] m.Stock CONNECTED  
- [ ] Worker subscribe: `equitiesMissingToken=0`  

## Six gates

- [ ] **SQL 1A** — 30 rows; T0→T1 bucket/`bars_today` advance  
- [ ] **SQL 1B** — 30 rows; all `mstock-worker`  
- [ ] **API** — Platform + today × 10 (5m fast)  
- [ ] **Redis** — 10 keys; `payloadSha16` changed T0→T1  
- [ ] **SignalR** — `messages` > 0 × 10 pilots (45s, 5m)  
- [ ] **Metrics** — ticks/builds up; freshness low; no storm (`ws_reconnects`)  

## Artifacts

- [ ] T0 + T1 from `collect-phase1d1-gates.ps1 -Stage 2`  
- [ ] `validate-stage2-six-gates.ps1` output (hints)  
- [ ] SignalR JSON output for 10 symbols (paste or path)  
- [ ] `evidence/STAGE-2-SIGN-OFF-EVIDENCE-TEMPLATE.md` completed → `session-YYYY-MM-DD-stage2-gates.md`  
- [ ] `PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md` completed  

## Verdict

☐ **Stage 2 PASS** — all boxes checked  
☐ **FAIL** — gate: __________ (investigate **this gate only** — [`STAGE-2-FAILED-GATE-DECISION-TREE.md`](./STAGE-2-FAILED-GATE-DECISION-TREE.md))

**Signed:** _________________________ **Date:** __________