---
id: archive/todo/docs-dev-task-gate-entry
title: A documentation change runs no task gate
doc-type: todo
status: archived
component: ReviewCouncil
owner: dpalfery
last-reviewed: 2026-12-26
documentation-impact: extends-component
impact-components: [ReviewCouncil]
---

# A documentation change runs no task gate

Closed 2026-12-26. This repository's `docs-dev` task gates run validation and drift for
documentation Markdown and the root instruction files. The task report records both checks.

When this todo was filed, `review.task-gates` in `.kyber-weave/kyber-weave.yml` declared entries for
the development agents — the three developer tiers and `devops` — and for none of the documentation,
review or planning roles. `docs-dev` is the one that
matters most, because it is the role every completed change passes through: it edits governed
Markdown in this repository and the two `AGENTS.md` files, and it is the only role that archives a
plan or a specification. `kyber-weave review gates --agent docs-dev` then reported `KW-REVIEW-027`
("no task gates declared for this agent") and executed zero gates, which is recorded as
`TASK_GATE: NONE_DECLARED` and is indistinguishable, to a reader of a completion digest, from a
change that was checked and passed.

**What closed first:** the configuration-only half, on 2026-11-08. A task that edited
`.kyber-weave/kyber-weave.yml` selected `review-config`, a configuration load check that said nothing
about a governed document. A task that edited only governed Markdown still selected nothing and
reported `NONE_APPLICABLE`.

**What closed last:** the documentation half. A documentation change now selects `docs-validate` and
`docs-drift`, and its digest reports the executed gate count. The two questions this todo left open,
which documents select the gates and what corpus they check, are answered by D1 and D2 below.

Related: the [review council architecture](../../code-review/architecture.md#task-gates) records
the current gates.

## Decisions

| ID | Question | Answer / decision | Supporting information | Status |
| --- | --- | --- | --- | --- |
| D1 | Which documentation should select task gates? | Markdown under `docs/` and the root instruction files select validation and drift, including archive Markdown. | Task-gate results record the checks that ran. | Implemented |
| D2 | What corpus should they check? | Validate and check drift over the configured corpus. | The checks retain cross-document context. | Implemented |

## Design harvest

| ID | Durable behaviour | Component |
| --- | --- | --- |
| H1 | Documentation-only work runs both checks and reports their results. Configuration-only work retains its own check. | ReviewCouncil |

## Closeout mapping

| ID | Destination |
| --- | --- |
| D1 | [Task gates](../../code-review/architecture.md#task-gates) |
| D2 | [Task gates](../../code-review/architecture.md#task-gates) |
| H1 | [Task gates](../../code-review/architecture.md#task-gates) |
