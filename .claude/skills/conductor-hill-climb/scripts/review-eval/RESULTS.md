# Cheap code reviewer: first test, 2026-12-27

**Result: no-go.** The draft reviewer caught 5 of 15 known bugs; the rule, written before any run, asked for at least 8. A 580-byte plain prompt caught 4 at less than half the cost.

| | Draft reviewer, with a second launch that checks its findings | Plain prompt |
|---|---|---|
| Known bugs caught as critical or major | 5 of 15 | 4 of 15 |
| Known bugs mentioned at any severity | 5 of 15 | 6 of 15 |
| Critical or major findings judged real | 22 of 28 | 19 of 22 |
| Serious false alarms on the clean change | 0 | 0 |
| Median Copilot AI units per change | 22.6 | 9.7 |
| Total Copilot AI units | 130.7 | 66.6 |

| Case | Known bugs | Draft | Plain |
|---|---|---|---|
| demo-201 | 1 | 1 | 1 |
| demo-219 | 1 | 0 | 0 |
| demo-223 | 2 | 2 | 2 |
| kw-722 | 7 | 0 | 0 (1 as minor) |
| kw-723 | 4 | 2 | 1 (1 more as minor) |
| kw-730-clean | 0 | 0 false alarms | 0 false alarms |

## What it shows

- The longer instructions and added checklists bought one more bug at the required severity.
- The second launch cost 47.7 units, 36% of the draft's total, and removed 1 of 29 serious findings. Five false ones survived it.
- Both reviewers found real problems that are not on the label list, so 5 and 4 of 15 understate what each finds.

## Limits

- One run per case, six cases, one model (`gpt-6.1-terra`). A one-bug difference is within noise.
- `kw-722` holds 7 of the 15 bugs.
- The draft was written after its author had read the labels. Five hints that came from them were removed before the first run; the bias that remains favours the draft.
- The judge did not know which reviewer wrote a finding, but questioned one label: `listing-order` (kw-722) causes no wrong order today. Without it the scores are 5 and 4 of 14, and the result is the same.
- Neither reviewer had the code or documentation lookup tools. The council was not run on these cases.

Copilot CLI 1.0.119-3. Rerun with `review_eval.py`; its header explains how.
