---
id: plans/2026-12-06-kw-conductor-no-task-file
title: A kw-conductor run carries no task-file overhead
doc-type: plan
status: archived
component: KyberSquad
owner: dpalfery
last-reviewed: 2026-12-06
task-file: none
documentation-impact: extends-component
impact-components:
  - KyberSquad
  - DocGraph
---

# A kw-conductor run carries no task-file overhead

Status: Completed
Date: 2026-12-06
Goal: Let a plan say it has no task file, so the single-agent `kw-conductor` flow meets none of the task-file rules or steps.

## Request

A task file (`<plan>.tasks.yml`) holds one ready-made prompt per task, so the team `conductor` can dispatch
workers without reading the plan. `kw-conductor` implements its own plan and dispatches no task, so the file has no reader.

- R1: A `kw-conductor` plan validates with no `KW-DOC-TASKS` finding.
- R2: `docs-dev`, dispatched by `kw-conductor`, carries no task-file instructions.
- R3: The team `conductor` keeps its task-file flow unchanged.

## Where the task file reaches a kw-conductor run

| Place | Reaches the run? | Action |
|---|---|---|
| `KW-DOC-TASKS-006`, a Ready plan with no task file | Yes, when the status line is bold (`**Status: Ready**`). The plain `Status: Ready` the agent file shows is not read as a status, so the warning stayed away by accident | Switched off by the new key |
| The other `KW-DOC-TASKS` rules, 008 and 009 included | No. They read an existing task file, or run only when one is written | None |
| `docs-dev` body | Yes. Every dispatch carried the task-file commands and steps | Moved to a reference file |
| Finalize tool | Only if the agent calls it, and its description invites that | `kw-conductor` is told not to |
| Archive tool | No. It removes a task file only when one exists | None |
| `run start --brief` | No. `kw-conductor` does not pass `--brief` | None |
| `review gates --agent dev-medium --paths` | No. The task file is read only for `--task` without `--paths` | None |
| Arbiter plan-read rule and prompt insertion | No. The rule exempts the documentation profile, and insertion needs a `TASK` or `TECHNOLOGY` line | None |

## Decisions

| ID | Decision | Options considered | Why |
|---|---|---|---|
| D1 | The plan's frontmatter says `task-file: none` | A run-level flag; inferring it from the author; removing `KW-DOC-TASKS-006` | The validator and `docs-dev` both see the plan and neither sees run state. Removing the rule would change the team flow |
| D2 | The key switches off only the missing-file warning. A task file that exists is still checked | Skip every rule for such a plan | A file beside a plan that says it has none is a mistake worth reporting |
| D3 | `docs-dev` keeps its task-file steps in a reference it reads unless the plan says `task-file: none` | A second docs agent; a line in the team conductor's dispatch | One agent body serves both flows, and the team dispatch stays as it is |

## Design harvest

| ID | Fact | Target component | Target doc type |
|---|---|---|---|
| H1 | Plan frontmatter key `task-file`: the value `none` means no task file is expected; any other value, or no key, keeps the default | DocGraph | reference |
| H2 | `docs-dev` reads `docs-dev/references/task-file.md` for a specification closeout and for a plan without the key | KyberSquad | architecture |

## Tasks

- [x] T1: the key and the validator. Files: `DocumentModel.cs`, `PlanTaskFileRules.cs`, `PlanTaskFileValidator.cs`. Test: `PlanTaskFileValidatorTests`.
- [x] T2: the two agents and the reference file. Tests: `SquadDocsHarvestContractTests`, `SquadCanonicalContentTests`.
- [x] T3: the documentation below.

## Test plan

The classes named above, plus the renderer contract tests, because `docs-dev` gains its first reference file.

## Documentation to update

- `docs/documentation-ontology.md`, `docs/ci-pipelines/rule-reference.md`, `docs/plans/README.md`
- `docs/kyber-squad/architecture.md`, `docs/kyber-squad/onboarding.md`, `products/kyber-squad/README.md`

## Risks

The team flow now depends on `docs-dev` opening one reference file before a closeout. If it does not, a stale task
file still fails `docs validate`, and the archive tool still removes a plan's file.

## Completion summary

- A plan can say `task-file: none`; `KW-DOC-TASKS-006` then stays quiet. Checked on this plan with a bold Ready status line: no findings with the key, the warning without it.
- `docs-dev` no longer carries task-file steps in its body; they are in its reference file. `kw-conductor` sets the key and is told not to call the finalize tool.
- Tests: 687 validator, task-file and renderer tests passed; 908 content tests passed and 1 known miss was skipped.
- NOT VERIFIED: a live `kw-conductor` or team `conductor` run with the changed agents — it needs a deployed build.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
|---|---|---|---|---|---|---|
| D1 | [Documentation ontology, the required-key matrix](../../documentation-ontology.md#the-required-key-matrix) | extends-component | DocGraph | 2026-12-06 | archived | no ADR — ADR waiver: an optional, reversible key for an experimental flow; ADR 0063 still governs the team flow |
| D2 | [Rule reference, plan task files](../../ci-pipelines/rule-reference.md#plan-task-files--docs-validate-and-the-docs-mcp-validate-tool) | extends-component | DocGraph | 2026-12-06 | archived | no ADR — ADR waiver: the scope of one advisory rule |
| D3 | [Squad architecture, the tracked task file](../../kyber-squad/architecture.md#the-tracked-task-file-and-the-inserted-task-prompt) | extends-component | KyberSquad | 2026-12-06 | archived | no ADR — ADR waiver: applies the existing agent reference-file pattern |
| H1 | [Documentation ontology, the required-key matrix](../../documentation-ontology.md#the-required-key-matrix) | extends-component | DocGraph | 2026-12-06 | archived | no ADR — ADR waiver: records the key D1 decides |
| H2 | [Squad architecture, the tracked task file](../../kyber-squad/architecture.md#the-tracked-task-file-and-the-inserted-task-prompt) | extends-component | KyberSquad | 2026-12-06 | archived | no ADR — ADR waiver: records the layout D3 decides |
