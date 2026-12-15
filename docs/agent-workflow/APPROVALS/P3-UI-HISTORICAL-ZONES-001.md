# Approval: P3-UI-HISTORICAL-ZONES-001

- **decision:** APPROVED
- **spec_summary:** The feature is architecturally approved as a read-only extension of the platform market-data plane. The final review verified that the query requires all 375 distinct one-minute buckets inside 09:15–15:30 IST, uses only the explicit `minute` interval, orders prior stored sessions across calendar gaps, and excludes partial sessions; zone derivation reuses `ZoneOhlcConsistency`; historical zone/viewport selection is extracted into a focused, tested chart policy module; and request cancellation now propagates through the store and controller.
- **files_in_scope:**
  - `backend/Services/MarketData/ICandleStore.cs`
  - `backend/Services/MarketData/TimescaleCandleStore.cs`
  - `backend/Services/HistoricalZoneCalculator.cs`
  - `backend/Models/BoardDtos.cs`
  - `backend/Controllers/BoardController.cs`
  - `backend/tests/TradeWithBeast.Tests/Services/HistoricalZoneCalculatorTests.cs`
  - `frontend/src/app/core/board.models.ts`
  - `frontend/src/app/core/board.service.ts`
  - `frontend/src/app/core/board.service.spec.ts`
  - `frontend/src/app/app.component.ts`
  - `frontend/src/app/app.component.html`
  - `frontend/src/app/app.component.scss`
- **acceptance_criteria:**
  - Read only from the platform-owned Timescale candle store; no broker API, Dhan history, synthetic/bundled OHLC, localStorage authority, or write/backfill side effect is permitted.
  - Return zones only when the selected trade date and both prior trading sessions are demonstrably complete NSE cash sessions.
  - Restrict aggregation to the 09:15–15:30 IST cash-session window and use one explicit, supported interval policy. Do not select an interval merely because it has the largest row count.
  - Reject or mark unavailable a currently forming session; the endpoint must not describe partial rows as a complete stored session.
  - Reuse the existing `ZoneOhlcConsistency` zone-input/validation rules, or document and test why a separate calculator remains behaviorally identical.
  - Keep controller orchestration thin. The database/session-completeness policy belongs behind a market-data/domain service boundary, not in UI or controller assumptions.
  - Move historical zone visibility and historical-date viewport behavior into the chart display/session pipeline (with focused pipeline tests), as required by `docs/CHART-DISPLAY-PIPELINE.md` and `docs/CHART-SESSION-LIVE.md`.
  - Preserve live-zone restoration, symbol-switch race protection, option exclusion, and API-only client access.
- **required_tests:**
  - `HistoricalZoneCalculator` formula tests, including invalid OHLC and fewer than three valid sessions.
  - Timescale integration tests proving 09:15–15:30 filtering, partial-session rejection, duplicate/mixed interval behavior, weekend/holiday gaps, and ordered prior trading sessions.
  - Controller tests for malformed date, future date, forming/current session, unknown/blank symbol, insufficient history, cancellation, and successful response.
  - Frontend service test for URL encoding and date query.
  - Chart display pipeline/component tests for overlay application, clearing to live zones, symbol change, stale response suppression, absent selected-date candles, and option charts.
  - Backend build/test and Angular test/build must pass; the existing SCSS budget warning is non-blocking but must not worsen.
- **dependencies:**
  - Locked architecture: `docs/PHASE0-LOCKED-ARCHITECTURE-AND-IMPLEMENTATION.md`
  - Chart rules: `docs/CHART-DISPLAY-PIPELINE.md`
  - Session rules: `docs/CHART-SESSION-LIVE.md`
  - Existing platform candle schema and `ZoneOhlcConsistency`
- **security_notes:**
  - The diff introduces no credential handling and no browser-to-broker access.
  - Keep SQL parameterized and bound the session count, as the current store implementation does.
  - Validate the symbol as a supported catalog/application symbol before querying; do not expose arbitrary high-cardinality Timescale scans.
  - Apply the repository's normal API authorization/subscription policy if board data is not intentionally public; this diff adds no endpoint-specific authorization evidence.
- **rollback:** Remove the historical-zone route/DTO/calculator/store read method and Angular selector/overlay additions. This is read-only and has no schema migration or persisted client state, so rollback requires no data repair.
- **approved_by:** architecture-agent
- **approved_at:** 2026-12-15T13:31:00+05:30

## Review evidence

- Re-inspected the complete current uncommitted diff, including all untracked historical-zone implementation and test files.
- `TimescaleCandleStore.ReadSessionOhlcAsync` is parameterized, bounded, fixed to the `minute` interval, restricted to 09:15 inclusive through 15:30 exclusive IST, and requires 375 distinct minute buckets. With exactly 375 possible buckets in that window, the completeness predicate proves every cash-session minute is present.
- `HistoricalZoneCalculator` constructs inputs through `ZoneOhlcConsistency.BuildFromSessions` and rejects them through `ZoneOhlcConsistency.Verify` before returning formula output.
- `chart-historical-zone.pipeline.ts` owns historical/live zone selection and selected-session logical-range extraction. Its focused tests cover historical overlay, clearing to live zones, symbol mismatch/stale data, selected-date range/absence, and option-style zone exclusion.
- `dotnet test backend/tests/TradeWithBeast.Tests/TradeWithBeast.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~HistoricalZoneCalculatorTests|FullyQualifiedName~BoardHistoricalZonesControllerTests|FullyQualifiedName~Historical_sessions_require_all_375"`: PASS, 6/6, 0 skipped.
- `npm test -- --watch=false --include=src/app/core/board.service.spec.ts --include=src/app/core/chart-historical-zone.pipeline.spec.ts`: PASS, 13/13.
- `npm run build`: PASS with the existing `app.component.scss` budget warning (185.42 kB against 128.00 kB).
- `git diff --check`: PASS.
- Prior operator evidence reports the endpoint returned the expected NIFTY values for 2026-12-14 against real Timescale data.
- Final architecture rerun: targeted backend PASS, 10/10; targeted frontend PASS, 14/14; Angular production build PASS; `git diff --check` PASS.
- Validation PASS: `docs/agent-workflow/VALIDATION-REPORTS/P3-UI-HISTORICAL-ZONES-001.md`.

## Resolved prior blockers

1. `TimescaleCandleStore.ReadSessionOhlcAsync` now excludes `OperationCanceledException` from its availability fallback, so cancellation propagates instead of becoming `404 Not Found`.
2. `Historical_session_read_propagates_cancellation` and `BoardHistoricalZonesControllerTests.Propagates_request_cancellation` both pass.
3. The linked validation report records PASS with no remaining technical validation gap.

## final_signoff

- **status:** GRANTED
- **final_approval:** true
- **reason:** All acceptance criteria are satisfied, all prior blockers including store cancellation propagation are resolved, the focused backend and frontend suites pass, the Angular production build passes, diff/lint checks are clean, and linked validation evidence records PASS.
- **signed_off_by:** architecture-agent
- **signed_off_at:** 2026-12-15T13:31:00+05:30

## Proposed TASK-REGISTER update

`P3-UI-HISTORICAL-ZONES-001` remains absent from `TASK-REGISTER.json`. The orchestrator may register it with `status: APPROVED`, `implementation_status: COMPLETE`, `testing_status: PASS`, `validation_status: PASS`, this document as `architecture_approval`, this document's `#final_signoff` as `final_approval`, and the implementation/test/validation reports as evidence links.
