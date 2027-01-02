---
id: plans/2027-01-02-review-gates-path-lists
title: Fix review gates --paths comma and zero-gate passes
doc-type: plan
status: archived
component: ReviewCouncil
owner: dpalfery
last-reviewed: 2027-01-02
task-file: none
documentation-impact: extends-component
impact-components: [ReviewCouncil]
---

# Fix review gates --paths comma and zero-gate passes

Status: Completed
Date: 2027-01-02
Goal: Honour comma-separated `--paths` values and refuse a scoped run that executes no gate when the caller named files explicitly.

## Request

- R1. One `--paths` value may list several repository-relative files separated by commas; every segment enters the changed set the gates match against.
- R2. Malformed `--paths` input (empty value, empty comma segment) is refused before any gate starts.
- R3. When the caller passed `--paths` and no gate runs, the command fails with a named diagnostic instead of exiting zero with zero gates.

## Decisions

| ID | Question | Answer / decision | Supporting information | Status |
| --- | --- | --- | --- | --- |
| D1 | Accept comma-separated paths or refuse them? | Accept, splitting each argv token on commas with trim, like `SquadTargetCatalog.Parse`. | Matches task-gate `FILES:` comma output and documented repeat-or-comma contract. | Approved for delivery |
| D2 | Zero gates with explicit `--paths`? | Error `KW-REVIEW-066`, exit 1, before gate processes start. | Distinguishes from git-default changed set where skip-only is still exit 0. | Approved for delivery |

## Design harvest

| ID | Durable behaviour | Component |
| --- | --- | --- |
| H1 | `ReviewGatesPaths.Parse` expands repeated and comma-separated `--paths` tokens. | ReviewCouncil |
| H2 | `KW-REVIEW-066` when `--paths` is non-empty and no gate is admitted to run. | ReviewCouncil |

## Tasks

- Unit-test and implement `ReviewGatesPaths.Parse`; wire it in `ReviewGatesCommand` before `ReviewGatesRequest`.
- After council and agent gate selection, refuse with `KW-REVIEW-066` when `request.Paths` is non-empty and nothing runs.
- Integration tests: comma form runs the gate; explicit non-matching paths exit 1 with `KW-REVIEW-066`.
- Harvest into cli-command-surface, code-review architecture, rule-reference.

## Test plan

- `ReviewGatesPathsTests` for parse and refusal cases.
- `ReviewGatesAgentCommandTests` comma and explicit zero-gate cases.
- Targeted `dotnet test` on touched classes; `review gates` on changed paths; `docs validate` and `docs drift`.

## Documentation to update

- [cli-command-surface.md](../../cli-command-surface.md) (`review gates --paths`).
- [code-review/architecture.md](../../code-review/architecture.md).
- [ci-pipelines/rule-reference.md](../../ci-pipelines/rule-reference.md) (`KW-REVIEW-066`).

[Issue 907](https://github.com/dpalfery/kyber-weave/issues/907) now tracks [review-gates-paths-keeps-last-value.md](../../todo/review-gates-paths-keeps-last-value.md). Retiring that todo and updating [docs/todo/README.md](../../todo/README.md) is a separately pushed user cleanup with sole ownership of those files.

## Risks

- Callers who relied on a comma value keeping only the last segment must pass repeat `--paths` or use the expanded comma form.

## Completion summary

Verified against commit `388614c9` and the tests the dispatch named.

- R1: `ReviewGatesPaths.Parse` expands repeated and comma-separated `--paths` tokens, trims segments, and keeps the first occurrence of a duplicate. `ReviewGatesPathsTests.CommaSeparatedSegmentsExpandToSeveralPaths` and `RepeatedValuesAndCommasDedupeInFirstSeenOrder` pin the parse. `ReviewGatesAgentCommandTests.CommaSeparatedPathsInOneValueGateEveryMatchingFile` pins that one comma value gates every matching file.
- R2: an empty value, a whitespace-only value, or an empty comma segment is refused as `KW-REVIEW-028` with exit `2` before any gate starts. `ReviewGatesPathsTests.AnEmptyCommaSegmentIsRefused` and `AWhitespaceOnlyValueIsRefused` pin the parse refusals.
- R3: when `--paths` is non-empty and no gate is admitted, agent and council runs fail with `KW-REVIEW-066` and exit `1` before any gate process starts. `ReviewGatesAgentCommandTests.ExplicitPathsThatMatchNoGateIncludeAreRefusedBeforeAnyGateRuns` pins the agent case. A git-default changed set that skips every gate still reports `KW-REVIEW-026` and may exit `0`. An `--agent` run whose agent resolves no task gates still reports `KW-REVIEW-027`.
- Dispatch evidence: `ReviewGatesPathsTests` (4), the two new integration tests, and scoped `review gates` on touched files passed. This closeout harvested D1, D2, H1 and H2 into [cli-command-surface.md](../../cli-command-surface.md), [code-review/architecture.md](../../code-review/architecture.md) and [ci-pipelines/rule-reference.md](../../ci-pipelines/rule-reference.md). The component catalog is unchanged: the public surface, source root and owner did not change.
- [Issue 907](https://github.com/dpalfery/kyber-weave/issues/907) now tracks the original todo. Retiring [review-gates-paths-keeps-last-value.md](../../todo/review-gates-paths-keeps-last-value.md) and editing [docs/todo/README.md](../../todo/README.md) stay with a separately pushed user cleanup.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
|---|---|---|---|---|---|---|
| D1 | [Review council architecture, Council gates](../../code-review/architecture.md#council-gates); [Review council architecture, Task gates](../../code-review/architecture.md#task-gates); [CLI command surface, `review gates --paths`](../../cli-command-surface.md#review--the-deterministic-review-half) | extends-component | ReviewCouncil | 2027-01-02 | archived | no ADR — ADR waiver: accepts the documented repeat-or-comma contract on an existing flag; no new boundary |
| D2 | [Review council architecture, Council gates](../../code-review/architecture.md#council-gates); [CLI command surface, `review gates` exit codes](../../cli-command-surface.md#review--the-deterministic-review-half); [Rule reference, `KW-REVIEW-066`](../../ci-pipelines/rule-reference.md#gates--review-gates) | extends-component | ReviewCouncil | 2027-01-02 | archived | no ADR — ADR waiver: a named diagnostic for an existing command; git-default skip-only remains exit `0` |
| H1 | [Review council architecture, Council gates](../../code-review/architecture.md#council-gates); [CLI command surface, `review gates --paths`](../../cli-command-surface.md#review--the-deterministic-review-half) | extends-component | ReviewCouncil | 2027-01-02 | archived | no ADR — ADR waiver: names the parser that implements D1 |
| H2 | [Review council architecture, Council gates](../../code-review/architecture.md#council-gates); [Review council architecture, Task gates](../../code-review/architecture.md#task-gates); [Rule reference, `KW-REVIEW-066`](../../ci-pipelines/rule-reference.md#gates--review-gates) | extends-component | ReviewCouncil | 2027-01-02 | archived | no ADR — ADR waiver: the rule id records D2; the rule reference is the id's home |