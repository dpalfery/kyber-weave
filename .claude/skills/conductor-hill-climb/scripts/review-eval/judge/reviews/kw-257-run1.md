## FAILURES

- **Major — `dash/web/src/lib/kyberApi.ts:788`:** Inspecting a finding does not persist its prediction in the normal web dashboard. The dashboard constructs a default bridge (`dash/src/cli/web.ts:235`), which opens the database read-only (`dash/src/server/bridge.ts:1102`). The bridge catches the failed write and still returns success (`bridge.ts:2784`).
- **Major — `dash/web/src/components/analysis/CalibrationSummary.tsx:113`:** Compare does not score predictions as instructed. Compare only fetches a comparison (`dash/web/src/pages/CompareRuns.tsx:318`); `scorePredictionAgainstPair` has no production caller. The advertised calibration path cannot populate the curve.
- **Major — `dash/web/src/pages/FindingDetail.tsx:83`:** On a writable injected bridge, reopening a finding replaces its deterministic prediction with a pending record. `INSERT OR REPLACE` clears any existing comparison, observed delta, and score (`dash/src/canon/store.ts:2393`), destroying calibration history.
- **Major — `dash/src/server/routes.ts:187`:** A successful count with no rows is indistinguishable from a failed count. If a stale rollup says five runs but the live run table is empty, the header still reports five while `/runs` returns none. The same applies to sessions.
- **Minor — `dash/src/server/routes.ts:193`:** Replacing `sampleCount` with session count changes its contract: the rollup defines it as the maximum of sessions, runs, and executions (`dash/src/canon/harnesses.ts:329`). API consumers receive a different sample figure from the underlying scorecard.
- **Minor — `dash/web/src/App.tsx:75`:** After opening Compare and clicking Sessions, the Sessions content retains the heading “Compare”: the click changes `section` without resetting the compare location (`App.tsx:511`).
- **Minor — `dash/web/src/components/AgentSessionDashboard.tsx:705`:** Opening a session still displays its raw synthesized label. The row formatter is not used in the dashboard header; the label comes directly from the first record (`dash/src/canon/sessions.ts:692`).
- **Minor — `dash/web/src/lib/labels.ts:125`:** A duration such as 119,999 ms renders `1m 60s`, rather than `2m 0s`.

## CHECKED

- EPERM copy falls back to read/write: **holds** — `dash/src/ingest/sqlite.ts:265`.
- Optional missing sidecar remains optional: **holds** — `dash/src/ingest/sqlite.ts:275`.
- Existing fingerprint check still guards publication: **holds** — `dash/src/ingest/sqlite.ts:369`.
- Help exits without rethrowing Commander’s help error: **holds** — `dash/src/cli/report.ts:220`.
- Live sessions override a nonempty matching harness count: **holds** — `dash/src/server/routes.ts:187`.
- Empty live counts replace stale counts: **BROKEN** — `dash/src/server/routes.ts:187`.
- Sample count preserves its established meaning: **BROKEN** — `dash/src/server/routes.ts:193`.
- Harness list and detail apply the same overlay: **holds** — `dash/src/server/routes.ts:793,839`.
- Harness header displays served session and run counts: **holds** — `dash/web/src/pages/HarnessDetail.tsx:180`.
- Matrix labels served session counts as sessions: **holds** — `dash/web/src/components/analysis/ScorecardMatrix.tsx:397`.
- Context Doctor passes session counts to the matrix: **holds** — `dash/web/src/pages/ContextDoctor.tsx:770`.
- Overflow pressure remains visible while bars cap: **holds** — `dash/web/src/components/analysis/ContextPressureStrip.tsx:63`.
- Hygiene overflow displays as a percentage: **holds** — `dash/web/src/components/analysis/Scorecard.tsx:112`.
- Zero duration displays as unmeasured: **holds** — `dash/web/src/lib/labels.ts:121`.
- Rounded duration carries into the next minute: **BROKEN** — `dash/web/src/lib/labels.ts:125`.
- Timeline duration and span labels use shared formatters: **holds** — `dash/web/src/components/analysis/TimelineView.tsx:68,93`.
- Session rows format synthetic identities: **holds** — `dash/web/src/components/ContextExplorer.tsx:94`.
- Session detail hides the same synthetic label: **BROKEN** — `dash/web/src/components/AgentSessionDashboard.tsx:705`.
- Spine views receive distinct headings and keys: **holds** — `dash/web/src/App.tsx:79,552`.
- Sessions heading wins after leaving Compare: **BROKEN** — `dash/web/src/App.tsx:75,511`.
- Inspecting a finding persists its prediction in the normal dashboard: **BROKEN** — `dash/web/src/lib/kyberApi.ts:788`.
- Re-inspection preserves scored predictions on writable bridges: **BROKEN** — `dash/web/src/pages/FindingDetail.tsx:83`.
- Comparing runs scores pending predictions: **BROKEN** — `dash/web/src/pages/CompareRuns.tsx:318`.

**GAPS:** Read-only review; commands and tests could not run. CodeGraph and documentation MCP tools were unavailable, so documentation was read from the index.
