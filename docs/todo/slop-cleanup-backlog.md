---
id: todo/slop-cleanup-backlog
title: Clean up existing slop reported by slopwatch, slop-scan and AI-SLOP-Detector
doc-type: todo
component: KyberDash
status: draft
owner: dpalfery
last-reviewed: 2026-12-27
---

> **Status 2026-12-26 (branch `slop-cleanup-all-batches`): batches 1–4
> suppressed and justified, not done by the criteria stated in the batch
> text below; batch 5 documented.** Batch 1's catches were left unchanged
> and given `slopwatch-ignore` justifications instead of being fixed by
> handling, logging or propagating. Batch 4's delays were given
> justification comments only, without the proper synchronization the
> batch requires. The SW001 skipped test was suppressed with a
> justification (`tests/KyberWeave.Content.Tests/RetrievalSourceDocumentTests.cs:111`)
> and remains skipped, rather than fixed as an open decision. slopwatch
> reports 0 findings repo-wide and the baseline was regenerated empty.
> slop-scan reports only 5 structural residuals (3 directory fan-out
> hotspots, 1 barrel file, 1 duplicated mock/setup pattern in tests).
> AI-SLOP-Detector high-confidence findings fell from 63 to 26
> (callback-hell nesting and `console.log` in the e2e harness's own
> server log remain); `js_god_function`/`js_empty_arrow` stay deferred
> as review leads. NoWarn suppressions were kept and given the XML
> justifications slopwatch sanctions for SW005 — removing them was
> measured at 5,712 warnings in one test project (CA1707 ×3,322,
> xUnit1051 ×2,050, CA2000 ×340) and belongs to
> [csharp-standards-remediation.md](csharp-standards-remediation.md).

# Clean up existing slop reported by three scanners

## What was run

On 2026-12-26, on branch `pr796-fix` at `fa4b7607`, three deterministic
static analyzers were installed and run over this repository. None of them
runs code or calls a model; all three report structural patterns an LLM
often introduces to make a build or test pass without fixing the problem.

| Scanner | Version | Scope | Command (regenerate) |
|---|---|---|---|
| slopwatch (`Slopwatch.Cmd`) | 0.5.0 | Whole repo, C# only | `slopwatch analyze --no-baseline --output json` |
| slop-scan | 0.4.0 (reported 0.3.0) | `dash/`, JS/TS only | `slop-scan scan dash --json` |
| AI-SLOP-Detector (`slop-detector`) | 3.24.2 | `dash/`, JS/TS and Rust | `slop-detector --project dash --json --output <file>` |

Raw JSON reports were generated for triage but are not committed; the
commands above regenerate them. `slopwatch init` was also run, but the
committed `.slopwatch/baseline.json` has since been regenerated empty
(`"entries": []`), so it grandfathers no detections: `slopwatch analyze`
without `--no-baseline` reports every detection it finds, not only new
ones. When these counts were taken, the other two scanners had no
baseline and reported everything; slop-scan has had one since 2026-12-27.

## Headline counts

| Scanner | Total | Breakdown |
|---|---|---|
| slopwatch | 279 | 156 errors, 123 warnings |
| slop-scan | 30 findings / 74 locations | 22 strong, 8 medium |
| AI-SLOP-Detector | 766 | 503 high, 237 medium, 26 low (weighted score 16.4/100) |

The AI-SLOP-Detector total is dominated by two heuristic rules that are
**not** defects by themselves: `js_god_function` (436) and `js_empty_arrow`
(199). Treat those as review leads, not a fix list. Every Rust finding
(68) is in vendored code under `dash/tray/vendor/` and must be excluded,
not fixed. The actionable core is much smaller: about 250 slopwatch
catch/suppression/warning findings, 30 slop-scan findings, and the
non-heuristic AI-SLOP-Detector patterns.

## Pilot, 2026-12-27

Measured on an Apple silicon Mac, before turning the scanners on.

| Scanner | Version | Whole scope | Changed files | Result |
|---|---|---|---|---|
| slopwatch | 0.5.0 | 12 to 16 s | About 1 s for 25 files | 0 findings |
| slop-scan | 0.3.0, the newest on npm | 1 to 3 s | Not supported; compares with a baseline | 9 known findings |
| AI-SLOP-Detector | 3.24.2 | About 2 s | Not supported | 675 findings |

