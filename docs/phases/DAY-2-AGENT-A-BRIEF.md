# Agent A brief — Day 2 (provider abstraction only)

**Branch:** `feature/market-data-platform`  
**Prerequisite:** Day 1 = PASS  
**Phase goal:** Introduce provider abstraction without changing runtime behavior.

Full scope, deliverables, and verification: **`docs/day2/PROVIDER-ABSTRACTION.md`** and **PHASE0** §Day 2.

**In scope:** `IChartHistoryProvider`, `LegacyCompositeChartHistoryProvider`, DI, `BoardController` → interface only, `Chart:DataPlane=Legacy` (read only), `PROVIDER-ABSTRACTION.md`.

**Out of scope:** Redis, Timescale, worker, SignalR, preload, caching, m.Stock platform, API/JSON/calculation changes, perf work.

**Gate:** Agent C must confirm golden payloads + correlation logging unchanged before Day 3.