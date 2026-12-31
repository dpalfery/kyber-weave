---
name: kw-plan-and-execute
description: "Plans on one page, builds, checks and opens a draft pull request. Use when asked to deliver a user story, feature or unclear request, such as 'complete user story 414', or to run a finished spec. Do not use as the conductor or kw-conductor agent, which have their own plan rules, or for a single bug, pull request comments or writing a spec."
license: MIT
---

# Plan and Execute

One agent plans on about one page, builds, checks and opens a draft pull request. The plan is a thinking tool, not a deliverable: it lives in this session and in the pull request description, never in a file under the plan folder.

**Running as `conductor` or `kw-conductor`?** Stop here and follow your own instructions: they save a plan file, this skill does not.

**Given a finished spec?** Read [run a spec](./references/run-a-spec.md) now. It replaces steps 2 and 3, because the spec is the plan, and its closeout task replaces step 6.

**Moved up from a bug?** Plan from the evidence you already have, on the same branch. Skip step 1 and do not investigate again.

## 1. Start

Start the run and the tooling check if your agent instructions have not already done so: `kyber-weave run start --harness <your harness> --type <feat|fix> --slug <short-slug>`, then `docs_run_tooling_check_and_repair_code_index` with the printed `where` as `projectPath`. To run a spec committed on a branch the base does not have yet, add `--resume <that branch>`. Work only there. A failed check stops the run; report its `fix:` line.

Read the ticket or story in full if there is one. Its acceptance criteria are yours.

## 2. Look

Look only enough to plan: where the change goes, the pattern to follow, what could break.

- How something works: `docs_answer_question_from_repo_documentation`, one subject per question.
- Code: the `code_*` tools on kw-docs. `code_show_impact_of_changing_symbol` shows callers, tests and documents at once.
- Do not fetch coding standards yet. One targeted question is fine when a design choice depends on a repository rule.

Stop looking when you can write the plan.

## 3. Plan

Post the plan as a message in this form before you change any file, however clear the work looks. A sentence on what you are about to do is not a plan. At most one page (4,000 characters), no code and no file-by-file steps.

```text
Goal: <one sentence>
Constraints: <what must not change, decisions already made>
Acceptance criteria: <numbered, each one checkable>
Checklist: <3 to 8 short outcomes, in order>
Assumptions: <choices you made for the user, or none>
```

- **A person is here:** show the plan and wait for a yes. Use the harness's plan mode if it has one; otherwise post the plan in chat. Ask only questions whose answer changes the plan, each with your recommendation, in the same message.
- **Unattended:** post the plan and continue. Settle open questions with the safest reversible choice and list it under Assumptions.

If the work turns out to need several pull requests, plan the first one and say what is left.

## 4. Build

Work through the checklist test-first: write the test, see it fail for the right reason, make it pass. A finished spec that records another development mode overrides this. Run only the tests you touch.

Before you write code in a technology, call `docs_get_coding_standard_for_technology` for it once. A developer agent receives its standard with the handoff, so do not fetch it for work you delegate.

Follow the patterns already there. Build what was asked and nothing more; put other findings in the pull request notes. If a finding breaks the plan, change the plan in one line and carry on. Go back to the user only when the goal or an acceptance criterion would change.

## 5. Check

1. Run the repository's declared gates on every changed file and fix what they report.
2. Reread the request or ticket itself, not only your plan, which is shorter. Take each acceptance criterion and in-scope line in its own words, including who must be able to use the result, and name the evidence: a passing test, a command's output, or the screen or response you saw. A criterion with no evidence is not done.

Never run the full test suite; CI does. Never claim a result without its output.

## 6. Documentation

Call `docs_find_documents_citing_code_symbol` for the main symbols you changed and update those documents. Use `docs-dev` only when the change is substantial: a new component, a new decision record, or several documents. Then run `docs_validate_governed_document_schema` and `docs_detect_drift_between_documents_and_code` and fix what your change caused.

## 7. Deliver

**No code review.** Step 5 is the only check. Start no review skill or agent unless the user asks, even if the repository's rules require one for a change this size.

1. If you changed files since the gates last ran, run them again on those files.
2. Commit, then call `docs_push_run_branch_and_open_draft_pull_request` with `projectPath`, a one-to-three-sentence `summary`, the plan as `notes` (goal, constraints, assumptions, and each acceptance criterion with its evidence), and the `documentationImpact`. If it refuses, fix what it names and call it again. It opens pull requests on GitHub only: for another host, use the `kw-create-pull-request` skill with Draft set, and skip its pre-open review. Never merge.
3. Report the link, what you checked with its real result, your assumptions and anything left undone.
