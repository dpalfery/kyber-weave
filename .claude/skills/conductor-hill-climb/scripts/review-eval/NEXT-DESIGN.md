# Reviewer design: list first, then check (narrow pass on hidden changes, not adopted)

It narrowly passed its hidden test on 2026-12-27, after a corrected scoring: 7 of 11 serious bugs, against 3 for the plain prompt, at eleven times the cost. Still open: whether several plain runs, joined, do as well for less. See the fourth test in [RESULTS.md](RESULTS.md).

What was tested in the end differs from the design below:

- Free tools, line patterns (`triggers.json`), technology questions (`questions/`) and `REVIEW.md` rules feed the list.
- Checks go out twelve at a time, and each answer must quote code that a script finds in the file.
- A second launch does try to refute findings, and a last one joins repeats.

The bug counts below predate the label audit: 12 of those 24 bugs are not real.

## Why the first two failed

The plain prompt was not short of context. Across 24 known bugs it reported 5 as serious and 3 as minor, and missed 16. In 15 of those 16 it had opened the file holding the bug. It wrote 1 to 9 findings per change however many bugs there were: 6 on the change with 7 known bugs, none of them a serious match.

The likely cause is that a reviewer asked to "find problems" stops after a handful. This is a theory until it is tested. The model is the other suspect: both tests used only `gpt-6.1-terra`.

## What is different this time

The reviewer no longer decides when it has looked enough.

1. **Free checks (no model).** Collect results from the existing gates, the slop scanners and `kyber-weave review suppressions`. List every changed block of code, with its callers. List which checklists apply.
2. **List (one launch).** For every changed block, write down what must be true for it to be right, without judging: what if this input is malformed, this call throws, the write half-finishes; which other place must change with it; which test fails if it is removed; who asked for it.
3. **Coverage check (no model).** A script rejects the list if any changed block has no entry.
4. **Check (one launch per batch of entries, fresh context).** Open the code and answer each entry: holds, or broken, quoting the lines. Only "broken" becomes a finding.
5. **Verdict (no model).** By rule, from severity.

There is no separate launch to refute findings. In the first test that step took 36% of the cost and removed 1 of 29 serious findings.

## What comes from where

| Source | Licence | Take | Leave |
|---|---|---|---|
| PR-AF | No licence file found | The idea of listing what the code relies on, then checking each; own wording only | Its text, server and 35-50 minute pipeline |
| open-code-review | Apache-2.0 | C# and TypeScript checklists; code, not the model, tracks coverage | The tool itself |
| pr-agent | MIT | "How could this fail, and which test would notice" | Diff-only view |
| Anthropic `code-review` plugin | Apache-2.0 | Quote the exact rule broken; ignore problems the change did not cause | Its rules to skip input-dependent bugs, missing tests and silenced warnings: most known bugs here are those kinds |
| Anthropic `claude-code-security-review` | MIT | Security categories, trusted-input rules and false-alarm list, loaded only when a change touches such code | One launch per finding |
| Claude Code's built-in `/code-review` | All rights reserved | Only what its public documentation describes | Its prompt text |
| Slop scanners (PRs 809 and 813, not merged) | n/a | Read their results; judge every silenced warning | Repeating their checks in the prompt |

Copied text keeps its copyright and licence notice.

## Test, in two steps

The 11 changes used so far are now for development only.

1. **Development, at most 150 units.** The three changes with 14 of the 24 known bugs (`kw-722`, `kw-723`, `kw-575`), where the plain prompt caught 1. Run the new method on today's model, and the plain prompt on a stronger model, to tell method from model. Continue only if one of them catches at least 7 of 14. The bugs are known to the author, so a pass proves nothing on its own.
2. **Real test, separate approval.** Six or more fresh changes, prompt and pass rule committed first, each run twice to measure run-to-run variation, with the council on some of the same changes.

Three launches or more per change will cost more than the plain prompt's 9.7 and 9.2 units. The target is a median of 40 or less, against 219 to 329 for the council.
