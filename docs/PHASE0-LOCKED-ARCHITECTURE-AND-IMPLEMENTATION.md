# Phase 0 — Locked Architecture & 4-Day Implementation Plan

**Product:** Trade with Beast (“I'm Stuck” scale target)  
**Status:** **FROZEN** — v1 architecture + **§5.5 production safeguards** locked; **no further redesign**  
**Verdict:** **Execute Phase 0.5 now** — measurement and disciplined rollout, not more architecture debate  
**Architecture score:** **9.2/10** (see §12)  
**Languages:** **English** + **తెలుగు (Telugu)**

### Mindset shift (locked) | మనస్తత్వ మార్పు

```
❌  Chart Screen → Broker API

✅  Broker Feed → Market Data Platform → Your Product → Users
```

**English:** This is what enables **500 → 10,000** users. The product owns the platform layer; brokers are adapters behind workers.

**తెలుగు:** చార్ట్ స్క్రీన్ నేరుగా బ్రోకర్‌కు వెళ్లడం కాదు — **మార్కెట్ డేటా ప్లాట్‌ఫాం** మధ్యలో ఉండాలి.

### Architect-approved decisions | ఆర్కిటెక్ట్ ఆమోదం

| Decision | Status |
|----------|--------|
| **Dhan removed from chart plane** — Dhan = trading, m.Stock = market data | ✅ Approved — do not change |
| **Separate `MarketDataWorker.exe`** — never coupled to API | ✅ Approved — orders survive worker crash; feed survives API restart |
| **Redis + TimescaleDB** — speed vs durability (not “Postgres as cache + storage”) | ✅ Approved |
| **Mandatory before build lock** | `IMarketDataFeed`, **Redis tick TTL 30–60 min**, **`InstrumentCatalog`**, **Prometheus/OpenTelemetry**, **Phase 0.5 performance baseline** |
| **Safeguards (not architecture changes)** | Full list **§5.5** — kill switch, idempotent writes, k6, compliance, options scope |

---

## Document purpose | ఈ డాక్యుమెంట్ పరిమితి

| English | తెలుగు |
|---------|--------|
| This document **locks** the target architecture, explains **why** we chose it, maps **today’s codebase** to that target, and defines **Day 1–4** work with **exit criteria**. No code in this file — only decisions and implementation instructions. | ఈ డాక్యుమెంట్ **ఆర్కిటెక్చర్‌ను లాక్** చేస్తుంది, **ఎందుకు** ఎంచుకున్నామో వివరిస్తుంది, **ప్రస్తుత కోడ్** మరియు **లక్ష్యం** మధ్య అంతరాన్ని చూపిస్తుంది, **రోజు 1–4** పనిని **పూర్తి అవసరాలతో** నిర్వచిస్తుంది. ఇక్కడ కోడ్ లేదు — నిర్ణయాలు మరియు అమలు సూచనలు మాత్రమే. |

---

## 1. Business & technical requirements (locked) | వ్యాపారం మరియు సాంకేతిక అవసరాలు

### English

| Requirement | Target |
|-------------|--------|
| Client | **Windows desktop experience** for subscribers (today: **Angular 19 SPA** served locally or packaged; long-term host can be **WPF + WebView2** or dedicated shell — UI stack may evolve, **rules do not**) |
| Scale | **500** users now → **2,000** soon → **10,000** later |
| Charts | **Near-Dhan / TradingView-quality** feel, **&lt;1 s** open after warm cache |
| Live | **Reliable** live candles/LTP — **push**, not fragile polling |
| Trading | **Dhan** for orders, holdings, funds, positions |
| Revenue | **Subscription** — uptime and broker isolation are product features |
| Resilience | **One broker outage must not kill the product** |

### తెలుగు

| అవసరం | లక్ష్యం |
|--------|---------|
| క్లయింట్ | **విండోస్ డెస్క్‌టాప్** అనుభవం (ఇప్పుడు: **Angular 19**; భవిష్యత్తులో **WPF + WebView2** లాంటి షెల్ — **నియమాలు మారవు**) |
| స్కేల్ | **500** → **2,000** → **10,000** వినియోగదారులు |
| చార్ట్లు | **వేగంగా** (&lt;1 సె), **నమ్మకమైన** OHLC |
| లైవ్ | **SignalR పుష్** — బ్రోకర్‌కు ప్రతి క్లయింట్ నేరుగా కాదు |
| ట్రేడింగ్ | **Dhan** — ఆర్డర్లు, హోల్డింగ్స్, ఫండ్స్ |
| వ్యాపారం | **సబ్‌స్క్రిప్షన్** — డౌన్‌టైమ్ = రెవెన్యూ నష్టం |
| బాకప్ | **ఒక బ్రోకర్ పడితే** చార్ట్ / బోర్డ్ **బ్రతకాలి** |

---

## 2. What we are NOT building | మనం నిర్మించనివి

```
❌ Client ──► m.Stock (direct)
❌ Client ──► Dhan (direct)
❌ Client ──► Any broker (direct)
```

**English:** That pattern dies at **Monday 9:15 AM** when hundreds of users open **NIFTY** at once. **Broker rate limits** break first — not Redis, not Postgres, not the desktop app.

**తెలుగు:** వందలాది వాళ్లు ఒకే సమయంలో చార్ట్ తెరిచినప్పుడు **బ్రోకర్ API** ముందుగా బ్రేక్ అవుతుంది. క్లయింట్ నేరుగా బ్రోకర్‌కు పోకూడదు.

### Rule #1 (non-negotiable) | నియమం #1

**English:** **Users never talk to brokers. Only your backend (and dedicated workers) talk to brokers.**

**తెలుగు:** **వినియోగదారులు బ్రోకర్‌లతో మాట్లాడరు. మీ సర్వర్ / Worker మాత్రమే బ్రోకర్‌తో మాట్లాడాలి.**

---

## 3. Locked target architecture | లాక్ చేసిన లక్ష్య ఆర్కిటెక్చర్

### Final locked stack (v1 commercial) | చివరి లాక్ స్టాక్

```
m.Stock WebSocket          (v1 default feed; swappable via IMarketDataFeed)
        │
        ▼
MarketDataWorker.exe       (separate process — NEVER inside API)
        │
        ▼
IMarketDataFeed
        │
   ┌────┴────┐
   ▼         ▼
MStockFeed   FyersFeed      (Fyers = future impl; same interface)
        │
        ▼
InstrumentCatalog          (canonical symbol → token / exchange / segment)
        │
        ├──────────────────┬──────────────────┐
        ▼                  ▼                  ▼
     Redis              TimescaleDB      (metrics → Prometheus)
  hot candles           candles ONLY
  tick:{symbol}         (no full tick history in DB)
  TTL 30–60 min
  latest + recent series
        │                  │
        └────────┬─────────┘
                 ▼
        ASP.NET Application API
        + SignalR (aggregated 250–500 ms — not every tick)
                 │
                 ▼
        Windows Desktop        (Angular now → packaged desktop)

Dhan  (trading plane ONLY — never primary chart history at scale)
  ├─ Orders
  ├─ Holdings
  ├─ Funds
  └─ Positions
```

**తెలుగు:** **Worker** → **IMarketDataFeed** → **Catalog** → **Redis (వేగం + చిన్న టిక్ బఫర్)** → **Timescale (క్యాండిల్స్)** → **API + SignalR** → **డెస్క్‌టాప్**. **Dhan** కేవలం ట్రేడింగ్ ప్లేన్.

### Role split (frozen) | పాత్రల విభజన

| Layer | Technology | Responsibility |
|-------|------------|----------------|
| **Feed abstraction** | **`IMarketDataFeed`** | v1: `MStockFeed`; swap provider without architecture change |
| **Market data ingress** | Worker + feed impl only | Ticks → in-memory candle builder → **candles** to Redis/Timescale |
| **Symbol truth** | **`InstrumentCatalog`** | One registry — replaces scattered `IndexUniverse` / `DhanIndexMap` / m.Stock maps over time |
| **Hot cache** | **Redis** | Latest candle, recent series, top watchlist — **&lt;10 ms** API read; **ticks 30–60 min TTL** only |
| **Candle store** | **TimescaleDB** (PostgreSQL) | Durable OHLC; **not** a cache; **not** full tick archive |
| **Observability** | **Prometheus / OpenTelemetry** | From Day 1 — not post-launch |
| **Realtime delivery** | **SignalR** | Aggregated pushes (**250–500 ms**); **no** per-tick flood; **no** chart HTTP polling in steady state |
| **Trading** | **Dhan** | Execution plane only — **not** primary chart history at scale |
| **API** | **ASP.NET Core** | Auth, subscription, board, chart read from Redis/DB, order routing to Dhan |
| **Client** | **Windows desktop** (Angular SPA now) | Talks only to **your API** |

**తెలుగు సారాంశం:** **m.Stock = మార్కెట్ డేటా**, **Dhan = ట్రేడింగ్**, **Redis = వేగమైన క్యాష్**, **TimescaleDB = క్యాండిల్ నిల్వ**, **SignalR = లైవ్ పుష్**, **API = ఏకైక ద్వారం**, **డెస్క్‌టాప్ = API మాత్రమే**.

---

## 4. Why we are implementing this | ఎందుకు ఇలా చేస్తున్నాము

### English

1. **Scale (500 → 10,000):** One shared feed + shared cache means **N users ≠ N× broker calls** for the same **NIFTY** bar.
2. **Speed (&lt;1 s charts):** Charts open from **Redis** (today often **5+ s** via broker on cold load — see current pipeline below).
3. **Reliability:** If **m.Stock** blips, **TimescaleDB** still serves last good candles; desktop keeps working.
4. **Broker independence:** Subscription product cannot be held hostage to **one** vendor’s chart API (**Dhan 805**, m.Stock throttle, etc.).
5. **Operational isolation:** **MarketDataWorker** crash must **not** take down order placement API.
6. **Cost of delay:** Each wrong branch (client→broker, Dhan charts at scale, fake/bundled OHLC) costs **2–3 weeks** — we stop experiments and execute this plan.

### తెలుగు

1. **స్కేల్:** అందరికీ ఒకే **NIFTY** క్యాండిల్ — బ్రోకర్‌కు వందల సార్లు రిక్వెస్ట్ కాదు.
2. **వేగం:** చార్ట్ **Redis** నుండి త్వరగా — బ్రోకర్ కోల్ కాదు.
3. **నమ్మకం:** m.Stock డౌన్ అయినా **DB** లో క్యాండిల్స్ ఉంటాయి.
4. **విడిగా ఉండటం:** చార్ట్ కోసం Dhan మీద ఆధారపడకుండా, **ట్రేడింగ్** కోసం మాత్రమే Dhan.
5. **Worker వేరు:** మార్కెట్ ఫీడ్ పడినా **ఆర్డర్ API** నిలవుండాలి.
6. **సమయం:** తప్పు దారి = **2–3 వారాలు** నష్టం — ఇప్పుడు ఈ ప్లాన్ మాత్రమే.

---

## 5. Design improvements (locked principles) | మెరుగుదల నియమాలు

| # | Principle | English | తెలుగు |
|---|-----------|---------|--------|
| 1 | Hot cache | **Redis** for latest candle, recent series, top watchlist | వేగానికి Redis |
| 2 | Ticks in Redis only | **No** raw ticks in TimescaleDB; **yes** short Redis retention **`tick:{symbol}`** TTL **30–60 min** for replay, diagnostics, latency, candle validation | DB లో టిక్స్ కాదు; Redis లో 30–60 నిమి మాత్రమే |
| 3 | Preload | **NIFTY, BANKNIFTY, FINNIFTY, MIDCPNIFTY** warm at worker startup | 80% users మొదట ఇవే తెరుస్తారు |
| 4 | Push + backpressure | **SignalR** aggregated **250–500 ms** — many ticks → **one** client update | ప్రతి టిక్ పుష్ కాదు |
| 5 | Isolation | **MarketDataWorker.exe** separate from main API | API క్రాష్ కాకుండా |
| 6 | Feed swap | **`IMarketDataFeed`** — change **implementation**, not architecture, if m.Stock policy changes | ఫీడ్ మార్చడం = కొత్త class |
| 7 | One catalog | **`InstrumentCatalog`** — canonical symbols (NIFTY, BANKNIFTY, FINNIFTY, RELIANCE, …) | సింబల్ డ్రిఫ్ట్ నివారణ |
| 8 | Metrics always on | **Prometheus** / OTel: `redis_hit_rate`, `chart_load_ms`, `signalr_connections`, `ws_reconnects`, `candle_build_time` | 500 users వద్ద అంధత్వం లేకుండా |

### 5.1 Architect additions (mandatory for v1 lock) | తప్పనిసరి చేరికలు

#### Improvement A — `IMarketDataFeed`

```
MarketDataWorker
      ▼
IMarketDataFeed
      ├── MStockFeed   (v1)
      └── FyersFeed    (future)
```

**Why:** Six months later, if m.Stock changes terms or limits, you **replace the feed class** — not Redis schema, not API routes, not desktop.

**తెలుగు:** m.Stock policy మారితే **అదే interface** కొత్త implementation — మొత్తం rebuild కాదు.

#### Improvement B — Redis tick buffer (30–60 minutes)

| Key pattern | Example | TTL | Purpose |
|-------------|---------|-----|---------|
| `tick:{symbol}` or sorted set / stream slice | `tick:NIFTY` | **60 minutes** (config 30–60) | Replay, diagnostics, latency, candle validation |

**Not** in TimescaleDB. **Not** unbounded Redis.

#### Improvement C — `InstrumentCatalog`

Single master registry (DB table or versioned JSON loaded at worker/API startup):

| Field (example) | Notes |
|-----------------|-------|
| `CanonicalSymbol` | `NIFTY`, `RELIANCE` |
| `Exchange`, `Segment` | NSE, etc. |
| `MStockToken`, `DisplayName` | Provider-specific IDs live **here**, not in controllers |
| `PreloadPriority` | Top indices first |

**Migration path:** absorb logic from `IndexUniverse`, `DhanIndexMap`, m.Stock token maps — **Dhan map stays for trading plane only**.

#### Improvement D — Metrics before launch

Instrument from **Phase 0.5 / Day 1** (not “after launch”):

| Metric | Question it answers |
|--------|---------------------|
| `redis_hit_rate` | Is chart path actually hot-cache? |
| `chart_load_ms` | Where is delay — API, Redis, DB? |
| `signalr_connections` | Live fan-out health |
| `ws_reconnects` | Feed stability |
| `candle_build_time` | Worker CPU / aggregation cost |

**Endpoint:** `/metrics` (Prometheus) on API and optionally on worker. Use **OpenTelemetry** if team standardizes on one SDK.

#### Improvement E — SignalR backpressure

```
tick → tick → tick → tick   (worker)
        │
        ▼  aggregate 250 ms or 500 ms (config)
   one SignalR update
```

Reduces desktop bandwidth and Angular churn during fast markets.

---

## 5.2 Future (not this week) — multi-API scale | భవిష్యత్తు (ఈ వారం కాదు)

When **2,000+** users need **multiple API instances**:

```
Redis Pub/Sub  →  message bus  →  multiple API servers  →  SignalR groups
```

**v1:** single API + worker + Redis is enough. **Design constraint:** worker publishes candle events to Redis channel from Day 4 so this upgrade does not rewrite the pipeline.

**తెలుగు:** ఇప్పుడు అవసరం లేదు; Redis channel ఇప్పటి నుండే ఉంచండి — తర్వాత horizontal scale సులభం.

---

## 5.3 Critical rule — Redis is NOT the database | Redis ≠ Database

| Store | Role | If it fails |
|-------|------|-------------|
| **Redis** | **Speed** — hot candles, short tick buffer, pub/sub | **Rebuild from TimescaleDB**; charts slower until warm |
| **TimescaleDB** | **Truth** — durable OHLC candles | **Serious problem** — restore from backup; do not pretend Redis is source of truth |

**English:** Never let Redis become “the database.” Do not store authoritative history only in Redis. Do not skip Timescale writes because Redis is fast.

**తెలుగు:** **Redis = వేగం**, **TimescaleDB = నిజమైన డేటా**. Redis పడితే Timescale నుండి తిరిగి నింపండి. Timescale పడితే ఇది ప్రొడక్షన్ అత్యవసర సమస్య.

**Forbidden patterns:**

- Long-term chart history **only** in Redis  
- “Cache” tables in Timescale used like Redis  
- Treating Redis flush as acceptable data loss for completed sessions  

---

## 5.4 Monday morning playbook (before Day 1 code) | సోమవారం ఉదయం

**Not Day 1 audit yet. Not Redis. Not Timescale. Not worker.** Do these three steps first.

| Step | Action | Output |
|------|--------|--------|
| **1** | Create & fill measurements in `docs/PERFORMANCE-BASELINE-PHASE0.5.md` | NIFTY / BANKNIFTY / FINNIFTY — **cold + warm** on **current** system |
| **2** | Create `backend/Services/MarketData/` boundary stubs | `IMarketDataFeed`, `IChartHistoryProvider`, `IInstrumentCatalog` — **interfaces only**, no DI, no impl |
| **3** | Start **Day 1** audit exactly as §7 — dependency map first | Do **not** jump to Redis, Timescale, or WebSocket worker |

**తెలుగు:** ముందు **baseline** రాయండి → **ఖాళీ interfaces** → తర్వాత మాత్రమే **Day 1 audit**.

---

## 5.5 Recommended production safeguards | ప్రొడక్షన్ సురక్షా (locked)

These **do not change** §3 architecture. They reduce rollback time, data corruption, support blind spots, and commercial risk.

**తెలుగు:** ఇవి కొత్త ఆర్కిటెక్చర్ కాదు — **రోల్‌బ్యాక్, డేటా సరైనది, టెస్ట్, కంప్లయన్స్**.

### Priority matrix | ప్రాధాన్యత

| Safeguard | Priority | Add when |
|-----------|----------|----------|
| `Chart:DataPlane` kill switch | **P0** | **Before Day 3** (mandatory) |
| Stale-safe reads + response headers | **P0** | Day 3 (Platform path) |
| Idempotent candle upserts | **P0** | Day 4 worker |
| Credential separation (m.Stock worker only) | **P0** | Day 4 |
| Automated **k6** baselines | **P0** | Phase 0.5 / every release |
| m.Stock redistribution / compliance review | **P0** | **Before paid subscribers** |
| Options remain legacy until F&O catalog | **P0** | Document now; enforce Day 1–4 |
| Golden candle fixtures | **P1** | Day 2–3 |
| Central NSE calendar service | **P1** | Day 1 design / Day 3 |
| Multi-tenant shared feed documentation | **P1** | Day 1 + onboarding doc |
| Timescale backup + restore drill | **P1** | Day 3 first deploy |
| Correlation IDs (`X-Correlation-Id`) | **P1** | Day 2–3 |

---

### P0-1 — `Chart:DataPlane` kill switch

**Config** (`appsettings.json`):

```json
{
  "Chart": {
    "DataPlane": "Legacy"
  }
}
```

| Value | Routing |
|-------|---------|
| **`Legacy`** | Current `MockMarketService` / broker chart path (today’s behavior) |
| **`Platform`** | `IChartHistoryProvider` → Redis → Timescale → worker-fed data |

**Why:** **~10 second rollback** vs hours of firefighting. Default **`Legacy`** until Phase 0.6 passes.

**Day 3 exit:** flag exists, wired in `BoardController.GetChart`, documented in `CONFIGURATION.md`.

---

### P0-2 — Stale-safe reads + version headers

On every chart HTTP response:

| Header | Values | Example |
|--------|--------|---------|
| **`X-Chart-Source`** | `redis` \| `timescale` \| `legacy` | `redis` |
| **`X-Chart-Data-Age`** | Seconds since last bar / snapshot | `12` |

Optional JSON fields for clients that don’t read headers: `chartSource`, `dataAgeSec`, `stale: true`.

**Support playbook:** “NIFTY looks stale” → check **Source + Age** immediately — no guessing.

---

### P0-3 — Idempotent candle writes (Timescale truth)

**Primary key:** `(symbol, interval, bar_time)`.

**On conflict (reconnect duplicate 09:20 bar):**

| Field | Rule |
|-------|------|
| Open | **first** seen |
| High | **max** |
| Low | **min** |
| Close | **latest** |
| Volume | document policy (latest or sum) — pick one and test |

**Why:** WebSocket reconnects without upsert **corrupt** history after days of market data.

---

### P0-4 — Credential separation

| Credential | Allowed process |
|------------|-----------------|
| **m.Stock** (market data session) | **`MarketDataWorker` only** |
| **Dhan** (per-user trading) | **API** only |

**Forbidden:** API holds m.Stock session “for quick charts” — breaks Rule #1 and scale model.

---

### P0-5 — Automated k6 baselines

**Script:** `tests/perf/chart-load.js`  
**Run:** `k6 run tests/perf/chart-load.js` (see `tests/perf/README.md`)

**Outputs:** p50, p95, p99 → paste into `docs/PERFORMANCE-BASELINE-PHASE0.5.md` **every release** (Phase 0.5, 0.6, post-Day-4).

**తెలుగు:** మాన్యువల్ టైమింగ్ కాదు — **k6** తో ప్రతి రిలీజ్‌లో పునరావృతం చేయండి.

---

### P0-6 — m.Stock redistribution / compliance (non-technical P0)

**Before selling subscriptions**, confirm m.Stock terms allow:

```
Market Data (m.Stock) → Your Platform → Paying Subscribers
```

**Risk:** Architecture can be perfect; **compliance can shut down the product**.

**Deliverable:** Written note in `docs/COMPLIANCE-MARKET-DATA-REDISTRIBUTION.md` (owner, date, Y/N/conditional).

---

### P0-7 — Options scope control (Phase 1 indices only)

**In scope for Platform chart migration (Phase 1):**

- NIFTY  
- BANKNIFTY  
- FINNIFTY  
- MIDCPNIFTY  

**Out of scope until `InstrumentCatalog` supports F&O entirely:**

- **Option premium charts** → **remain on `Legacy` data plane**  
- Do not block Day 4 on options worker parity (otherwise **Day 4 becomes Day 12**).

---

### P1 — Golden candle fixtures

Path: `backend/tests/TradeWithBeast.Tests/Fixtures/candles/` (or `tests/fixtures/candles/`).

| Fixture | Purpose |
|---------|---------|
| Full NIFTY session day | End-to-end shape |
| Partial / forming bar | Live tail merge |
| Post-15:30 freeze | Session boundary |

Pipeline: worker builder → Redis/Timescale DTO → API → `chart-display.pipeline.ts` (contract tests).

---

### P1 — Central NSE calendar

Single backend **`IMarketSessionCalendar`** (or extend `NseCashSession`) used by:

- Worker preload / session-day loads  
- API `stale` + live tail rules  
- Frontend reads **API flags**, not duplicate holiday tables long-term  

---

### P1 — Multi-tenant shared feed

**Document for subscribers:**

- **One** platform market feed → all users see the **same** index candles (fair, scalable).  
- **Per-user** Dhan trading — orders, positions, funds private.

Add to onboarding / FAQ — avoids “why is my NIFTY bar identical to everyone?” support noise.

---

### P1 — Timescale backup + restore drill

On first Timescale deploy:

1. Daily snapshot (volume or cloud backup).  
2. **One** restore drill to empty DB → verify chart API serves candles.  
3. One paragraph in `CONFIGURATION.md`: RPO/RTO for **Timescale** (Redis rebuild acceptable).

---

### P1 — Correlation IDs

- Client sends **`X-Correlation-Id`** on chart requests (UUID per navigation).  
- API + worker logs include same id.  
- Phase 0.6 latency debugging at 100 users becomes tractable.

---

### Safeguards vs architecture (summary)

| Covered by safeguards |
|---------------------|
| Rollback (`Chart:DataPlane`) |
| Data correctness (idempotent upsert, golden fixtures) |
| Performance proof (k6 → baseline doc) |
| Operations (headers, correlation, backup) |
| Commercial (redistribution review) |
| Scope discipline (indices first, options legacy) |

**English:** Further redesign is **likely harmful**. Next gains = **execution + measurement** (Phase 0.5 → Day 4 → Phase 0.6).

**తెలుగు:** డాక్యుమెంట్ **ఫ్రోజెన్** — ఇప్పుడు **అమలు** మాత్రమే.

---

## 6. Current application vs target (audit snapshot) | ప్రస్తుతం vs లక్ష్యం

*As of Phase 0 audit — **no new features**, facts only.*

### 6.1 Client & API

| Item | Current | Target gap |
|------|---------|------------|
| Desktop UI | `frontend/` — **Angular 19**, hash routes, Lightweight Charts | Package as Windows desktop; client **only** calls `/api` + SignalR |
| API | `backend/` — **ASP.NET Core**, port 45211 | Same host role; **must not** own sole broker WS long-term |
| SQLite | Trade history, users, ops | **Stays** for trading/ops short-term; **TimescaleDB** is **market-data plane** (can coexist) |

### 6.2 Chart history path (problem)

| Step | File / method |
|------|----------------|
| HTTP | `BoardController.GetChart` → `MockMarketService.ChartAsync` → `ChartAsyncCore` → `LoadBrokerIntradayCandlesAsync` |
| Dhan (often today) | `DhanReferenceFeed.GetBoardCandlesAsync` / `GetIntradayCandlesAsync` → Dhan `charts/intraday` |
| m.Stock (when not Dhan-only) | `MStockAuthClient.GetIntradayCandlesAsync` |
| Frontend | `board.service.ts` `chart()`; `app.component.ts` `loadChart`, `scheduleChartLoad` — often **fast → mid → full** |
| Risk | **Per-user/per-open** broker fan-out → **rate limit 805**, slow opens |

**తెలుగు:** ఇప్పుడు చార్ట్ చాలాసార్లు **బ్రోకర్ నుండే** వస్తోంది; లక్ష్యం **Redis/DB నుండి** మాత్రమే క్లయింట్‌కు ఇవ్వడం.

### 6.3 Caching today

| Kind | Location | Notes |
|------|----------|--------|
| Memory | `MockMarketService._chartResponseCache`, `DhanReferenceFeed._chartResponseCache` | ~3 min / slice; **per API instance** |
| Disk | `DhanIntradayDiskCache`, `IndexChartDiskCache` | JSON under `Data/` |
| Browser | `ChartPersistenceService` → `localStorage` `twb.chart.v2` | Must not be source of truth at scale |
| HTTP output cache | `ChartOutputCachePolicy` — 40s | Not a shared hot cache |
| **Redis** | **Not used** | Required for multi-instance &lt;10 ms |
| **TimescaleDB** | **Not used** for candles | Required for durability + broker outage |

### 6.4 WebSockets & live today

| Component | File | Role |
|-----------|------|------|
| Dhan WS | `DhanMarketDataWebSocketService` | In-process; ticks → `MockMarketService` |
| m.Stock WS | `MStockMarketDataWebSocketService` | In-process when not Dhan-replace mode |
| SignalR | `ChartLiveStreamService`, `chart-stream.service.ts` | Partial live; frontend still has **chart HTTP poll** fallback |
| Gap | WS + API in **same process** | Move WS ingest to **MarketDataWorker** |

### 6.5 Hosted workers today (`Program.cs`)

| Service | Purpose |
|---------|---------|
| `MockMarketService` | Board tick + charts (too much in one place) |
| `DhanBootstrapHostedService` | Quotes/zones — **no chart preload** |
| `DhanReferenceFeedHostedService` | Dhan reference maintenance |
| `MStockMarketDataWebSocketService` / `DhanMarketDataWebSocketService` | Broker WS **inside API** |
| `OptionChartLiveHostedService` | Option chart live |
| Trading / safety | Order polling, reconciliation, health monitors |

**Target:** Add **`MarketDataWorker`** (new exe) + **`ChartWarmup` / `ChartSyncWorker`** logic feeding Redis + TimescaleDB — not duplicate Dhan chart calls from every user action.

### 6.6 Trading (keep)

| Area | Current |
|------|---------|
| Dhan orders | Live execution path, `PHASE8-*` safety docs |
| Circuit breakers | `PHASE8-BROKER-CIRCUIT-BREAKER.md` |

**Locked:** Dhan remains **trading only** after refactor; chart plane reads **m.Stock-derived candles** from Redis/DB.

---

## 7. Implementation schedule | అమలు ప్లాన్

**Cadence:** Run **exactly** in order — **no skipping**, **no provider experiments**, **no Dhan chart history**:

```
Phase 0.5  →  Day 1  →  Day 2  →  Day 3  →  Day 4  →  Phase 0.6 (before Day 4 sign-off)
```

Each step ends with **written exit criteria**.

**Discipline:** Do not change providers. Do not redesign again. Do not reintroduce Dhan chart history.

---

### Phase 0.5 — Performance baseline (before Day 1) | పనితీరు బేస్‌లైన్

**Goal | లక్ష్యం:** Measure **today** so post-refactor success is **data**, not opinion.

**Symbols:** `NIFTY`, `BANKNIFTY`, `FINNIFTY`  
**Scenarios per symbol:**

| Scenario | How to measure |
|----------|----------------|
| **Cold load** | Clear server chart cache + browser `twb.chart.v2`; time from route/chart visible → first complete `depth=full` paint |
| **Warm load** | Same symbol within 5 min; cache warm (server and/or localStorage) |

**Record in** `docs/PERFORMANCE-BASELINE-PHASE0.5.md` (template committed — **fill with real numbers**):

| Symbol | Cold (s) | Warm (s) | Date | Notes |
|--------|----------|----------|------|-------|
| NIFTY | e.g. 5.8 | e.g. 1.2 | | |
| BANKNIFTY | e.g. 6.3 | | | |
| FINNIFTY | | | | |

**Also capture:** DevTools timing for `GET /api/board/chart/{name}` (fast/mid/full if still used), broker errors (805), bar count.

**After Day 4 target (prove success):**

| Symbol | Cold target | Warm target |
|--------|-------------|-------------|
| NIFTY | **&lt;2 s** (first time after deploy) | **&lt;0.8 s** |
| BANKNIFTY | same | same |
| FINNIFTY | same | same |

**తెలుగు:** రీఫాక్టర్ ముందు సమయాలు రాయండి — తర్వాత **0.7s** లాంటి ఫలితం నిరూపించడం సులభం.

**Exit criteria:**

- [ ] `PERFORMANCE-BASELINE-PHASE0.5.md` filled for 3 symbols × cold/warm
- [ ] k6 run recorded in baseline doc (`tests/perf/chart-load.js`) — p50/p95/p99 at VUs=10
- [ ] Team agrees baseline table is **frozen** reference for sprint review
- [ ] Monday Step 2 done: `backend/Services/MarketData/*` interfaces exist (no implementation)

---

### Phase 0.6 — Load test baseline (before Day 4 sign-off) | లోడ్ టెస్ట్

**Goal | లక్ష్యం:** Prove architecture before accepting Day 4 — **100 concurrent users** is enough to expose bad design (no 500-user test yet).

**When:** After Day 3 Redis/Timescale read path works and Day 4 worker preload has run — **before** final Day 4 sign-off.

**Scenario:**

| Concurrent users | Symbols opened simultaneously |
|------------------|-------------------------------|
| 10 | NIFTY, BANKNIFTY |
| 50 | NIFTY, BANKNIFTY |
| 100 | NIFTY, BANKNIFTY |

**Data state:** **Warm** — worker preloaded indices; Redis/Timescale populated (not cold broker).

**Measure:** chart load — API and/or end-to-end — report **p50, p95, p99** (milliseconds or seconds; be consistent).

**Success criterion:** **p95 &lt; 1 second** for warm chart load.

**Record in:** `docs/PERFORMANCE-BASELINE-PHASE0.5.md` → section **Phase 0.6**.

**తెలుగు:** 10 / 50 / 100 యూజర్లు ఒకేసారి NIFTY + BANKNIFTY — **p95 &lt; 1s** (warm).

**Exit criteria:**

- [ ] All three concurrency levels recorded with p50/p95/p99
- [ ] **p95 &lt; 1s** at 100 users warm, or documented exception + fix plan before sign-off
- [ ] No broker chart call storm on read path (metrics / logs)

---

### Day 1 — Phase 1: Architecture audit & boundaries

**Goal | లక్ష్యం:** Full map of broker touchpoints; freeze interfaces; **zero new features**.

**English tasks:**

1. Produce internal spreadsheet or checklist from §6 (all `GetChart` / `GetIntradayCandlesAsync` call sites).
2. Tag each call as **`Trading`**, **`Display-Legacy`**, or **`Must-Move-To-Worker`**.
3. Document config flags: `Dhan.ReplaceMStockBroker`, `PreferDhanForDisplay`, `UseDhanChartData` — plan to **stop using Dhan for display history** at scale (config migration in Phase 2, not Day 1 code).
4. Agree **symbol preload list:** `NIFTY`, `BANKNIFTY`, `FINNIFTY`, `MIDCPNIFTY`.
5. Confirm infrastructure: Redis + PostgreSQL/Timescale connection strings for Day 3 (local Docker acceptable).
6. **InstrumentCatalog** design doc: fields, migration from `IndexUniverse` + `DhanIndexMap` (trading IDs remain on Dhan path only).
7. **Prometheus:** add `prometheus-net` or OpenTelemetry exporter skeleton; define metric names from §5.1-D (can emit zeros until Day 3).

**తెలుగు పనులు:** బ్రోకర్ కాల్ చోట్లు లిస్ట్ చేయండి; ట్రేడింగ్ vs చార్ట్ వేరు చేయండి; Redis/DB డివ్ సెటప్ ధృవీకరించండి; **Catalog** + **metrics** ప్లాన్ చేయండి.

**Exit criteria:**

- [ ] Signed diagram (§3) in repo — this file counts as sign-off.
- [ ] Every chart API path traced to file+method (§6.2).
- [ ] No open “try Dhan/m.Stock for charts” tasks in sprint.
- [ ] `InstrumentCatalog` schema draft committed (markdown or SQL).
- [ ] `/metrics` returns 200 (even if minimal).

---

### Day 2 — Phase 2: `IChartHistoryProvider` refactor

**Goal | లక్ష్యం:** Single abstraction; **all chart loading** goes through one provider interface — implementation still may call legacy code **behind** the interface.

**English tasks:**

1. Extend existing **`backend/Services/MarketData/IChartHistoryProvider.cs`** (Monday Step 2 stub) with methods:
   - `GetHistoryAsync(symbol, interval, depth, CancellationToken)`
   - `GetLatestCandleAsync(symbol, interval, CancellationToken)` (for Redis later)
3. Implement **`LegacyCompositeChartHistoryProvider`** delegating to current `MockMarketService.ChartAsyncCore` path — **behavior unchanged** for users.
4. Change `BoardController.GetChart` to depend on **`IChartHistoryProvider` only**.
5. Unit tests: controller mocks provider; no broker in controller tests.

**తెలుగు:** చార్ట్ లోడింగ్ ఒక **`IChartHistoryProvider`** గుండా మాత్రమే; బయటకు ప్రవర్తన అలాగే ఉండాలి.

**Exit criteria:**

- [ ] No direct `MockMarketService.ChartAsync` from controllers except via provider.
- [ ] Existing chart tests / manual NIFTY smoke **unchanged** output.
- [ ] Interface documented in XML/comments — Redis implementation stub allowed (`NotImplemented` behind feature flag).

---

### Day 3 — Phase 3: Redis + TimescaleDB chart cache layer

**Goal | లక్ష్యం:** **Read path** serves candles from **Redis** (hot) then **Timescale** (warm); **write path** populated by worker/sync (Day 4), with manual seed acceptable for demo.

**English tasks:**

1. **TimescaleDB schema** (example):
   - `candles (symbol, interval, time timestamptz, o,h,l,c,v, source, PRIMARY KEY (symbol, interval, time))`
   - Hypertable on `time`; retention policy TBD (e.g. 90d intraday).
2. **Redis keys** (example):
   - `chart:{symbol}:{interval}:latest` → JSON candle
   - `chart:{symbol}:{interval}:series:recent` → last N bars for fast paint
   - `tick:{symbol}` → short TTL buffer (**30–60 min**) — see §5.1-B
3. Wire **`Chart:DataPlane`** (`Legacy` \| `Platform`) in `GetChart` — **mandatory** (§5.5 P0-1); default `Legacy`.
4. Implement **`RedisTimescaleChartHistoryProvider`** when `Platform`: read Redis → fallback Timescale.
5. Response headers **`X-Chart-Source`**, **`X-Chart-Data-Age`** (§5.5 P0-2).
6. Expose **`redis_hit_rate`** and **`chart_load_ms`** histogram on chart reads.
7. **Write API** (internal only): `ICandleStore.UpsertCandles` with **idempotent** PK (§5.5 P0-3) — worker only.
8. Timescale **backup + one restore drill** (§5.5 P1).
9. Remove reliance on **bundled JSON** / poisoned localStorage as authority (operator doc only until client stops trusting stale LS).
10. **Options charts** stay on **`Legacy`** plane until F&O catalog (§5.5 P0-7).

**తెలుగు:** Redis త్వరగా చూపిస్తుంది; Timescale శాశ్వతం; క్లయింట్ ఇంకా బ్రోకర్‌కు వెళ్లకుండా API నుండి చదువుతుంది.

**Exit criteria:**

- [ ] `Chart:DataPlane` switch tested: `Legacy` = unchanged behavior; `Platform` = Redis/Timescale path.
- [ ] `GET /api/board/chart/NIFTY?interval=5minute&depth=full` on **Platform** (**&lt;100 ms** p95 on LAN when warm).
- [ ] `X-Chart-Source` / `X-Chart-Data-Age` on chart responses.
- [ ] `CONFIGURATION.md` documents `Chart:DataPlane` rollback procedure.
- [ ] Migration script or docker-compose for Redis + Timescale committed.
- [ ] Restore drill completed once (Timescale).

---

### Day 4 — Phase 4 + 5: MarketDataWorker + SignalR push

**Goal | లక్ష్యం:** **m.Stock WebSocket** in **separate process**; candles → Redis + Timescale; desktop gets **push**; preload top indices at startup.

#### Phase 4 — `MarketDataWorker`

**English tasks:**

1. New project: `MarketDataWorker` (console exe).
2. Define **`IMarketDataFeed`** + **`MStockFeed`** (v1); stub **`FyersFeed`** optional empty impl behind config.
3. Resolve symbols via **`InstrumentCatalog`** only (no hardcoded token maps in worker).
4. Pipeline: **Tick → memory → build candle → Redis/Timescale**; append tick to Redis with **TTL 30–60 min** (§5.1-B).
5. **Upsert** candles to Timescale with PK `(symbol, interval, bar_time)` and OHLC merge rules (§5.5 P0-3).
6. On interval close: write candles; **publish** `candle:updated` on **Redis Pub/Sub** (future multi-API — §5.2).
7. Metrics: `ws_reconnects`, `candle_build_time` on worker `/metrics`.
8. **m.Stock credentials only in worker** — not API (§5.5 P0-4).
9. **Startup preload:** sequential load/hydrate **NIFTY, BANKNIFTY, FINNIFTY, MIDCPNIFTY** only (§5.5 P0-7).
10. Health endpoint or heartbeat file for ops.

**తెలుగు:** m.Stock WS **వేరు ప్రాసెస్**; క్యాండిల్స్ మాత్రమే నిల్వ; మార్కెట్ ఓపెన్‌కు ముందు ఇండెక్స్‌లు ప్రీలోడ్.

#### Phase 5 — SignalR realtime (no polling)

**English tasks:**

1. Hub method / topic: `CandleUpdated(symbol, interval, bar)` (and optional throttled LTP).
2. API subscribes to worker **Redis Pub/Sub** → **aggregate 250–500 ms** per symbol before `Clients.Group(...)` push (§5.1-E).
3. Track **`signalr_connections`** and push batch size in metrics.
4. Frontend: `ChartLiveCoordinator` / `chart-stream.service.ts` — on push, call chart `update()` not full `loadChart`.
5. Disable or greatly reduce `interval(chartRefreshSec)` HTTP poll when `chartStreamReceiving` and provider is Redis-backed (feature flag).

**Exit criteria:**

- [ ] Stopping worker stops **new** live bars but API still returns **last candles** from Timescale.
- [ ] Stopping API does **not** kill worker; restarting API restores SignalR.
- [ ] Demo: 3 desktop clients open NIFTY at once → **one** m.Stock WS path (worker), charts sub-second after preload.
- [ ] Dhan order placement smoke test **unchanged**.
- [ ] Re-run Phase 0.5 matrix — document **before vs after** in `PERFORMANCE-BASELINE-PHASE0.5.md`.
- [ ] **Phase 0.6** load test complete — **p95 &lt; 1s** warm at 100 users (§ Phase 0.6).

**తెలుగు:** SignalR తో కొత్త క్యాండిల్; HTTP పోలింగ్ తగ్గించండి; Dhan ఆర్డర్లు ఇప్పటిలా పని చేయాలి; **Phase 0.6** తప్పనిసరి.

---

## 8. Dependency & reuse map (for implementers) | పునర్వినియోగం

When building **ChartSyncWorker** / **MarketDataWorker**, reuse (do not rewrite):

| Asset | File |
|-------|------|
| Session calendar | `NseCashSession`, `chart-ui.util.ts` / `market-session.util.ts` |
| Bar merge/sanitize | `ChartSessionMerger`, `ChartBarSanitizer`, `IntradayBarGuard` |
| DTOs | Chart models in `Models/` |
| Live hub | `ChartLiveStreamService` |
| m.Stock WS | `MStockMarketDataWebSocketService` (extract to worker) |
| Symbol resolution | **`InstrumentCatalog`** (new); migrate from `IndexUniverse`, `DhanIndexMap` (Dhan IDs **trading only**) |
| Feed plug-in | **`IMarketDataFeed`** ← extract patterns from `MStockMarketDataWebSocketService` |

**Do not reuse as long-term chart source:** `IndexBundledChartSeed`, scaled fake OHLC, Dhan `charts/intraday` for **multi-tenant display**.

---

## 9. What stays frozen during 4 days | ఈ నాలుగు రోజుల్లో మార్చరాదు

- **No** client → broker connections.
- **No** switching chart provider experiments (no “try Dhan again for charts”).
- **No** storing every tick in TimescaleDB (Redis **30–60 min** tick buffer only).
- **No** SignalR per-tick push without **250–500 ms** aggregation.
- **No** merging MarketDataWorker into API process.
- **Dhan** scope: trading only (unless emergency fallback flag explicitly approved in writing).

---

## 10. Success metrics | విజయ మాపకాలు

| Metric | Target |
|--------|--------|
| Chart open (preloaded symbol, warm) | **&lt;1 s** |
| Chart read from API (Redis hit) | **&lt;100 ms** p95 |
| Live update latency | **&lt;500 ms** worker → desktop (market hours) |
| Broker chart calls per NIFTY user | **→ 0** on read path |
| Monday 9:15 load test (simulated 100 clients) | API stable; worker queue bounded |
| Phase 0.5 vs Day 4 | NIFTY warm **≥5× faster** than baseline (e.g. 5.8s → **&lt;0.8s**) |
| Phase 0.6 @ 100 users warm | Chart load **p95 &lt; 1 s** |
| `redis_hit_rate` (warm path) | **&gt;90%** during market hours after preload |
| Metrics | All five from §5.1-D visible on `/metrics` |
| Redis vs Timescale | Redis loss → rebuild; Timescale = authoritative candles (§5.3) |

---

## 11. References in this repo | సంబంధిత ఫైల్స్

| Doc | Use |
|-----|-----|
| `ARCHITECTURE.md` | Original board + m.Stock diagram (historical) |
| `docs/SCALABILITY-ROADMAP.md` | Redis / multi-instance notes |
| `docs/CHART-DISPLAY-PIPELINE.md` | Frontend display rules |
| `docs/CHART-SESSION-LIVE.md` | IST session rules |
| `docs/MIGRATION-MSTOCK-TO-DHAN.md` | **Do not** reverse into client→Dhan charts |
| `docs/PHASE8-TRADING-EXECUTION-SAFETY-DESIGN.md` | Keep trading safety while refactoring data plane |
| `docs/PERFORMANCE-BASELINE-PHASE0.5.md` | Phase 0.5 single-user + Phase 0.6 load test |
| `docs/COMPLIANCE-MARKET-DATA-REDISTRIBUTION.md` | P0 before paid launch |
| `tests/perf/chart-load.js` | k6 p50/p95/p99 — every release |
| `tests/perf/README.md` | How to run baselines |
| `backend/Services/MarketData/README.md` | Interface boundaries (Monday Step 2) |
| `backend/appsettings.json` → `Chart:DataPlane` | Default **`Legacy`** until Platform proven |

---

## 12. Architect final verdict | చివరి తీర్పు

| Dimension | Score / status |
|-----------|----------------|
| **Architecture overall** | **9.2 / 10** |
| Scalability | Approved |
| Maintainability | Approved |
| Commercial SaaS readiness | Approved |
| Latency strategy | Approved |
| Broker independence | Approved |
| Execution plan | Approved |
| **Production safeguards (§5.5)** | Approved — rollback, correctness, k6, compliance, options scope |
| **Remaining risk** | **Disciplined execution only** — not more design |

**Frozen scope:** broker isolation, worker isolation, Redis/Timescale, SignalR, feed abstraction, catalog, metrics, phased rollout **plus** safeguards (kill switch, idempotent writes, headers, k6, legal checklist).

**English:** Signing this document means **build the plan**, not debate providers again.

**తెలుగు:** ఇక మరింత డిజైన్ కాదు — **Phase 0.5 → Day 4 + Phase 0.6** నిజంగా అమలు చేయండి.

---

## 13. Sign-off block | అంగీకారం

| Role | Decision | Date |
|------|----------|------|
| Product / Architect | Final stack §3: **IMarketDataFeed, InstrumentCatalog, Redis+tick TTL, Timescale, metrics, SignalR aggregate, worker≠API, Dhan=trade only** | ________ |
| Engineering lead | **Phase 0.5** + 4-day plan accepted | ________ |
| Notes | Desktop = Angular now; WPF/WebView2 host allowed later without changing §3; FyersFeed = future only | ________ |

---

**English closing:** v1 production architecture is **locked** (§12). **Monday:** baseline → `MarketData/` interfaces → Day 1 audit. **Finish:** Day 4 + **Phase 0.6** (p95 &lt; 1s @ 100 users warm). **Redis = speed; TimescaleDB = truth** (§5.3). Chart outages must **not** block Dhan orders.

**తెలుగు ముగింపు:** **Phase 0.5** → **Day 1–4** → **Phase 0.6** — క్రమం మార్చవద్దు. **Redis వేగం, TimescaleDB నిజం.**