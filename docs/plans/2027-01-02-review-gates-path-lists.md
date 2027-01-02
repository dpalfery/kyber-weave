---
id: plans/2027-01-02-review-gates-path-lists
title: Fix review gates --paths comma and zero-gate passes
doc-type: plan
status: draft
component: ReviewCouncil
owner: dpalfery
last-reviewed: 2027-01-02
task-file: none
documentation-impact: extends-component
impact-components: [ReviewCouncil]
---

# Fix review gates --paths comma and zero-gate passes

Status: In progress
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
- Harvest into cli-command-surface, code-review architecture, rule-reference; retire the todo.

## Test plan

- `ReviewGatesPathsTests` for parse and refusal cases.
- `ReviewGatesAgentCommandTests` comma and explicit zero-gate cases.
- Targeted `dotnet test` on touched classes; `review gates` on changed paths; `docs validate` and `docs drift`.

## Documentation to update

- [cli-command-surface.md](../cli-command-surface.md) (`review gates --paths`).
- [code-review/architecture.md](../code-review/architecture.md).
- [ci-pipelines/rule-reference.md](../ci-pipelines/rule-reference.md) (`KW-REVIEW-066`).
- Retire [review-gates-paths-keeps-last-value.md](../todo/review-gates-paths-keeps-last-value.md).

## Risks

- Callers who relied on a comma value keeping only the last segment must pass repeat `--paths` or use the expanded comma form.

## Completion summary

- `ReviewGatesPaths.Parse` splits comma-separated `--paths` tokens; the command refuses empty values and empty comma segments before any gate runs.
- Agent and council runs with explicit `--paths` fail with `KW-REVIEW-066` when no gate is admitted.
- `ReviewGatesPathsTests` (4), new integration tests (2), and scoped `review gates` on touched files passed; `docs validate` and `docs drift` clean.
- Canonical doc harvest and plan archive remain for docs-dev (cli-command-surface, architecture, rule-reference, todo retirement).