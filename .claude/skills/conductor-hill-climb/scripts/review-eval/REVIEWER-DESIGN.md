# Code Skeptic: the merged design

For the owner, 2027-01-01. Built beside the current version, which is unchanged. First tried on 2027-01-01 (rounds 9 to 12). It merges three things: the sceptical text and four tracks that scored best, the owner's research on how Anthropic, OpenCode and Google review code, and the results in [RESULTS.md](RESULTS.md). It replaces the workflow in [WORKFLOW-DRAFT.md](WORKFLOW-DRAFT.md).

**In one line:** keep the four sceptical finders, give the code finder a list of where a change in behaviour lands, and add one step at the end that joins, disproves and rates.

## The flow

```mermaid
flowchart TD
    A[Script: cut up the change, pick the rules that fit, find the plan] --> C[Code]
    A --> T[Tests]
    A --> D[Documents]
    A --> P[Plan]
    C --> S[Settle: join repeats, try to disprove, rate]
    T --> S
    D --> S
    P --> S
    S --> K[Script: every finding accounted for, every quote really in the file]
    K --> R[One report]
```

Four finders side by side, then one settler with a fresh memory. All are the same model. The finders look for problems and never argue one away. The settler argues and never adds one.

## What goes in

Ordered by how strong our own evidence is.

| What | From | Our evidence |
|---|---|---|
| The sceptical opening and the junior developer line, unchanged | Ours | Part of the two best runs: 8 of 11 on 844, 11 of 14 on 877 |
| Short text, four tracks, maximum effort | Ours; Anthropic also finds in parallel | The only changes that ever moved the score: from 10 to 32 of 57, then the two runs above |
| Only what the change did | Ours, OpenCode, Anthropic | All 57 accepted findings of Kilo on the first five changes are within three lines of a changed line |
| Each finder first reads what the change promises and what the old code did | Google, and stage 1 of the research | The plan track starts there. It found 3 of Kilo's problems on 877 that no other track did, one of them in code that the code track had open |
| The code finder follows changed behaviour to the other side, even when no signature changed | The research's table for cross-file inspection | The code track is our weakest: nothing on 877 that another track did not also find, and 13 of Kilo's 33 code findings not found in any round up to 8 (12 after round 10). By my reading 12 of those 13 fit a row of this table |
| A changed comment, summary or message is a promise, checked against the code | Google; `REVIEW.md` grades a wrong comment as major | No track has this job today: the documents track is handed `.md` files only |
| Test every promise word; try to fool each new check | Ours, from the misses on 877; Google asks whether a test fails when the code is broken | Aimed at two of the three misses on 877. Not tested |
| One settling step: join, disprove, rate | Anthropic's verify, deduplicate and rank | See below |

## The settling step

The research calls a separate verification step the most important thing to adopt. Anthropic's published reviewer and its product both have one. We have tried it on our own model before, and counted what it removed three times:

| Test | False findings removed | Real findings removed |
|---|---|---|
| First | 1 finding of 29 removed; 5 false ones stayed | not counted |
| Ninth | 1 of 11 | 0 of 36 |
| Eleventh | 7 of 26 | 1 of 41 |

So it will not remove many false findings, and on 877 there were few: none of 18 drawn at random was shown to be false. It earns its place with the two things that are wrong now:

- **Repeats.** About 24 of the 83 findings on 877 repeat another one.
- **Severity.** 16 of the 83 are Critical. In the ninth test the step lowered the severities, and the share of critical and major findings that were real went from 73% to 89%. It also lowered 4 of 20 serious ones to minor, which is the risk.

Three rules come from the research and from our own failures:

- **It does not see the finder's severity or track.** Those would steer it.
- **It drops a finding only with a copied line or a named search.** A script checks that the copied line is in the file. If it is not, or the finding is not mentioned at all, the finding stays as it was reported. A joined finding keeps every place that was reported, because in the fourth test joining moved one to the wrong file.
- **There is no list of unproven findings.** In round 6 that list swallowed three of Kilo's findings. What cannot be disproved stays.

## What stays out

| Idea from the research | Why not |
|---|---|
| A specialist for each subject (security, data, concurrency, speed) | That is the council, which stays as it is. Each specialist reads the same code again. The questions go into the code finder's list |
| A separate session for how files work together | Round 7 had one. It cost $1.48 and found none of Kilo's problems by itself. The code finder does this job |
| Twelve fields for each finding | The best runs used one line: where, what goes wrong, and when. The settler adds the fix |
| "Be certain before you report", told to a finder | Rules like this made finders hold back: round 5 fell from 12 to 8 code findings (part of that can be chance), and round 6 noticed five of Kilo's problems on 844 without reporting them as findings. This question belongs to the settler |
| Ignoring missing tests and problems that depend on the input, as Anthropic's published reviewer does | Most of what Kilo finds here is of those kinds |
| At most five Minor findings | 38 of Kilo's 71 accepted findings are suggestions, and two of our 11 matches on 877 were Minor. Minor ones get their own group at the end instead |
| Confidence and disposition as separate labels | The reviewer advises and a person decides. Severity is enough |
| A benchmark of 50 changes, repeated for consistency | The owner's rule is one run for each test. We have 71 accepted findings on six changes, and four changes kept unseen |