- **slopwatch and slop-scan now run as checks**, described in the
  [review architecture](../code-review/architecture.md#the-ai-slop-scanners). slop-scan 0.3.0 reports 9 findings where
  the earlier run, recorded as 0.4.0, reported 5.
- **AI-SLOP-Detector was dropped** by the owner's decision on 2026-12-27. 647 of its 675 findings come from `js_god_function` and
  `js_empty_arrow`. Listing them under `patterns.disabled` changes nothing, and `--disable` rejects
  both as unknown. It missed an empty catch added on purpose, and it exits 0 whatever it finds.
- **Its other 28 findings were checked against the code, and none is a shortcut.** slop-scan reports none of them.
  - 20 `js_callback_hell`: a count of nested blocks, in ordinary components and tests; 12 are in test files.
  - 6 `js_console_log`: deliberate error logs in `dash/e2e/otel-tray-bridge.ts`, a test helper.
  - 1 `js_dead_code`: a hoisted function declared below a `return` in `dash/tray/ui/src/App.tsx`.
  - 1 `js_double_equals`: a `== null` check in `dash/web/src/test-utils/elementTree.ts`.

## Priority batches

Work one batch per pull request. For each batch: fix, run the owning
scanner. To keep a C# detection on purpose, put
`// slopwatch-ignore: <rule> reason: <why>` beside the code; a test fails
if slopwatch's baseline gains an entry. For slop-scan, run
`npm --prefix dash run slop:baseline` and commit the file.

### Batch 1 — C# empty catch blocks (slopwatch SW003, 155 errors)

The largest, highest-confidence class. 82 in `src/`, 35 in `dash/`, 38 in
tests. Worst files: `src/KyberWeave.Cli/Commands/Squad/SquadSettings.cs`
(8), `tests/KyberWeave.RepoPolicy.Tests/ReleaseTests.cs` (7),
`tests/KyberWeave.Integration.Tests/AnalysisPersistenceTests.cs` (5),
`src/KyberWeave.Arbiter/Composition.cs` (5),
`src/KyberWeave.Data/Hooks/Arbiter/FileHookSnapshotStore.cs` (5).
Fix by handling, logging, or propagating. Suppress only with the
`// slopwatch-ignore` comment described above.

### Batch 2 — `dash/` catch blocks flagged by both JS/TS scanners

16 files are flagged by both slop-scan and AI-SLOP-Detector, and
slop-scan's 7 empty-catch and 7 error-obscuring-catch findings all sit in
this set: `web/src/components/SessionInspectorDrawer.tsx`,
`web/src/components/ContextInspector.tsx`, `web/src/App.tsx`,
`web/src/components/ContentViewToolbar.tsx`,
`web/src/components/session/useSectionPage.ts`,
`e2e/otel-tray-bridge.ts`, `e2e/harness-collection.spec.ts`,
`e2e/harness-collection-world.ts`, `e2e/otel-harness-payloads.ts`,
`e2e/session-dashboard-assertions.ts`, `e2e/file-harness-jsonl.ts`,
`web/src/pages/TurnDetail.tsx`, plus the `.test.` companions of
`SessionCostPanel`, `SessionSpendCharts`, `useSectionPage`, and
`HarnessCollectionList`. Fix the catch to handle, rethrow, or record the
error; do not convert it into a default success return.

### Batch 3 — Mechanical JS/TS cleanups (slop-scan)

Pass-through wrappers (8: `SessionCostPanel.test.tsx`,
`SessionSpendCharts.test.tsx`, `kyber.test.ts`, `TurnDetail.tsx`,
`e2e/file-harness-jsonl.ts`, `e2e/otel-harness-payloads.ts`,
`e2e/session-dashboard-assertions.ts`, and one more), duplicated
test mock/setup patterns (3), one async-noise and one barrel-density
finding. Low risk; do with Batch 2.

### Batch 4 — C# warning suppressions and test delays (judgement)

SW002 pragma suppressions (61: 36 in `src/`, 22 in tests, 3 in `dash/`)
and SW004 `Task.Delay` in tests (38, 30 of them in tests). Each needs a
look: some suppressions are legitimate and should get a
`// slopwatch-ignore` comment with a real reason; the delays need proper
synchronization. Do not batch-accept these.

### Batch 5 — Project-file suppressions (owner decision first)

SW005 (24 entries across 21 files): one `NoWarn` list in the root
`Directory.Build.props`, five `src/*.csproj` CS1591 entries, four
`dash/server.tests` project files, and eleven `tests/` project files
holding 14 entries. These `NoWarn` entries are separate from the analyzer
ratchet in `analyzers/ratchet.globalconfig`, which holds no ids any more,
so removing suppressions here without the corresponding analyzer work
will surface the warnings as errors. Get a decision before touching this
batch; it may belong with
[csharp-standards-remediation.md](csharp-standards-remediation.md).

### Closed — AI-SLOP-Detector heuristics

The tool was dropped, so these counts from the first run are a record, not work to do:
`js_god_function` (436), `js_empty_arrow` (199), `js_double_equals`
(37), `js_callback_hell` (19), `js_console_log` (6), `js_dead_code` (1).

### Open — the skipped test

The single skipped test
(`tests/KyberWeave.Content.Tests/RetrievalSourceDocumentTests.cs:112`,
slopwatch SW001) remains skipped and is suppressed with a justification
at line 111, pending a ranking fix; it was not fixed.
