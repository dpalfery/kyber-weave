---
id: plans/2026-12-26-run-start-resume-pr-number
title: Resume a run by pull request number
doc-type: plan
status: archived
component: KyberSquad
owner: dpalfery
last-reviewed: 2026-12-28
task-file: none
documentation-impact: extends-component
impact-components: [KyberSquad]
---

# Resume a run by pull request number

Status: Completed
Date: 2026-12-26
Goal: Resume the branch a GitHub pull request already owns.

## Request
- R1. Accept a positive pull request number and retain local and origin branch inputs.
- R2. Refuse unsafe or unverifiable resolutions before checkout and deliver a separate draft pull request.

## Decisions
| ID | Question | Decision | Supporting information | Status |
|---|---|---|---|---|
| D1 | How should a number resolve? | Resolve existing branches first, then query GitHub for the number on origin. | Preserves numeric branch names and uses the existing GitHub CLI seam. | Accepted |

## Design harvest
| ID | Durable behavior | Component |
|---|---|---|
| H1 | A numbered resume checks the origin branch against the pull request head and leaves conflicting local branches untouched. | KyberSquad |

## Tasks
- Test the resume service with scripted Git and GitHub responses, then add resolution and update CLI help and shipped guidance.

## Test plan
- Run targeted resume, CLI and delivery tests. Verify formatting, task gates and both documentation gates.

## Documentation to update
- ADR 0060, the CLI command surface and the Kyber-Squad run-start architecture.

## Risks
- Cross-repository pull requests, missing refs and mismatched tips must never select another branch.

## Completion summary
Eight cases reproduced the missing PR path. Release builds, 163 focused tests, formatting and suppression checks passed. A scratch checkout resumed PR #809 by number and by branch, and rejected a missing PR without switching.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
|---|---|---|---|---|---|---|
| D1 | [Run start](../../cli-command-surface.md#run--run-start) | extends-component | KyberSquad | 2026-12-28 | current | [ADR 0060](../../adr/0060-runs-start-from-the-fetched-remote-and-carry-the-harness-name.md) |
| H1 | [Run-start architecture](../../kyber-squad/architecture.md#run-start-fetch-and-branch-first) | extends-component | KyberSquad | 2026-12-28 | current | [ADR 0060](../../adr/0060-runs-start-from-the-fetched-remote-and-carry-the-harness-name.md) |
