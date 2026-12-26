---
id: plans/2026-12-26-docs-dev-markdown-task-gate
title: Run documentation checks on Markdown-only tasks
doc-type: plan
status: current
component: ReviewCouncil
owner: dpalfery
last-reviewed: 2026-12-26
task-file: none
documentation-impact: extends-component
impact-components: [ReviewCouncil]
---

# Run documentation checks on Markdown-only tasks

Status: Review required
Date: 2026-12-26
Goal: Give docs-dev a report with executed gates when a task changes governed Markdown.

## Request

- R1. Run documentation validation and drift checks for Markdown-only work in this repository.
- R2. Preserve the existing configuration-only check and report actual gate results for archive changes.

## Decisions

| ID | Question | Answer / decision | Supporting information | Status |
| --- | --- | --- | --- | --- |
| D1 | Which paths select the checks? | Add two repository-local docs-dev gates for Markdown under `docs/` and the root instruction files. Keep `review-config` for the review configuration. | The repository knows its governed root. The shipped catalogue serves hosts with different layouts. | Ready under the repository's autonomous workflow |
| D2 | What do the checks validate? | Run schema and drift checks over the configured corpus. Archive Markdown selects the checks too. | The corpus checks retain cross-document context and use their existing rules for archive content. Merge-ready validation remains a closeout check. | Ready under the repository's autonomous workflow |

## Design harvest

| ID | Durable behaviour | Component |
| --- | --- | --- |
| H1 | Markdown-only docs-dev work and archive Markdown select corpus validation and drift. A configuration-only change selects the existing configuration check. | ReviewCouncil |

## Tasks

- Add a repository-policy regression in `tests/KyberWeave.RepoPolicy.Tests/TaskGatesRepositoryConfigTests.cs`.
- Declare the Markdown gates in `.kyber-weave/kyber-weave.yml` and prove selection through the CLI.
- Update the task-gate architecture, close the [todo](../archive/todo/docs-dev-task-gate-entry.md) and archive this plan.

## Test plan

- Run the policy test before and after the change. Cover direct and nested documentation, archive Markdown, instruction files and the configuration-only case.
- Run a Markdown-only docs-dev task gate and confirm both commands execute in the report.
- Run documentation validation and drift after the archive step.

## Documentation to update

- [Review council architecture](../code-review/architecture.md#task-gates).

## Risks

- Running merge-ready validation before closeout would reject work with an active plan.

## Completion summary

The repository's docs-dev task gates now run corpus validation and drift on governed Markdown. Configuration-only changes still select `review-config`.

- Release build and all 16 focused repository-policy tests passed. The five Markdown selection cases failed before the fix.
- Direct CLI runs recorded two passing gates each for live and archived Markdown, and one passing gate for configuration-only input.
- Scoped C# whitespace and style checks passed.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
| --- | --- | --- | --- | --- | --- | --- |
| D1 | [Task gates](../code-review/architecture.md#task-gates) | extends-component | ReviewCouncil | 2026-12-26 | Documented | no ADR — ADR waiver: repository-local gate selection refines existing configuration. |
| D2 | [Task gates](../code-review/architecture.md#task-gates) | extends-component | ReviewCouncil | 2026-12-26 | Documented | no ADR — ADR waiver: the existing corpus checks are reused. |
| H1 | [Task gates](../code-review/architecture.md#task-gates) | extends-component | ReviewCouncil | 2026-12-26 | Documented | no ADR — ADR waiver: the behavior extends the existing task-gate contract. |
