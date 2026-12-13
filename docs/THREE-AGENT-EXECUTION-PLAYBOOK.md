# Three-agent execution playbook

**Purpose:** Ship Phase 0.5 → Day 4 **as fast as possible**, with **no hallucination** — each phase **finishes and is verified** before the next starts.  
**Not a 4-day calendar rule:** phases run **back-to-back** when gates pass.

**Frozen sources (do not redesign):**

- `PHASE0-LOCKED-ARCHITECTURE-AND-IMPLEMENTATION.md`
- `PRODUCTION-SLO.md`
- `DAY-1-COMPLETE-CHECKLIST.md` / `DAY-1-TOMORROW-RUNBOOK.md`
- `CHART-DATA-FLOW-AUDIT.md`
- `PERFORMANCE-BASELINE-PHASE0.5.md`

---

## The three agents (roles)

| Agent | Role | Must read | Must produce |
|-------|------|-----------|--------------|
| **Agent A — Analyst** | Scope, requirements, acceptance criteria for **one phase only** | Frozen docs + prior phase sign-off | Phase brief + checklist (pass/fail) |
| **Agent B — Builder** | Code/config **only** within Agent A brief | Phase brief, audit doc, interfaces | PR-sized diff, no scope creep |
| **Agent C — Verifier** | Tests, k6, manual steps, `/metrics`, golden tests | SLO + phase exit criteria | Test report → **sign-off or block** |

**Cycle:** A → B → C → A (sign-off) → next phase.

```mermaid
flowchart LR
  A[Agent A Analyst] --> B[Agent B Builder]
  B --> C[Agent C Verifier]
  C -->|PASS| A2[Agent A next phase]
  C -->|FAIL| B
```

**In Cursor:** Use **three separate agent chats** (or Tasks) with the prompts below. **Never** let Builder start until Analyst posted the phase brief. **Never** advance phase until Verifier posted **PASS**.

---

## Agent A — prompt template (paste at start of chat)

```
You are Agent A (Analyst). Do NOT write production code.

Read:
- docs/PHASE0-LOCKED-ARCHITECTURE-AND-IMPLEMENTATION.md (frozen)
- docs/PRODUCTION-SLO.md
- Phase-specific: DAY-1-COMPLETE-CHECKLIST, CHART-DATA-FLOW-AUDIT, etc.

Phase: [Phase 0.5 | Day 1 | Day 2 | Day 3 | Day 4 | Phase 0.6]

Output:
1. Exact deliverables (files/methods)
2. Out of scope (explicit NO list)
3. Acceptance checklist (measurable)
4. Handoff to Agent B (ordered tasks, max 5-8 items)

Do not expand architecture. If unclear, cite doc section — do not invent.
```

---

## Agent B — prompt template

```
You are Agent B (Builder). Implement ONLY Agent A's brief for phase [X].

Rules:
- Minimal diff; match repo conventions
- No Redis/Timescale/Worker on Day 1
- No Dhan chart history for Platform path
- Chart:DataPlane default Legacy until Day 3 gate
- Run build/tests for touched projects

Do not mark phase complete. Hand off to Agent C with: files changed, how to verify.
```

---

## Agent C — prompt template

```
You are Agent C (Verifier). Do NOT implement features unless fixing a test failure.

Run:
- dotnet test (relevant suites)
- k6 per tests/perf/README.md when phase requires
- curl /metrics, chart API smoke
- Golden tests when phase includes IntradayTickBuilder

Compare results to PRODUCTION-SLO.md and phase checklist.

Output: PASS or FAIL with evidence (numbers, logs).
On PASS: message for Agent A to open next phase.
On FAIL: exact fix list for Agent B only.
```

---

## Phase sequence (what each cycle ships)

| Phase | Agent A scopes | Agent B builds | Agent C verifies |
|-------|----------------|----------------|----------------|
| **0.5** | Baseline only | *(optional: none)* | k6 × 3 symbols; cold/warm doc filled; commit |
| **Day 1** | Audit sign-off, metrics | `/metrics` restart, audit tags, optional golden test | Checklist in `DAY-1-COMPLETE-CHECKLIST.md` all ✅ |
| **Day 2** | `IChartHistoryProvider` | Wire controller; Legacy provider | Board chart tests; behavior unchanged |
| **Day 3** | Redis/Timescale + DataPlane + headers | Platform provider behind flag | p95 LAN; Legacy rollback; no broker on Platform read |
| **Day 4** | Worker + preload + SignalR aggregate | `MarketDataWorker`, idempotent upsert | 3 clients 1 WS; Dhan orders smoke |
| **0.6** | Load test scope | *(none if Day 4 done)* | 10/50/100 VUs; p95 &lt; 1s warm |

