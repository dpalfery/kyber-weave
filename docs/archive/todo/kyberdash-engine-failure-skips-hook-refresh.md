---
id: archive/todo/kyberdash-engine-failure-skips-hook-refresh
title: A failed KyberDash engine step ends the update before the hook refresh runs
doc-type: todo
component: Distribution
status: archived
owner: dpalfery
last-reviewed: 2026-12-26
documentation-impact: extends-component
impact-components: [Distribution]
---

# A failed KyberDash engine step ends the update before the hook refresh runs

Closed 2026-12-26. Eligible Arbiter hooks are refreshed even when KyberDash reconciliation
reports a failure. The update keeps the original failure and reports the hook outcome separately.
See the [self-update sequence](../../distribution.md#the-self-update-sequence).

## Original finding

In the self-updater, the KyberDash engine step runs before the arbiter hook refresh. When the engine step
fails, the update ends there, so the hook refresh never runs. The binaries are already installed at that
point, so the arbiter hooks stay on the previous release's source until the next successful update.

The ordering was kept by [the self-update hand-off plan](../plans/2026-11-08-self-update-finishes-in-the-new-binary.md),
which moved both steps into the new binary without changing their order. It was listed there as out of
scope.

**Decide:** either run the hook refresh even when the engine step fails and report both outcomes, or keep
the order and state in the update output that the hook refresh was skipped and why.

## Decisions

| ID | Question | Answer / decision | Supporting information | Status |
|---|---|---|---|---|
| D1 | What happens when KyberDash reconciliation fails? | Attempt eligible Arbiter hook refresh and return the KyberDash failure. | Same-version repair and the finishing process share the rule. | Implemented |

## Design harvest

| ID | Durable behavior | Component |
|---|---|---|
| H1 | The update reports both outcomes and retains the KyberDash failure exit. | Distribution |

## Closeout mapping

| ID | Destination |
|---|---|
| D1 | [Self-update sequence](../../distribution.md#the-self-update-sequence) |
| H1 | [ADR 0065](../../adr/0065-the-self-updater-hands-everything-after-the-swap-to-the-new-binary.md#decision) |
