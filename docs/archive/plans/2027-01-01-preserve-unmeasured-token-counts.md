---
id: plans/2027-01-01-preserve-unmeasured-token-counts
title: Preserve unmeasured token counts
doc-type: plan
status: archived
component: KyberDash
owner: dpalfery
last-reviewed: 2027-01-02
task-file: none
documentation-impact: extends-component
impact-components:
  - KyberDash
---

# Preserve unmeasured token counts

Status: Completed
Date: 2027-01-01
Goal: Keep absent, invalid, and measured-zero token counters distinct from OTLP collection through the canonical store and the API and UI, and stop inventing 1970 timestamps or zero durations on that same path.

## Request

GitHub issue 686: KyberDash stores absent token counters as measured zeros. Current code on `main` (`dc1b8c26`) still does this. The relational store already treats a missing `record_token_count` row as not measured, and a zero-valued row as a measured zero. The collectors still write the zeros.

- **R1.** A record whose source sent no token counters writes no token rows. A counter-less Claude or Droid `llm.invoke` span is the acceptance case.
- **R2.** A measured zero stays a stored zero. Absence, invalid, and measured zero remain three different outcomes.
- **R3.** A negative counter is an ingest problem. Collectors do not clamp it to zero.
- **R4.** A class the source omitted stays omitted even when a sibling class was reported. Collectors do not fill the omitted class with zero.
- **R5.** Every OTLP span mapper and the OTLP log mapper follow R1–R4, with a test per mapper. File mappers that already write no token rows stay as they are.
- **R6.** After store and hydration, the API and UI show a counter-less Claude or Droid llm span as not measurable, never `0`.
- **R7.** On this same OTLP and adapter path, a missing timestamp or duration stays unset. Collectors do not stamp `1970-01-01` or duration `0`. Broader cross-mapper import-time fallbacks stay in issue 713.
- **R8.** Pricing invention (issues 684 and 685) and nested identity redaction (issue 934) stay out of this change.
- **R9.** Tests use synthetic fixtures only.

## Decisions

| ID | Decision | Options considered | Why |
| --- | --- | --- | --- |
| D1 | Absence is an empty `CollectedRecord.Tokens` list. A measured zero is a row whose count is `0`. | Keep writing four zero rows and mark measurability; add a nullable count on each row. | ADR 0090 already says a value not reported has no row, and presence of the child row is the signal. The store read path already distinguishes the two. |
| D2 | Each OTLP span mapper returns no usage when the span has no counters, including `llm.invoke`. | Keep the current `llm.invoke` exception that fills missing counters with zero. | That exception is the remaining cause of measured zeros on Claude and Droid model calls. |
| D3 | `OtlpSpanMapperCore` writes a token row only for a class the span reported, after convention conversion. It does not clamp with `Math.Max(0, …)`. | Write all four classes whenever any counter is present; clamp negatives. | Filling omitted siblings with zero recreates R4. Negatives already become `TOKEN_NEGATIVE_*` problems in `MapSpans`; clamping would hide a missed validation. |
| D4 | The OTLP log mapper writes token rows only for classes present on the log or declared measured by the adapter. It does not copy the adapter's default zeros. | Rewrite every harness adapter's `ReadCounter` default first. | Logs still normalize through `CanonAdapters`, whose `ReadCounter` returns `0` for a missing key. The log mapper is the collector boundary that writes `CollectedRecord`. |
| D5 | Hydration and `GetSpanAttributes` must not turn a missing token row back into `0` on the API. Session turn figures already return null for a missing class. | Leave hydration zeros and rely on session figures only. | `GetSpanAttributes` serializes hydrated `TokenUsage`, and the current hydration test pins missing counts to zero. Issue 686 requires the API, not only the store. |
| D6 | An OTLP span with no parseable start time is an ingest problem, matching logs. A missing duration stays `ReportedDurationMs = null`. `CanonAdapters.BaseRecord` stops defaulting timestamp to 1970 and duration to 0. | Make `CollectedRecord.StartedAt` nullable and change the schema. | Schema `record.started_at_utc` is required. Nullable start times across every mapper are issue 713. Rejecting an untimed OTLP span is the scoped 686 fix for the 1970 default. |
| D7 | Do not change Kilo, Devin, or Cursor import-time fallbacks, invented prices, default model ids, or nested redaction. | Fold those audits into this change. | Those are issues 713, 684, 685, and 934. |