**Gate rule:** Phase N+1 starts only when Agent C wrote **PASS for phase N** in `docs/PHASE-EXECUTION-LOG.md` (see below).

---

## Execution log (single source of truth)

Create one row per phase in `docs/PHASE-EXECUTION-LOG.md`:

| Phase | Analyst sign-off | Builder commit | Verifier PASS date | Notes |
|-------|------------------|----------------|--------------------|-------|
| 0.5 | | | | |
| Day 1 | | | | |
| … | | | | |

---

## Speed rules (no wasted time)

1. **One phase per Builder session** — no “while we’re here” Redis on Day 1.  
2. **Golden candle tests before Redis writes** (Day 2–3 boundary).  
3. **SLO filter:** latency, correctness, scalability only (`PRODUCTION-SLO.md`).  
4. **Rollback:** `Chart:DataPlane=Legacy` always works after Day 3.  
5. **Options:** Legacy until `InstrumentCatalog` F&O — not on critical path.

---

## తెలుగులో — మనం ఏం చేయబోతున్నాం (సంక్షిప్తం)

**మీ అవసరం గుర్తున్నది:** చార్ట్‌లు బ్రోకర్‌కు నేరుగా వెళ్లకూడదు; **m.Stock** worker ద్వారా; **Dhan** కేవలం ట్రేడింగ్; **Redis** వేగం; **Timescale** నిజమైన క్యాండిల్స్; **SignalR** లైవ్; 500+ users స్కేల్. ఆర్కిటెక్చర్ **మార్చము** — ఇప్పుడు **అమలు + టెస్ట్** మాత్రమే.

**మూడు ఏజెంట్‌ల సైకిల్ (ప్రతి దశకు ఒకసారి):**

1. **Agent A (విశ్లేషకుడు)** — డాక్యుమెంట్ చదివి, “ఈ దశలో ఏం చేయాలి / ఏం చేయకూడదు” అని క్లియర్ చెక్‌లిస్ట్ ఇస్తాడు. కోడ్ రాడు.  
2. **Agent B (ఇంప్లిమెంటర్)** — A చెప్పినది మాత్రమే కోడ్ చేస్తాడు. అదనపు ఫీచర్‌లు, Redis/Worker అవసరం లేని రోజుల్లో వాటిని తൊలగిస్తాడు.  
3. **Agent C (టెస్టర్)** — build, unit tests, k6, `/metrics`, golden క్యాండిల్ టెస్ట్ — నిజ సంఖ్యలు తో **PASS/FAIL**. FAIL అయితే B కు తిరిగి పంపుతాడు; PASS అయితే తదుపరి దశకు A తెరుస్తాడు.

**దశల క్రమం (రోజులు కాక — ముందు దశ పూర్తి అయిన తర్వాతే తర్వాతి):**

| దశ | పని |
|----|------|
| **0.5** | NIFTY/BANKNIFTY/FINNIFTY — k6 + cold/warm సమయాలు రాసి baseline ఫైల్ నింపడం |
| **Day 1** | చార్ట్ ఫ్లో audit పూర్తి, `/metrics` పని, golden స్ట్రాటజీ — **ఇంఫ్రా లేదు** |
| **Day 2** | `IChartHistoryProvider` — ప్రవర్తన మారకుండా |
| **Day 3** | Redis + Timescale + `Chart:DataPlane` + headers |
| **Day 4** | MarketDataWorker, preload, SignalR |
| **0.6** | 100 users load test — p95 &lt; 1s |

**గురుతు:** “4 రోజులు” అంటే క్యాలెండర్ బంధన కాదు — **మొదటి దశ 100% పని + టెస్ట్ పాస్** అయిన తర్వాతే రెండో దశ. అలాగే మూడు, నాలుగు ముగిస్తాం; చివరికి SLO (`PRODUCTION-SLO.md`) తో ధృవీకరిస్తాం.

**మీరు Cursorలో:** ప్రతి దశకు వేరు chat — ముందుగా **Agent A prompt**, తర్వాత **B**, తర్వాత **C**. `PHASE-EXECUTION-LOG.md` లో PASS రాసిన తర్వాతే ముందుకు.

**ముగింపు:** ఇది సరైన ఆర్కిటెక్చర్ + సరైన అమలు; హాల్యూసినేషన్ లేకుండా, ప్రతి దశ verified — అప్పుడు మాత్రమే completed గా మార్క్ చేస్తాం.

---

## What you do next (one action)

Open **Agent A** chat with phase **0.5**, get the brief, then either you or **Agent B** run tomorrow runbook (`DAY-1-TOMORROW-RUNBOOK.md`), then **Agent C** fills baseline + `PHASE-EXECUTION-LOG.md` row **PASS**.