# Agent A brief — Phase 0.5 (started today)

**Branch:** `feature/market-data-platform`  
**Phase:** 0.5 Baseline — **no new infrastructure**

---

## Deliverables

1. `GET /metrics` → **200** after API rebuild/restart  
2. k6 (or approved fallback) for **NIFTY, BANKNIFTY, FINNIFTY** @ VUS=10  
3. `docs/PERFORMANCE-BASELINE-PHASE0.5.md` filled (p50/p95/p99/avg/errors + 6 cold/warm cells)  
4. Git commit on `feature/market-data-platform`  
5. `docs/PHASE-EXECUTION-LOG.md` row **PASS**

## Out of scope (NO)

- Redis, Timescale, MarketDataWorker, SignalR changes  
- Architecture / provider changes  
- Day 2+ code  

## Acceptance (Verifier)

- [ ] `/metrics` 200  
- [ ] 3× symbol chart load metrics recorded  
- [ ] 6 manual cold/warm values OR documented why skipped (market closed)  
- [ ] Baseline committed  

## Handoff to Agent B

1. If `/metrics` 404: stop API, `dotnet build` in `backend/`, `dotnet run`, re-check  
2. Install k6 if missing: `winget install GrafanaLabs.k6` (then new shell)  
3. Run three k6 commands from `docs/DAY-1-TOMORROW-RUNBOOK.md`  
4. If k6 blocked: run `scripts/perf-baseline.ps1` (if created) or PowerShell 10-iteration loop per symbol — document in baseline as **fallback**  
5. Do **not** write Platform provider code  

## Handoff to Agent C

- Verify evidence in baseline doc  
- Update `PHASE-EXECUTION-LOG.md`  
- **PASS** → Analyst opens **Day 1** (audit only)  