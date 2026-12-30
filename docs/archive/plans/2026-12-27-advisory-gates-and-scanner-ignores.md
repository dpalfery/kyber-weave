---
id: plans/2026-12-27-advisory-gates-and-scanner-ignores
title: Make advisory checks advisory and list scanner ignores
doc-type: plan
status: archived
component: ReviewCouncil
owner: dpalfery
last-reviewed: 2026-12-27
task-file: none
documentation-impact: extends-component
impact-components: [ReviewCouncil]
---

# Make advisory checks advisory and list scanner ignores

Status: Completed
Date: 2026-12-27
Goal: Let an AI-slop scanner run as advice at developer finish, and show a reviewer every attempt to silence one.

This is the first of three changes. The second turns the scanners on in this repository. The third offers them during onboarding.

## Request

- R1. A check declared `blocking: false` warns at developer finish. It never asks for a fix, and never contradicts a pass.
- R2. An added scanner ignore, or a changed scanner baseline or configuration, is listed for a reviewer.
- R3. Doctor names each program the repository's checks need and this machine lacks, with the fix.

## Decisions

| ID | Question | Answer / decision | Supporting information | Status |
| --- | --- | --- | --- | --- |
| D1 | When is a run with a failed advisory gate a pass? | When at least one gate passed and no blocking gate failed. Otherwise it is `NONE_APPLICABLE`. | The Arbiter needs one passed gate as evidence, so the digest and the Arbiter use the same rule. | Approved by the owner |
| D2 | Do scanner ignores fail the suppression gate? | No. They are warnings under `KW-REVIEW-064`, listed with or without a reason. | The scanners accept any reason of the right length, so only a reviewer can judge one. | Approved by the owner |
| D3 | How are configuration edits found? | Git lists the changed paths by name. | An edit that only deletes lines, or deletes the file, adds no line to scan. | Approved by the owner |
| D4 | Does a missing program fail doctor? | No. `review.gate-programs` always passes and carries a warning. | A gate already reports its own failure, and doctor must not stop a run over an advisory tool. | Approved by the owner |

## Design harvest

| ID | Durable behaviour | Component |
| --- | --- | --- |
| H1 | An advisory task gate warns, uses no fix cycle and never contradicts a pass. | ReviewCouncil |
| H2 | `review suppressions` lists scanner ignores and scanner configuration edits as warnings. | ReviewCouncil |
| H3 | Doctor reports missing gate programs and unrestored .NET tools as advice. | ReviewCouncil |

## Tasks

- Use one blocking-failure rule in the next-step digest, the Arbiter's report check, the red run and the pull request's check line.
- Extend the suppression scan and its command.
- Add the doctor check over the gates in `.kyber-weave/kyber-weave.yml`.
- Update the canonical documents, the onboarding table and the task-gate skill.

## Test plan

- Prove that the digest a run prints agrees with its own report when an advisory gate fails or cannot start.
- Prove that a blocking failure, and a report with no `blocking` field, still contradict a pass.
- Run the built CLI in a throwaway repository with a failing advisory gate, a missing program, an unrestored tool and a deleted scanner configuration.

## Documentation to update

- [Review council architecture](../../code-review/architecture.md#advisory-task-gates).
- [Docs MCP runbook](../../docgraph/mcp-runbook.md#check-ids).

## Risks

- The unrestored-tool check reads dotnet's own refusal. A future SDK that stops naming `dotnet tool restore` would hide it.

## Completion summary

Advisory gates now warn, scanner ignores are listed, and doctor names missing programs.

- Focused unit, CLI, repository-policy and integration tests passed.
- The throwaway repository printed `TASK_GATE: PASS` over three advisory failures, three `KW-REVIEW-064` warnings, and one doctor line naming the missing program and the restore command.
- No scanner is installed or enabled by this change.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
| --- | --- | --- | --- | --- | --- | --- |
| D1 | [Advisory task gates](../../code-review/architecture.md#advisory-task-gates) | extends-component | ReviewCouncil | 2026-12-27 | Documented | no ADR — ADR waiver: applies the existing `blocking` setting where it was ignored. |
| D2 | [The suppression gate](../../code-review/architecture.md#the-suppression-gate) | extends-component | ReviewCouncil | 2026-12-27 | Documented | no ADR — ADR waiver: extends the existing suppression gate. |
| D3 | [The suppression gate](../../code-review/architecture.md#the-suppression-gate) | extends-component | ReviewCouncil | 2026-12-27 | Documented | no ADR — ADR waiver: implementation detail of the scan. |
| D4 | [Check ids](../../docgraph/mcp-runbook.md#check-ids) | extends-component | ReviewCouncil | 2026-12-27 | Documented | no ADR — ADR waiver: follows the existing advisory doctor check. |
| H1 | [Advisory task gates](../../code-review/architecture.md#advisory-task-gates) | extends-component | ReviewCouncil | 2026-12-27 | Documented | no ADR — ADR waiver: extends the task-gate contract. |
| H2 | [The suppression gate](../../code-review/architecture.md#the-suppression-gate) | extends-component | ReviewCouncil | 2026-12-27 | Documented | no ADR — ADR waiver: extends the suppression gate. |
| H3 | [Check ids](../../docgraph/mcp-runbook.md#check-ids) | extends-component | ReviewCouncil | 2026-12-27 | Documented | no ADR — ADR waiver: extends the doctor's advisory checks. |