## Design harvest

| ID | Fact | Target |
| --- | --- | --- |
| H1 | A harness counter that was not reported writes no `record_token_count` row. A reported zero writes a row with count `0`. A negative counter is an ingest problem and writes no record. | `docs/dash/architecture.md` |
| H2 | OTLP span and log collectors apply H1 per token class. An omitted sibling class stays omitted. | `docs/dash/architecture.md` |
| H3 | Session and span API figures stay null when no token row exists. The UI renders that as not measured, never `0`. | `docs/dash/architecture.md` |
| H4 | An OTLP span with no parseable start time is rejected as a problem. A missing duration stays null. Collectors on this path do not stamp 1970 or duration 0. | `docs/dash/architecture.md` |
| H5 | Field-register notes that a counter-less OTLP llm span stores no token rows. | `docs/dash/field-register.md` |

## Tasks

- [x] 1. Add failing mapper tests for a counter-less llm span, a measured zero, a partial counter set, and a negative counter, in `ClaudeSpanMapperTests`, `DroidPiSpanMapperTests`, `CodexSpanMapperTests`, `CopilotSpanMapperTests`, `AntigravityOpenCodeSpanMapperTests`, and `OtlpLogMapperTests`. Add a failing `OtlpSpanMapperCoreTests` case that a missing start time is a problem, not 1970. Add a failing hydration/API test that a stored record with no token rows does not serialize zeros.
- [x] 2. Change each OTLP span mapper's `TryBuildTokenUsage` so no counters means no usage, including `llm.invoke`. Convert only reported classes.
- [x] 3. Change `OtlpSpanMapperCore.MapNative` to write rows only for reported classes and to stop clamping. Reject a span whose start time cannot be parsed.
- [x] 4. Change `OtlpLogMapper.ToCollectedRecord` to write rows only for present classes, without `Math.Max` clamps. Stop `CanonAdapters.BaseRecord` inventing tokens, duration 0, and the 1970 timestamp on the log path.
- [x] 5. Change `CanonRecordHydration` and `KyberBridgeEngine.GetSpanAttributes` so missing token rows stay absent on the API. Keep session figure reads as they are if they already return null.
- [x] 6. Run the touched test classes, dash format/build as needed, and the declared review gates for the changed files.

## Test plan

- Mapper unit tests listed in task 1, synthetic OTLP JSON or in-memory spans.
- `CanonRecordHydrationTests` for absent versus measured zero.
- An application or data test that writes a counter-less Claude or Droid llm record and reads session figures or span attributes: totals and token fields are null, not 0.
- Existing negative-token problem tests stay green.
- UI: existing `fmtMeasuredTokens` already prints `not measured` for null. Add or extend a display test only if a session or turn view still renders `0` for a null token field.

Commands:

```bash
dotnet build dash/server/KyberDash.sln -c Release
dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~ClaudeSpanMapperTests|FullyQualifiedName~DroidPiSpanMapperTests|FullyQualifiedName~CodexSpanMapperTests|FullyQualifiedName~CopilotSpanMapperTests|FullyQualifiedName~AntigravityOpenCodeSpanMapperTests|FullyQualifiedName~OtlpSpanMapperCoreTests"
dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~OtlpLogMapperTests|FullyQualifiedName~CanonRecordHydrationTests"
```

## Documentation to update

From `docs_find_documents_citing_code_symbol`:

