---
id: plans/2026-12-26-update-refresh-hooks-on-dash-failure
title: Refresh Arbiter hooks after a KyberDash update failure
doc-type: plan
status: archived
component: Distribution
owner: dpalfery
last-reviewed: 2026-12-26
documentation-impact: extends-component
impact-components: [Distribution]
task-file: none
---

# Refresh Arbiter hooks after a KyberDash update failure

Status: Archived
Date: 2026-12-26
Goal: Keep Arbiter hooks synchronized with the installed release when a KyberDash post-update step fails.

## Request

- R1. Attempt Arbiter hook refresh when a known KyberDash post-update failure stops reconciliation.
- R2. Report both outcomes, keep the KyberDash failure actionable, and honor cancellation and update opt-outs.

## Decisions

| ID | Question | Answer / decision | Mitigating and supporting information | Status / approval provenance |
|---|---|---|---|---|
| D1 | How should post-update steps handle a KyberDash failure? | Attempt Arbiter hook refresh after a known reconciling failure, then propagate the original KyberDash failure. | The binaries are already installed. This keeps the existing retry and nonzero result available while each hook outcome uses the existing reporting. | Answered by the accepted todo recommendation. |
| D2 | Which invocations have the change? | Share the post-update orchestration between same-version repair and the new binary's finish mode. | This keeps the old binary's post-swap work limited to hand-off. User cancellation and opt-outs keep their existing meaning. | Answered for both existing update paths. |

## Design harvest

| ID | Durable behaviour | Component | Destination |
|---|---|---|---|
| H1 | A known KyberDash failure still attempts eligible hook refresh. The updater reports the KyberDash failure and the hook refresh reports its own outcome. | Distribution | Distribution and update documentation |
| H2 | Same-version repair and finish mode use the same ordering. Cancellation still stops post-update work. | Distribution | ADR 0065 |

## Tasks

| Task | Files | Verification |
|---|---|---|
| 1. Keep hook refresh independent of expected KyberDash failures | `src/KyberWeave.Application/Update/SelfUpdater.cs`, `tests/KyberWeave.Application.Tests/Update/SelfUpdaterPostUpdateHandoffTests.cs`, `scripts/update-loop.sh` | Cover both entry paths with the in-memory updater and hook seam. Verify the original failure, the refresh result, opt-out and cancellation. |
| 2. Harvest the behaviour and retire the todo | Distribution guidance, update command reference, ADR 0065, todo inventory and archive | Run merge-ready documentation validation and drift checks. |

## Test plan

- Reproduce the skipped refresh through `SelfUpdater.RunAsync`. Run the hand-off and Arbiter refresh tests after the fix.
- Run the declared scoped task gates and `scripts/update-loop.sh`.

## Documentation to update

- [ADR 0065](../../adr/0065-the-self-updater-hands-everything-after-the-swap-to-the-new-binary.md) declares `SelfUpdater`.
- [Distribution](../../distribution.md) and the [CLI command surface](../../cli-command-surface.md) describe updating and retrying.
- [Deferred work](../todo/kyberdash-engine-failure-skips-hook-refresh.md) records the failure.

## Risks

- An unfiltered cleanup path could run hooks after cancellation. A narrow catch for a reported KyberDash failure keeps cancellation and unexpected faults outside the new branch.

## Completion summary

- Both same-version repair and the finishing binary attempt Arbiter hook refresh after a known KyberDash post-update failure. The engine keeps its existing diagnostic and retry. If hook refresh throws an unexpected error, the updater logs the engine failure before letting the hook error propagate.
- Three regression cases reproduced the missing refresh before implementation. The Release build and 163 targeted updater tests passed after the fix. They cover cancellation, opt-out, concurrent failures and the real hand-off contract through the in-memory process seam.
- The macOS arm64 release loop passed. Its forced failure case kept the original nonzero engine result and restored the global Cursor hook to the current Arbiter command.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
|---|---|---|---|---|---|---|
| D1 | [Self-update sequence](../../distribution.md#the-self-update-sequence) and [CLI update](../../cli-command-surface.md#update) | extends-component | Distribution | 2026-12-26 | current | [ADR 0065](../../adr/0065-the-self-updater-hands-everything-after-the-swap-to-the-new-binary.md#decision) |
| D2 | [ADR 0065](../../adr/0065-the-self-updater-hands-everything-after-the-swap-to-the-new-binary.md#decision) | extends-component | Distribution | 2026-12-26 | current | [ADR 0065](../../adr/0065-the-self-updater-hands-everything-after-the-swap-to-the-new-binary.md#decision) |
| H1 | [Self-update sequence](../../distribution.md#the-self-update-sequence) | extends-component | Distribution | 2026-12-26 | current | [ADR 0065](../../adr/0065-the-self-updater-hands-everything-after-the-swap-to-the-new-binary.md#decision) |
| H2 | [ADR 0065](../../adr/0065-the-self-updater-hands-everything-after-the-swap-to-the-new-binary.md#decision) | extends-component | Distribution | 2026-12-26 | current | [ADR 0065](../../adr/0065-the-self-updater-hands-everything-after-the-swap-to-the-new-binary.md#decision) |
