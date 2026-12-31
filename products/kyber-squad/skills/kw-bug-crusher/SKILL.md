---
name: kw-bug-crusher
description: "Find one bug's cause, fix it and prove the fix. Use when one thing is broken: a failing test, a build error, a stack trace, a wrong result or a bad config value. Prefer it to `bug-crusher` unless the user names that one. Do not use for new features, refactoring, pull request comments, work needing a plan first or a failure inside a planned run."
license: MIT
metadata:
  author: dpalfery
  version: 0.1.0
---

# Bug Crusher

Find one bug's cause, make the smallest correct fix, and prove it. Write no plan file before moving up. Use your judgement; only the fixed rules and planning triggers are absolute.

Before you start, finish your repository's run setup and have the user's report with its raw error text.

## Reproduce

Run the reported command, or the narrowest one that shows the failure, and read the real output. If it does not reproduce, compare the failing version with the current and base ones, check the environment and recent changes, then try once more. Still nothing: stop with `BLOCKED` and say what is missing.

Only the reported symptom, from the reported steps, counts. If the code or a passing test already gives the right answer, the bug may be fixed: say which commit did it and stop with `BLOCKED`. Do not change the input or a test until something fails. That is a different bug: report it, and leave it alone.

## Find the cause

- Start where the bad value or state is created, not where it crashes.
- Check recent commits on those files.
- Form one hypothesis and run the cheapest check that could prove it wrong. Change one thing at a time.
- You have the cause when you can point to the line and explain every symptom.
- If the bug came back, find why the last fix failed.
- Name the wrong assumption behind the bug, then search the rest of the class and its callers for it. Fix every place that shares it; report other bugs.

## Fix and prove

1. Use a test that already fails on this bug, or write one and see it fail for the right reason before you fix anything. For a config, environment or build fault, skip the test and say why.
2. Fix the cause, not the symptom. Follow nearby patterns and do not refactor.
3. Run the reproduction again, then the tests around the change.
4. Commit the fix, with its test when you wrote one.

If a test looks wrong, change it only when a written requirement or document proves it, and quote that proof. Otherwise stop with `BLOCKED` and report the conflict.

## Who does the work

You, by default: another agent must reread the code. Hand work over only when that saves more than it costs. Line 1 of every dispatch is `KYBER-ARBITER: true`: it tells the dispatch hook the dispatch is Squad's, not another tool's.

- **`bug-crusher-investigator`**: when the search is wide or noisy, or you are stuck and it runs on a stronger model. It is expensive: send it once, with the branch, folder, failing, `HEAD` and base versions, and raw output, not your summary. Its verdict is advice.
- **`dev-easy`, `dev-medium` or `dev-hard`**: when you know the cause and the fix is long or needs a stronger model. Dispatch the one `docs_build_task_prompt_for_agent_dispatch` names for the technology and failed attempts. Head the dispatch `TECHNOLOGY:` and `FAILED_ATTEMPTS:`, then the cause, evidence, failing test and any prompt file to read first. In the body, state the failed-fix count, allow one attempt and ask for its output. Check the result yourself.

## Move up to planning

Before each fix or dispatch, check these. Stop with `TOO_LARGE` if, and only if, one is true:

- The cause is still unknown after a real attempt, including the investigator if it would help.
- Two fixes have failed, whoever wrote them.
- The fix changes security behaviour or a public API, or needs a data migration. Saved files that would stop reading or change meaning count as a migration.

The number of files is not a reason. Revert failed fixes and keep a good failing test. Move up once: plan from your result block, so nobody repeats the investigation.

## Fixed rules

- Never fix a bug you have not reproduced, even if you find another one.
- Never weaken, skip or delete a test to get a pass.
- Never claim a result without the output that shows it.
- Never run the full test suite. Run the tests around the change.

## Finish

`FIXED` still needs your repository's gates, documentation review and delivery. End with this block, and paste real output:

```text
RESULT:     FIXED | BLOCKED | TOO_LARGE
REPRODUCED: <command and key output>
CAUSE:      <one or two sentences with file:line, or UNKNOWN>
TEST:       <test that failed before and passes now, or why there is none>
CHANGED:    <files and commit>
VERIFIED:   <commands and key output>
ATTEMPTS:   <failed fixes and why, or none>
REASON:     <TOO_LARGE: which trigger. BLOCKED: what is missing>
```