- `docs/dash/architecture.md` cites `OtlpLogMapper`, `CanonAdapters`, and `CanonRecordHydration`.
- `docs/adr/0048-opencode-capture-is-a-v2-only-plugin-pipeline.md` and `docs/adr/0055-factory-capture-is-a-hooks-plugin-pipeline.md` cite `CanonAdapters`. Harvest only if the adapter contract those ADRs record actually changes.
- `docs/dash/field-register.md` records token mapping per harness.

## Risks

- Inclusive-to-exclusive conversion can invent a fresh-input zero when only cache was reported. Write a fresh-input row only when the source reported an input counter.
- `IsUnreportedCounters` currently treats an all-zero `TokenUsage` as unreported, which hides a measured all-zero turn. Hydration must not keep using zeros as the absence signal.
- Existing tests may pin four token rows or zero defaults. Update those assertions to the new contract; do not weaken a measured-zero case.
- Making start time nullable on `CollectedRecord` would collide with issue 713 and the required `started_at_utc` column. This plan rejects untimed OTLP spans instead.

## Completion summary

The live receiver stores traces through `CanonIngestPipeline` and `CanonAdapters`. Token rows follow the selected adapter's parsed measurement and alias precedence. File-refresh span mappers write a row only for a class that mapper parsed. A malformed OpenCode cache-read beside valid input writes no false zero. Antigravity writes no cache-creation row from the generic alias. Cache-only Codex keeps the cache row and invents no input row. When Codex input is present, cache greater than reported input is rejected and is not reinterpreted as exclusive. OpenCode rejects a negative reasoning counter even when output is absent. A Claude span or log that carries the Codex cache-write alias stores no cache-write row. Conflicting Codex reasoning aliases keep `codex.usage.reasoning_output_tokens`. A cache-read-only Droid turn keeps the cache row and invents no fresh-input count. A counter-less Claude `claude.model` span and a counter-less Codex `codex.response` fixture are `llm.invoke` and write no token rows. `GetSpanAttributes` returns null for omitted classes. The span inspector renders `result.tokens`. The keyed whole-turn drawer shows an output-only turn from the real per-turn payload (`tokens: null`, `output: 20`) and displays a total only when the route sent one. A missing duration serializes as null on the timeline. The live decoder rejects a missing start or end; the batch mapper records `OTLP_SPAN_INVALID_TIMESTAMP` for an unparsable constructed start.

Collectors now keep absent, invalid, and measured-zero token counters distinct. A counter-less OTLP span or log writes no token rows. A reported zero stays a zero row. An omitted sibling class stays omitted. A negative counter is still an ingest problem. Hydration marks missing token rows and duration as not measurable.

Closeout verification on 2027-01-02, in this worktree, after Code Skeptic cleared the round-five code with no blockers:

- Data mapper classes: 87 passed (`ClaudeSpanMapperTests`, `DroidPiSpanMapperTests`, `CodexSpanMapperTests`, `CopilotSpanMapperTests`, `AntigravityOpenCodeSpanMapperTests`).
- Application: 115 passed (`RelationalIngestTests`, `OtlpLogMapperTests`, `CanonRecordHydrationTests`, `AnalyticsReadPathTests`).
- Domain: `CanonIngestTests` — 7 passed.
- Dash UI: `npm --prefix dash run typecheck`, `lint`, and `check:reachable` passed. `npm --prefix dash run test:related` for the changed drawer, timeline, and API files — 1338 passed.
- Catalog: no change. The KyberDash public surface, source root and owner are unchanged.
- ADR 0048 and ADR 0055: no harvest. Those records describe the OpenCode and Factory capture pipelines; this change did not alter the contracts they record.
- UI acceptance after harvest: `TurnInspector` and the keyed `TurnFullContentPanel` no longer coalesce a missing token field to `0` or invent a total. An unmeasured class prints `not measured` or `not recorded`. A measured zero prints `0`.

UI verification on 2027-01-02:

