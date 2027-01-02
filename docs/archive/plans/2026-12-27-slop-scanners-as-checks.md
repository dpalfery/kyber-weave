---
id: plans/2026-12-27-slop-scanners-as-checks
title: Run the AI-slop scanners as checks
doc-type: plan
status: archived
component: ReviewCouncil
owner: dpalfery
last-reviewed: 2026-12-27
task-file: none
documentation-impact: extends-component
impact-components: [ReviewCouncil]
---

# Run the AI-slop scanners as checks

Status: Completed
Date: 2026-12-27
Goal: Catch the shortcuts a model takes to get a check green, at developer finish, in review and in CI, with no model tokens.

This is the second of three changes. [The first](2026-12-27-advisory-gates-and-scanner-ignores.md) made advisory checks advisory. The third offers the scanners during onboarding.

## Request

- R1. slopwatch blocks a C# change that adds an empty catch, a skipped test, an unrestored warning suppression or a delay in a test.
- R2. slop-scan advises on the dash TypeScript, and shows only new findings.
- R3. Versions are pinned in the repository. No check downloads anything or writes to the home directory.
- R4. Measure each scanner before turning it on.

## Decisions

| ID | Question | Answer / decision | Supporting information | Status |
| --- | --- | --- | --- | --- |
| D1 | Does slopwatch block on warnings? | Yes, with `--fail-on warning`. | Its default lets silenced warnings and test delays through. | Approved by the owner |
| D2 | How are changed files passed? | As patterns, `-p {changed}`, not as files. | `-f` exits 2 on a deleted file. | Changed during the pilot |
| D3 | Which slop-scan version? | 0.3.0, from npm, compared with a committed baseline. | 0.4.0 was never published, and `scan` always exits 0. | Approved by the owner |
| D4 | Is AI-SLOP-Detector turned on? | No, it is dropped. | Its noisy rules cannot be turned off for TypeScript, it missed a seeded empty catch, and none of its other 28 findings was a shortcut. | Decided by the owner, 2026-12-27 |
| D5 | Does CI run a scanner? | slopwatch only, on Linux and Windows, required by `CI Summary`. | CI is the only automatic second check while the review council is off. | Approved by the owner |

## Design harvest

| ID | Durable behaviour | Component |
| --- | --- | --- |
| H1 | slopwatch blocks and slop-scan advises, in the task gates and the review list. | ReviewCouncil |
| H2 | slopwatch's baseline stays empty; slop-scan's holds the known findings, and `review suppressions --base` lists an edit to either. | ReviewCouncil |

## Tasks

- Measure the three scanners.
- Pin slopwatch and slop-scan, and commit slop-scan's baseline with a script that rewrites it.
- Add the gates, the CI job and the cloud setup step.
- Pin the setup with repository-policy tests.

## Test plan

- Seed each shortcut, a deleted file and a missing tool, and run the real gates over them.
- Run the repository-policy, content and suppression tests.

## Documentation to update

- [Review council architecture](../../code-review/architecture.md#the-ai-slop-scanners).
- [CI runbook](../../ci-pipelines/workflows-runbook.md).
- [C# rules](../../standards/csharp/csharp.rules.md).
- [Slop backlog](https://github.com/dpalfery/kyber-weave/blob/66b470a8168955a24b1970b7e7f6271d780e6abd/docs/todo/slop-cleanup-backlog.md).

## Risks

- A machine that has not run `dotnet tool restore` fails every C# task gate. The message names the command, and doctor does too.

## Completion summary

slopwatch now blocks and slop-scan now advises, at developer finish and in the review list. CI runs slopwatch on Linux and Windows. A failing scanner names the file and line in the gate's short output.

Checked by running the real gates in a scratch clone:

- An empty catch, a skipped test and an unrestored `#pragma` in C# each failed the finish check and named the line.
- An empty catch in TypeScript was a warning, and the finish check still passed.
- A change naming a deleted C# file passed.
- With slop-scan missing, the finish check passed with a warning. With slopwatch not restored, it failed and named the command to run, and doctor did too.
- `review suppressions --base` listed edits to both baselines. The finish check passes without showing them.

AI-SLOP-Detector was measured and dropped. The advisory scanner was not run on Windows.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
| --- | --- | --- | --- | --- | --- | --- |
| D1 | [The AI-slop scanners](../../code-review/architecture.md#the-ai-slop-scanners) | extends-component | ReviewCouncil | 2026-12-27 | Documented | no ADR — ADR waiver: a setting of one gate. |
| D2 | [The AI-slop scanners](../../code-review/architecture.md#the-ai-slop-scanners) | extends-component | ReviewCouncil | 2026-12-27 | Documented | no ADR — ADR waiver: a setting of one gate. |
| D3 | [The AI-slop scanners](../../code-review/architecture.md#the-ai-slop-scanners) | extends-component | ReviewCouncil | 2026-12-27 | Documented | no ADR — ADR waiver: a pinned tool version. |
| D4 | [The AI-slop scanners](../../code-review/architecture.md#the-ai-slop-scanners) | extends-component | ReviewCouncil | 2026-12-27 | Documented | no ADR — ADR waiver: records a tool that was not adopted. |
| D5 | [The AI-slop scanners](../../code-review/architecture.md#the-ai-slop-scanners) | extends-component | ReviewCouncil | 2026-12-27 | Documented | no ADR — ADR waiver: one more CI job under the existing path-filter rule. |
| H1 | [The AI-slop scanners](../../code-review/architecture.md#the-ai-slop-scanners) | extends-component | ReviewCouncil | 2026-12-27 | Documented | no ADR — ADR waiver: uses the existing gate lists. |
| H2 | [The AI-slop scanners](../../code-review/architecture.md#the-ai-slop-scanners) | extends-component | ReviewCouncil | 2026-12-27 | Documented | no ADR — ADR waiver: uses the existing suppression gate. |