## The files, and why there is no skill

One call to one agent runs the review. The current version, the agent and the skill `kw-code-skeptic`, stays as it is, and so do `flow.md` and `flow-tracks.md`.

| File | What it is |
|---|---|
| [kw-skeptic](../../../../agents/kw-skeptic.md) | The parent agent: what a caller sends, the steps, and what comes back. It never reads the code |
| [kw-skeptic-worker](../../../../agents/kw-skeptic-worker.md) | The worker agent, started once for each list, and once to settle when there are findings. Plan and documents always have a list, code and tests only when the change touches them. Files that do not fit in one list of about 50,000 tokens go to the next one |
| [reviewer.md](../../../../kw-skeptic/reviewer.md), [settler.md](../../../../kw-skeptic/settler.md) | How a reviewer and the settler behave. They are opposites, so neither is in the worker's own text |
| [code.md](../../../../kw-skeptic/code.md), [tests.md](../../../../kw-skeptic/tests.md), [docs.md](../../../../kw-skeptic/docs.md), [plan.md](../../../../kw-skeptic/plan.md) | What to check in each part |
| [skeptic.py](../../../../kw-skeptic/skeptic.py) | The bookkeeping: it saves the change, writes the assignments, sends a worker back for files its answer does not name, numbers the findings and checks the settler's proof. It starts no model and no harness |

Decisions of the owner, 2027-01-01:

- **No checklist is a skill.** The description of a skill, like that of an agent, is in the context of every session. Two short descriptions are left.
- **A parent agent where a harness has one**, because it starts with a fresh context and can have its own model. Where it has none, or where an agent cannot start agents, the same text becomes a skill in the session of the person. The installer already makes that switch for other agents. It is not needed in this repository, where Claude and Copilot both have parent agents.
- **No harness depends on another one.** A script that started Copilot sessions was turned down for that reason.
- **Warp has no subagents**, so there the parts run one after the other in one session (`--alone`), and the report says so.

A dirty context cannot steer the workers: each one starts fresh, and its assignment is written by the script. The agent files name no model, because Claude and Copilot, which both read them, have different names for models.

The test kit has two kinds for this version: `team` makes the one call in Copilot, and `settle` runs only the settler's text on findings that are already saved.

## Two lines I proposed earlier and moved

- **"Leave out a problem that needs a setup nobody here would have"** was meant for every finder. It is the kind of rule that made finders hold back in rounds 5 and 6, so the settler has it now.
- **The meaning of Critical and Major** was meant for every finder too. `REVIEW.md` already defines severity, and repository rules belong there. The settler follows it, and our own wording only fills gaps.

`REVIEW.md` also says that an old problem in an edited file counts, while this review leaves old problems out. Every finder is handed both. On 877 they followed our text (81 of 83 findings are on the change), but the text now says which one goes first.

## How to test it

Steps 1 and 2 are done; [RESULTS.md](RESULTS.md) has them as rounds 9 to 11, and round 12 is the same change with a cheaper model. In short: the settler lost none of the 11 matches and left 10 Critical, and the whole flow found 8 of Kilo's 11 on 847. Step 3 is open.

1. **The settler alone, on the 83 findings of 877 that are already paid for.** Capped at $1.80, like every session: one that reaches its cap loses its whole answer. Good when it loses none of the 11 matches with Kilo, joins most of the 24 repeats, and leaves fewer than 16 Critical.
2. **The whole flow, once, on 847.** About $5 to $6, capped at $9.00. The score to beat is 6 of Kilo's 11. Findings are matched before and after the settler, so one run shows what each half does.
3. **If both are good:** one unseen change out of 837, 846, 848 and 860. Only those can prove an improvement, because this text was written after reading the misses on the others.

## What this does not settle

- **Cost.** 877 cost $4.40 and the settler comes on top, so this is still above the $3.00 target. The plan track is the dearest at $1.59. First get the catches, then look at whether plan and code can be one session.
- **The list for the code finder is a bet.** Round 5 also gave the code pass more questions, and it found fewer problems (8, from 12). That text was much longer and told the finder to prove each problem first. This one does neither.
- **Lost notes.** All four sessions on 877 had their memory shortened at least once, and they reported only at the end. Since round 12 a worker writes after each item. None of the three misses shows up in their messages, so there is no sign yet that this cost us anything.

## Sources

Read on 2027-01-01: Anthropic's [published reviewer](https://github.com/anthropics/claude-plugins-official/blob/main/plugins/code-review/commands/code-review.md) and [product description](https://code.claude.com/docs/en/code-review), OpenCode's [reviewer, v1.2.27](https://github.com/anomalyco/opencode/blob/v1.2.27/packages/opencode/src/command/template/review.txt), and Google's [what to look for](https://google.github.io/eng-practices/review/reviewer/looking-for.html). No text was copied from them. The other links in the owner's research were not opened.