- Component tests cover the drawer and keyed whole-turn route. No isolated reviewer-visible browser check was run. The repository's isolated Playwright specs boot `kyberdash-api`, and this closeout did not start the dashboard just to test. That missing visual check does not block a draft pull request: `dash/AGENTS.md` forbids starting the dashboard manually to run a test, and the declared UI gates are typecheck, lint, related component tests, and reachability.
- Production Codex `handle_responses` capture is not claimed. The accepted fixture name remains `codex.response`; the exported span name stays an owner-capture gate in the telemetry inventory.
- CI full-suite results are not claimed. CI runs the full suite on the pull request.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
|---|---|---|---|---|---|---|
| D1 | [Architecture, Unreported token counters stay unreported](../../dash/architecture.md#unreported-token-counters-stay-unreported) | extends-component | KyberDash | 2027-01-02 | harvested | no ADR — ADR waiver: applies ADR 0090 decision 3, that a value not reported has no child row |
| D2 | [Architecture, Unreported OTLP counters, start times and durations](../../dash/architecture.md#unreported-otlp-counters-start-times-and-durations) | extends-component | KyberDash | 2027-01-02 | harvested | no ADR — ADR waiver: removes the remaining `llm.invoke` zero-fill on the existing collector path |
| D3 | [Architecture, Unreported OTLP counters, start times and durations](../../dash/architecture.md#unreported-otlp-counters-start-times-and-durations) | extends-component | KyberDash | 2027-01-02 | harvested | no ADR — ADR waiver: per-class rows apply ADR 0090; clamping would hide an existing validation problem |
| D4 | [Architecture, Unreported OTLP counters, start times and durations](../../dash/architecture.md#unreported-otlp-counters-start-times-and-durations) | extends-component | KyberDash | 2027-01-02 | harvested | no ADR — ADR waiver: the log mapper is the collector boundary that writes `CollectedRecord` |
| D5 | [Architecture, Unreported token counters stay unreported](../../dash/architecture.md#unreported-token-counters-stay-unreported), [Measurability](../../dash/architecture.md#measurability-and-honest-unobservability) | extends-component | KyberDash | 2027-01-02 | harvested | no ADR — ADR waiver: the API now follows the existing honest-unobservability rule |
| D6 | [Architecture, Unreported OTLP counters, start times and durations](../../dash/architecture.md#unreported-otlp-counters-start-times-and-durations) | extends-component | KyberDash | 2027-01-02 | harvested | no ADR — ADR waiver: rejecting an untimed OTLP span matches the existing log rule; nullable start times stay issue 713 |
| D7 | [Architecture, Unreported OTLP counters, start times and durations](../../dash/architecture.md#unreported-otlp-counters-start-times-and-durations) | extends-component | KyberDash | 2027-01-02 | harvested | no ADR — ADR waiver: a scope boundary; issues 713, 684, 685 and 934 stay out of this change |
| H1 | [Architecture, Unreported token counters stay unreported](../../dash/architecture.md#unreported-token-counters-stay-unreported) | extends-component | KyberDash | 2027-01-02 | harvested | no ADR — ADR waiver: the store contract is ADR 0090; this records the collector write |
| H2 | [Architecture, Unreported OTLP counters, start times and durations](../../dash/architecture.md#unreported-otlp-counters-start-times-and-durations) | extends-component | KyberDash | 2027-01-02 | harvested | no ADR — ADR waiver: per-class omission is the collector application of H1 |
| H3 | [Architecture, Unreported token counters stay unreported](../../dash/architecture.md#unreported-token-counters-stay-unreported) | extends-component | KyberDash | 2027-01-02 | harvested | no ADR — ADR waiver: API nulls follow the existing not-measured display rule |
| H4 | [Architecture, Unreported OTLP counters, start times and durations](../../dash/architecture.md#unreported-otlp-counters-start-times-and-durations) | extends-component | KyberDash | 2027-01-02 | harvested | no ADR — ADR waiver: OTLP start-time rejection matches logs; broader fallbacks stay issue 713 |
| H5 | [Field register](../../dash/field-register.md) | extends-component | KyberDash | 2027-01-02 | harvested | no ADR — ADR waiver: a per-harness mapping note, not an architectural choice |
