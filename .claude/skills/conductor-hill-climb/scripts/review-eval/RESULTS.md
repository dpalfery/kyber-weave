> **Read this first.** An audit on 2026-12-27 found that 12 of the 24 known bugs used in the first three tests are not real defects ([label-audit.json](label-audit.json)). They came from review-bot comments that led to a fix, and a fix was taken as proof. The bug counts in those three tests are therefore unreliable. On the audited labels, the third test's design caught 4 of 6 real bugs of any severity, not 5 of 14; counting only the serious ones, as the fourth test does, 2 of 2.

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

# Second test: the plain prompt on five new changes, 2026-12-27

**Result: no-go.** The prompt was unchanged. The rule was committed before the runs, and two of its four conditions failed.

| Condition | Needed | Result |
|---|---|---|
| Known bugs caught as critical or major | at least 5 of 9 | **1 of 9** (1 more as minor) |
| Critical and major findings judged real | at least 75% | **8 of 14 (57%)** |
| Serious false alarms on the clean change | at most 1 | 1 |
| Median Copilot AI units per change | at most 15 | 9.2 (52.3 in total) |

| Case | Known bugs | Caught |
|---|---|---|
| kw-754 | 2 | 1 |
| kw-575 | 3 | 0 (1 as minor) |
| kw-725 | 2 | 0 |
| demo-205 | 2 | 0 |

- The judge disputed both `kw-725` labels: `header-restore-escapes` does not happen with the shipped log reader, and `stop-becomes-allow` happens only on a failed append, with other code still denying the dispatch. Without either label the score is 1 of 7, and the result is the same.
- The clean change was not clean: the prompt found a real unrecorded bug in it (`ClaudeTranscriptMapper.cs`, a main-thread turn can be stamped with a subagent's id).
- The judge knew all findings came from one reviewer, but not their severities.
- Both tests together used 249.6 of the 250 units approved.

**Across both tests, one cheap pass finds real bugs but misses most of the known ones.** The council has not been measured on these cases, so this does not show that it would do better.

# Third test: list first, then check, 2026-12-27

**Result: no-go.** Development test on three changes whose bugs the author already knew. The rule was committed before the runs and needed 7 of 14 bugs and 60% real serious findings from one reviewer.

| | List then check, `gpt-6.1-terra` | Plain prompt, `claude-sonnet-5.6` | Plain prompt, `gpt-6.1-terra` (earlier) |
|---|---|---|---|
| Known bugs caught as critical or major | **5 of 14** | 2 of 7 (two changes only) | 1 of 14 |
| Critical and major findings judged real | 16 of 27 (59%) | 2 of 2 | see the first two tests |
| Units: kw-575, kw-723, kw-722 | 19.8, 23.8, 57.6 | 24.4, 49.7, not run | 9.1, 10.0, 19.9 |

- **Listing helped, checking did not keep up.** At least three missed bugs were covered by a listed check that was then answered "holds": the invented minimum token count (C028), the single image object (C031) and the blanket catch (C001). Two more were answered "broken" but reported as a different problem (C020, C003 and C006). So stopping too early is only part of the cause; wrong answers are the other part.
- **It overstates.** The judge rated 9 of its 16 real serious findings minor. On `kw-722` only 7 of 16 were real.
- **Budget overrun.** The round cost 175.3 units against 150 approved. The guard held back 15 units for each running launch and one cost 49.7. The default is now 50. The stronger model was therefore not run on `kw-722`, and cannot be scored against the rule.
- **Limits.** One run each; the author knew the bugs, which favours the new method; the judge was a fresh agent that saw neither reviewer nor severity. The CLI was 1.0.130-12, not the 1.0.119-3 used for the plain runs.

All three tests used 424.9 units.

# Fourth test: the full reviewer on eight hidden changes, 2026-12-27

**Result: a narrow pass, on a corrected scoring. Not adopted.** The full reviewer (`listed`) finds about twice as many real serious problems as the plain prompt, at about eleven times the cost.

**The first scoring was a fail** (6 bugs against 4, twice as many needed). It was looked at again because two judges had applied the "same file" part of the committed catch rule differently: one refused a match for it, another accepted one despite it. A fresh agent, who did not know who wrote what, then applied one written rule to every match and near-match. That second look happened after the first result was known, so weigh it accordingly.

A separate agent chose the changes and kept the bugs from the author. Design and rule were committed first. The catch rule was changed after the runs started but before any output was read, when the label audit showed that half of the older labels were wrong.

| Condition | Needed | Result |
|---|---|---|
| Audited serious bugs caught as critical or major | at least 6 of 11 | **7 of 11**, pass |
| Compared with the plain prompt | at least twice as many | **7 against 3**, pass |
| Critical and major findings judged real | at least 60% | **43 of 54 (80%)**, pass |
| False critical or major on each clean change | at most 2 | **0 and 0**, pass |

| How the bugs are matched | Full reviewer | Plain prompt | Twice as many? |
|---|---|---|---|
| Committed rule: same failure, same file, applied evenly | 7 of 11 | 3 of 11 | yes |
| Same failure, any file | 8 of 11 | 4 of 11 | yes, exactly |
| First scoring, applied unevenly | 6 of 11 | 4 of 11 | no |
| First scoring, labels before the audit (rule: 7 of 13; the file holds 14) | 7 of 14 | 4 of 14 | no |

| | Full reviewer | Plain prompt |
|---|---|---|
| Critical and major findings judged real | 43 of 54 | 23 of 27 |
| Judged real and rated critical or major by the judges too | 25 of 54 | 11 of 27 |
| The same, repeats removed | 22 | 11 |
| Units per change, median | 133.6 | 12.3 |
| Units, eight changes | 1,191.7 | 101.3 |

Bugs caught for each change, by the committed rule:

| Case | Units, full | Units, plain | Audited serious bugs | Full | Plain |
|---|---|---|---|---|---|
| kw-425 | 281.1 | 17.1 | 4 | 3 | 2 |
| kw-473 | 83.1 | 7.4 | 0 | 0 | 0 |
| kw-561 | 242.0 | 20.5 | 1 | 1 | 1 |
| kw-795 | 120.1 | 15.9 | 2 | 1 | 0 |
| kw-667 | 81.7 | 12.3 | 2 | 1 | 0 |
| kw-741 | 154.3 | 7.4 | 2 | 1 | 0 |
| kw-668-clean | 147.0 | 8.5 | 0 | 0 | 0 |
| kw-292-clean | 82.4 | 12.2 | 0 | 0 | 0 |

- **The two reviewers miss different bugs.** Ignoring the file, they caught 9 of 11 together. Nobody has tested whether several plain runs, joined, would do as well as the full reviewer for less.
- **The free tools found almost nothing.** On the 11 older changes, ReSharper, slopwatch and slop-scan hit none of the 12 real bugs. After the style rules are dropped, they made one point, on three versions of the same file.
- **"Clean" is not clean.** The judges found real problems in both clean changes, two of them major in `kw-292-clean`.
- **What fed the findings.** Of 599 checks, 434 came from the list agent's look at each block, 90 from its look at the whole change and 75 from the script. The script's 13% cost no model call to write and gave one known bug that nothing else in the full reviewer caught (`locator-not-updated`), but only 4 real serious findings on their own. The whole-change checks did best for their number: 17 real findings from 90. The effect of the technology questions and the `REVIEW.md` rules cannot be separated, because the list agent reads both.
- **Where the units went.** Checking 771.0, refuting 290.2, listing 104.6, joining 14.2, asking again 11.7.
- **The join step can move a finding.** It gave the `non-string-attribute` finding the place in `entry.ts`, although two checks had placed it in `otlp-sender.ts`.
- **It is noisy.** It wrote 151 minor notes, which only the bug matching looked at, and 10 of its 54 serious findings repeat another.

**Limits.** One run each, so a difference of two bugs is within noise. All eight changes come from this repository, and four are TypeScript later rewritten in C#; `REVIEW.md` was missing or much shorter then, so those rules were barely tested. slop-scan failed on the four TypeScript changes, because its report was cut at 64 KB; a rescan after the fix gave two more hits, both on `kw-425`. The judges did not know who wrote a finding or how severe it was rated.

This round used 2,570.6 units with its development runs (815.6 for replays, 456.0 for full development runs); all four tests used 2,995.5. The hidden changes are now known, so they count only as development from here: [cases-round4.json](cases-round4.json).

# Fifth test: three plain reviews joined, 2026-12-27

**Result: no-go by one bug.** Three plain reviews of each fourth-test change, joined by `merge.md`, were tested as a cheaper way to the same result.

| | Needed | Joined | Full reviewer (fourth test) |
|---|---|---|---|
| Audited serious bugs caught, same failure and file | at least 6 of 11 | **5 of 11** | 7 of 11 |
| The same, any file | reported only | 6 of 11 | 8 of 11 |
| Critical and major findings judged real | at least 60% | 33 of 40 (82%) | 43 of 54 (80%) |
| False critical or major on a clean change | at most 2 | 1 and 0 | 0 and 0 |
| Units per change, median | at most 45 | 37.3 | 133.6 |

- Three runs caught 5 where one caught 3, for 317 units in total against 1,191.7 for the full reviewer.
- 16 of the full reviewer's findings were mixed in to check the judges. They agreed with the earlier judges on 13; the other 3 changed between real and false, or between major and minor. So a difference of one bug or a few findings is within noise.

A sixth test, one checking agent for all questions of a change (`single`), was started and stopped at the owner's request before any run finished. Its rule is in `cases.json`. No result.

# Trial of the check loop, 2026-12-27

**Result: works, but costs more than batches, so the eight-change run was not started.** `loop` hands the saved questions to one continuing session, five at a time, and sends unanswered ones back once. One run, one change (`kw-741`, 59 questions), compared with the fourth test's batches of 12. No judges.

| | Batches of 12 | Loop |
|---|---|---|
| Units for checking, repeats included | 95.2 | **155.5** |
| Model requests | 60 | 74 |
| Questions asked again | 1 separate agent | 1 of 59 |
| Reported broken | 41 | 36 |
| The two questions that caught known bugs | broken, broken | broken, broken |

- The two agree on 52 of 59 questions: 14 of the first 20, 38 of the last 39. No sign of skimming late in the list.
- Every request reads the session's whole history again, and sessions grew to 120,000-186,000 tokens. They were replaced above 150,000, because prices double above 272,000.
- The sessions wrote 828,000 tokens to the cache but held 473,000 at the end, so much of the history was probably written twice after a resume. Without that, the loop would still have cost about 111 units.
- These eight changes have been used before, so later results on them are no longer from unseen changes.

# Code Skeptic baseline, 2026-12-27

**Result: 7 of 11 audited serious bugs for 126.4 units over the eight changes, median 15.2.** The `kw-code-skeptic` skill ran as one agent with one prompt, once per change. That ties the list-first reviewer at about a tenth of its cost.

| | Skeptic | Plain | Three plain joined | List-first |
|---|---|---|---|---|
| Serious bugs caught | 7 of 11 | 3 | 5 | 7 |
| Units, all eight | 126.4 | 101.2 | 317.0 | 1,191.7 |
| Critical and major findings | 35 | 27 | 40 | 54 |

- **Caught:** context-fields-unmapped, non-string-attribute, tool-time-counted-twice, update-orphans-edited-agent, remove-key-wrong-origin, install-invalid-endpoint, scope-rule-ignores-extra-files. The last-but-one is a single sentence inside the remove-key finding, so a strict count is 6.
- **Missed:** default-export-shape, unbounded-events (it names the untrimmed array, but for stored content, not memory growth), locator-not-updated, history-omits-extra-files.
- **Not comparable in full:** the lead scored it, not blind, while blind judges scored the others. Nobody has judged whether its 35 critical and major findings are real. The clean change `kw-292-clean` got three majors, `kw-668-clean` none.
- One run per change, on changes used before. Section 10 of the skill, on reviewing without logs, was written by the lead after seeing these bugs; it names none of them.

# Seventh test: the skeptic with a condensed list, 2026-12-27

**Result: go. The list version caught 7.7 of the 11 audited serious bugs per run, against 6.0 without it, for a third more.** Three runs of each on the same eight changes. `skeptic-list.md` tells the same single agent to write what must be true for every block, then prove each line and show the list.

| | Needed | Skeptic | Skeptic with list |
|---|---|---|---|
| Serious bugs caught, runs 1 to 3 | | 7, 6, 5 | 7, 7, 9 |
| Average | at least 1 more | 6.0 | **7.7** |
| Caught in any run | reported only | 7 | 9 |
| Units per change, median | at most 2 times | 16.0 | 21.1 |
| Units per round of eight | reported only | 131 | 169 |
| Critical and major findings on the clean changes, three runs | at most 1.5 times | 10 | 12 |
| Critical and major findings per round | reported only | 33 | 45 |

- The list version alone caught `locator-not-updated` (2 of 3 runs), which needs a look outside the change, and `unbounded-events` (1 of 3).
- Neither caught `default-export-shape`. `history-omits-extra-files` was found by both, but only ever as minor, so it does not count.
- Its lists had 12 to 30 lines and marked about half of them broken, except on `kw-668-clean`.
- **Limits:** the lead scored the reviews shuffled and unlabelled, but had read skeptic run 1 before. Whether the other findings are real was not judged; a third more serious findings may include more false ones. The ranges touch (5-7 and 7-9), these changes have been used before, and the list section was written after seeing the bugs.

The list is now section 11 of the skill, word for word, so a `skeptic` run includes it. The version without it, `skeptic-list.md` and the `skepticlist` runs are in commit `12275ac69`.

# Eighth test: are the skeptic's findings real, 2026-12-27

**Result: go. 36 of the 49 critical and major findings are real (73%).** Two fresh judges, not told who wrote what, judged every critical and major finding from the list version's run 1.

| | Needed | Skeptic with list | List-first | Three plain joined | Plain |
|---|---|---|---|---|---|
| Judged real | at least 60% | **36 of 49 (73%)** | 43 of 54 (80%) | 33 of 40 (82%) | 23 of 27 (85%) |
| Real and serious in the judges' view, repeats removed | reported only | 19 | 22 | not counted | 11 |
| False on each clean change | at most 2 | 1 and 0 | 0 and 0 | 1 and 0 | |
| Units per change, median over all runs | reported only | 21.1 | 133.6 | 37.3 | 12.3 |

- **It overstates severity:** 16 of the 36 real ones are minor in the judges' view, and none of its 13 "critical" findings was judged critical (8 major, 2 minor, 3 false).
- **The 13 false ones** are mostly inputs that do not occur, behaviour from before the change and documented choices. Nine are in `kw-473` and `kw-561`.
- 12 findings from round 4 were mixed in: the judges agreed with the earlier ones on real or false for 11, and on serious or minor too for 10.
- One run judged. The columns come from three separate judging rounds, so small differences between them mean little.

# Ninth test: a second agent that drops false findings, 2026-12-27

**Result: no-go. It dropped 1 of the 11 false findings; the rule needed 6.** `second-look.md` ran on the 49 findings judged in the eighth test, with the kw-docs question tool available.

| | Needed | Got |
|---|---|---|
| False findings dropped | at least 6 of 11 | **1** |
| Real findings dropped | at most 3 of 36 | 0 |
| Units added to a typical change | at most 10 | 11.8 |

- **It lowered severities instead.** After it, 27 findings were still critical or major: 24 real and 3 false (89% real, from 73%). But 4 of the 20 real and serious ones were lowered to minor.
- The docs tool was asked 67 times and settled one finding, which rested on a decision record. The other false findings were mostly inputs that do not occur, or choices explained only in the request, the plan or a comment.
- The owner has ruled that a problem which was there before counts when the change edits its file. Two of the 13 findings judged false were called false partly for that reason; on a fresh judgement the eighth test's 73% could rise to at most 78%.

# Tenth test: ten unseen changes, 2026-12-27

**Result: no-go on the rule set beforehand. The skeptic met three of the four conditions and failed the one on clean changes.** One run each; findings judged blind by three fresh agents (`judged-round10.json`). The skill was the version in `4130919c4`: with the list and the ownership rule, before the repository rules moved to `REVIEW.md`.

| Condition | Needed | Skeptic | Plain prompt |
|---|---|---|---|
| Serious bugs caught, of 15 | at least 8, and more than plain | **10**, pass | 7 |
| Critical and major findings judged real | at least 60% | 41 of 67 (61%), pass | 25 of 33 (76%) |
| False ones on each clean change | at most 2 | **4** and 1, fail | 1 and 1 |
| Median units per change | at most 30 | 20.8, pass | 10.4 |

- On unseen changes the skeptic is less precise than on the reused ones: 61% real, against 73%. Another run could fall below 60%.
- Counting every distinct real problem the judges called critical or major, the lead is small: 20 for the skeptic, 18 for plain, at twice the cost.
- Judges called only 20 of the skeptic's 67 critical and major findings critical or major; for plain it was 18 of 33.
- Its 26 false findings, by reason: 12 need an input that nothing in the code or fixtures was shown to produce (the judges could only answer real or false, so some of these are unproven rather than wrong), 10 are choices already explained in the request, plan, comments or documents, and 4 misread the code or missed that something else handles it.
- 61% is not a firm pass: one more finding judged false gives 59.7%. Ten caught is firmer: without the finding counted twice and one loose symlink match it is 8, still above plain.
- The skeptic also reported that uninstall deletes a settings file holding the user's own settings. The bug list had it as unproven, so it earns no credit here; dpalfery/kyber-weave#820 has since reproduced it.
- It missed five known serious bugs. Three were in files of `kw-251` that the change edits but were there before it.
- One finding describes two known bugs in `kw-19`, and both are counted as caught.
- Judges agreed with earlier judgements on real or false for 11 of 12 repeats, and on severity for 10.
- The known-bug lists were made by agents reading the code; nothing was run. A later session showed that the commented-list bug no longer happens on main, but the old code confirms it at the reviewed commit.
- The failed condition holds. Two of the four false findings on `kw-407-clean` were close calls. Running the file-reading one on Node 26 showed the caller does receive the error, so it is false; if the other were real there would still be 3, over the limit of 2.
- `kw-407` was not clean after all: the judges confirmed two serious problems in it that the bug list had missed.

# Eleventh and twelfth tests: the judges' instructions as a check before findings are sent, 2026-12-27

**Result: the instructions work, but only on a stronger model.** `verify.md` ran on the skeptic's 67 findings from the tenth test, first on the reviewer's own model and then on another. The judges' known-bug list was left out.

| | Needed | gpt-6.1-terra | claude-sonnet-5.6 |
|---|---|---|---|
| False findings dropped, of 26 | at least 13 | 7, no-go | **17**, go |
| Real findings dropped, of 41 | at most 4 | 1 | 1 (minor) |
| Judged critical or major dropped, of 20 | at most 1 | 0 | 0, two lowered to minor |
| Median units added per change | 15, then 40 | 11.8 | 34.4 |

- With the stronger check, 20 findings stay critical or major: 18 the judges also called critical or major, 1 real but minor, 1 false. That is 95% real, from 61%.
- A review would cost about 55 units: 21 for the skeptic and 34 for the check.
- Limits: the judges were also Claude models, so some of the agreement may be shared judgement and not truth. These changes are no longer unseen. One run each. The second rule was set after the first had failed.
- The skeptic's findings came from its version before it was told to prove inputs and look for decisions, so the two changes have not been tested together.

# Thirteenth test: the skeptic plus its check on ten more unseen changes, 2026-12-27

**Result: no-go by one bug. The pair caught 9 of the 21 serious bugs and needed 10; it met every other condition.** One run each, judged blind by three fresh agents (`judged-round13.json`).

| | Needed | Pair | Skeptic alone | Plain prompt |
|---|---|---|---|---|
| Serious bugs caught, of 21 | at least 10, and more than plain | **9**, fail | 11 | 8 |
| Critical and major findings judged real | at least 75% | **16 of 16**, pass | 28 of 49 (57%) | 18 of 34 (53%) |
| False ones on kw-409 and kw-536 | at most 1 each | 0 and 0, pass | 4 and 1 | 2 and 3 |
| Median units per change | at most 70 | 49.8, pass | 21.2 | 11.4 |
| Distinct real serious problems reported | | 12 | 14 | 9 |

- The check cost two known bugs, both in kw-253: one it lowered to minor, one it called false. The skeptic never reported the other ten, four of them in kw-669.
- The check called 14 of the skeptic's 21 false findings real but minor, so they are kept out of the serious list but not out of the report. Only the serious list was tested.
- The two new rules in the skeptic (prove the input, look for a decision) made no visible difference: 57% real, against 61% before, on different changes.
- Every serious bug the plain prompt caught, the skeptic caught too.
- Judges agreed with earlier judgements on 10 of 12 repeats; both differences were a minor problem now called false.
- The check and the judges are Claude models, so their agreement is not fully independent. The findings themselves came from a GPT model.
- **Finding bugs is a tie with plain, not a near miss.** 9 against 8 is within the spread of single runs, and one of the 9 was a close call on the file.
- **What it misses is old bugs.** Over tests ten and thirteen together (one bug counts in two changes):

| Serious bugs | Skeptic alone | Plain prompt |
|---|---|---|
| Caused by the change, 22 | 18 | 15 |
| There before, in a file the change edits, 14 | 3 | 0 |

- **Why it misses them, corrected after reading the run logs.** An earlier version of this note said code outside the diff was never checked. The reviewer opened the defective lines for six of the ten misses (all four in kw-669, the double count in kw-404, and the harness tab in kw-87, although in two of these it never opened a second file the bug also depends on). For the kw-253 date window it opened the function but not the caller's line. For three (the kw-253 reasoning and rollup bugs, and the kw-257 turn link) it never opened the defective lines. Its CHECKED list has no line asking about most of the bugs it had on screen, so reading more of each file would not fix most misses.
- The reviewer ran at medium reasoning effort (the tool's default); effort has not been tested. The judges and label agents were `claude-opus-5-6`.
- In the eight-change repeat test, about 11 of the 42 serious findings in the second run were not in the first, on unchanged code (counted by reading, before any check).
- The pair caught 7 of the 11 the change caused in this test and 2 of the 10 older ones.
- 12 of the 16 findings sent match a known bug; for 7 of those the bug list rests on an agent's own reading, and for 5 on a review comment or a later fix.
- The check was told nothing about the known bugs, and the judges were. That may explain the bug it called false (Q013): the judges rejected a similar claim about identical counters elsewhere in the same change.

# Fourteenth test: mai-code-2 as the reviewer, 2026-12-27

**Result: no-go. It caught 3 of the 21 serious bugs, against 11 for `gpt-6.1-terra`, and none that `gpt-6.1-terra` had missed.** Same skeptic instructions, same ten changes, one run each, no check. Judged blind by two fresh agents (`judged-round14.json`).

| | Needed | mai-code-2 | gpt-6.1-terra |
|---|---|---|---|
| Serious bugs caught, of 21 | more than 11 | **3**, fail | 11 |
| Critical and major findings judged real | at least 57% | **12 of 28 (43%)**, fail | 28 of 49 (57%) |
| Median units per change | | 17.0 | 21.2 |

- Of its 12 real findings the judges rated 5 major and 7 minor.
- Half the token price did not halve the cost, and each run took about twice as long.
- Judges agreed with earlier judgements on 10 of 12 repeats for real or false, 9 on severity.
- To settle: R035 (kw-409) says the Command Code status bar reads the wrong field name for cached tokens. The judge called it real and major from the repository's own session parser; the bug list had called the same point unproven, because the fields passed to the turn hook are not documented.

# Why the catch rate looks low, 2026-12-27

Counting over tests ten and thirteen together (36 serious bugs, the current model, before the check). The split was made after the results were known.

| Serious bugs | Skeptic | Plain prompt |
|---|---|---|
| Raised at the time in a review comment, 9 | 8 (89%) | 7 (78%) |
| Caused by the change, 22 | 18 (82%) | 15 (68%) |
| There before, in a file the change edits, 14 | 3 (21%) | 0 |
| All, 36 | 21 (58%) | 15 (42%) |

- A catch rate measured against what other review tools reported is far higher than one measured against this list, which also holds bugs found by later fixes and by deep reading.
- By the same strict standard 30 of the 70 audited review comments on these changes were real (43%), so the share judged real is strict too.
- Setup: no diff was cut short by the tool. In kw-669 `gpt-6.1-terra` never opened 632 of 1,696 diff lines, all in test files; its four missed bugs there are in product code it did open.
- This does not explain `mai-code-2`: it opened every diff in full and still caught 3 of the 11 bugs the changes caused. It has only been run with the long skeptic prompt.

# Trial of the enforced list, 2026-12-27

**Result: it covers the whole change, but caught none of the four serious bugs it was tried on.** `enforced` hands the skeptic a list its script made (every changed function, test file and other file), checks each answer and sends back what it cannot accept. One run on kw-669 with `gpt-6.1-terra`, read by the lead, not judged.

- 31 of 31 parts answered; 3 were sent back once. 83.7 units in two sessions, against 25.9 for the skeptic without enforcement.
- One critical and two major findings. All three repeat claims the blind judges called false in the thirteenth test (Q080, Q083, Q087).
- Two of the known bugs are in functions it answered for. One is in a function of an edited file that the change did not touch, so it is not on the list. One is a missing case for an event no function handles.
- Its MUST lines are one summary sentence, not the separate cases the skill asks for. The script does not notice that.
- TEST GAPS names 13 functions with specific cases. Nobody has judged whether those are right.

## The same trial with the skeptic as its own agent, 2026-12-28

**Result: no better, 0 of 4 again.** `persona` gives Copilot the skill text as the agent's own instructions instead of at the top of the first message, and asks for anything else noticed. The log shows the agent was loaded in both sessions. One run on kw-669, same model and list, read by the lead, not judged.

- 31 of 31 parts answered, none sent back. 111.0 units against 83.7.
- The same critical and two major findings as the `enforced` run, all matching claims already judged false (Q080, Q083, Q087). The plain reviewer had raised the same three (Q084, Q085, Q081).
- NOTICED added no finding on any of the four known bugs.
- Two things changed at once (where the text goes, and NOTICED), and it is one run, so small effects cannot be seen.

# Four models in the enforced loop, 2026-12-28

Set before the runs. `enforced` runs once on kw-253 and kw-577 with each of `gpt-6.1-terra`, `gpt-6.2-sol`, `gemini-4-neon` and `gemini-helium`, at the tool's default effort. These two were chosen because earlier reviewers caught some of their known bugs and missed others. A blind judge rates every critical and major finding from all four in shuffled order, with already-judged findings mixed in.

- **The loop helps** if terra catches more of the serious known bugs than the skeptic without it did on these two changes in the thirteenth test.
- **A model is worth a full test** if it catches at least two more serious known bugs than terra here, with no lower share of real findings and at most 300 units a review.
- Two changes and one run each show large differences only.

**Result: neither half of the rule is met.** The loop did not help terra, and no model earned a full test. Sol came closest.

| On kw-253 and kw-577 | Serious known bugs, same file (any file) | Critical and major findings | Real | Units |
|---|---|---|---|---|
| terra, skeptic without the loop (thirteenth test) | 4 of 7 | 11 | 7 (64%) | 21.1 and 25.0 |
| terra, loop | 3 of 7 (3) | 8 | 6 (75%) | 61.7 and 59.3 |
| `gpt-6.2-sol`, loop | 4 of 7 (5) | 16 | 10 (63%) | 79.6 and 68.3 |
| `gemini-4-neon`, loop | 1 of 7 (1) | 4 | 2 (50%) | 203.8 and 134.0 |
| `gemini-helium`, loop | 1 of 7 (1) | 5 | 2 (40%) | 63.5 and 44.8 |

- Sol needed two more than terra and has one more. It would have two if a finding that cites another file counted. Its share of real findings is also lower.
- Sol is the first reviewer to report `claude-reader-ignores-date-window`. Two serious bugs in kw-253 have still never been reported by anyone.
- Every model answered every part. Neon answered all 23 parts of kw-577 and reported no findings at all; Helium reported only minor ones.
- Two judges, one for each change. On 11 findings judged before they agreed on real or false for 8; the other 3 went from false to real, so the real shares may be a little high.
- Findings are saved in `judged-round15.json`. The number is not the test number: these are not findings of the fifteenth test below, which was not judged. One run each on two changes: small differences mean nothing.

# Fifteenth test: gpt-6.2-sol without the loop, 2026-12-28

Set before the runs. `skeptic` runs once on each of the ten changes of the thirteenth test with `gpt-6.2-sol`, using the skill text of commit `99bfa90c7`, the same prompt `gpt-6.1-terra` had there. Terra caught 11 of 21 serious known bugs, 57% of its serious findings were real, at a median of 21.2 units.

- **Sol replaces terra** if it catches at least 13 of 21 in the same file, with at least 57% real, at a median of at most 300 units.
- The owner's target is still 90% caught (19 of 21) and under 10% false.

**Not scored.** The ten runs were made (533.5 units, median 49.1, 89 critical and major findings), but the owner stopped the judging to change the design.

# Plan and standards instead of the list loop, 2026-12-28

The owner's design: the skeptic gets the plan, splits the change by technology, and checks each part against that technology's standard, fetched with the kw-docs tool `docs_get_coding_standard_for_technology`. The list loop, its script and the `enforced` and `persona` kinds are removed; commit `3e9e30473` still has them.

Before this, no plan was handed over. On the ten changes of the thirteenth test, terra opened the change's own plan in one of the five that had one.

First trial, `gpt-6.1-terra`, one run each on kw-536 and kw-669, read by the lead, **not judged**:

- Both reviews opened the plan and fetched the standards for the technologies in the change (TypeScript and test; C# and test). 17.3 and 27.7 units.
- kw-536: reports its one known bug. kw-669: reports the prompt half of `background-return-judged-without-caller-or-headers`, a serious bug no reviewer had reported before. It misses the other three.
- kw-669 also repeats three claims judged false before (Q080, Q083, Q087).
- New kinds of finding: a broken logging rule and a broken test-path rule, each naming its source, and a plan condition that was not met.
- Five of the ten changes have no plan in them, and the older trees declare fewer standards (often only C# and test), so TypeScript changes there have none to check against.

## Sixteenth test: plan and standards on all ten changes

Set before the other eight runs. `skeptic` with the skill at the commit of this line, `gpt-6.1-terra`, one run each; the two trial runs above count as the runs for kw-536 and kw-669. Blind judges rate every critical and major finding. The spending cap for these runs is 600 units, set by the owner.

- **The design is better** than the skeptic without plan and standards if it catches at least 13 of the 21 serious known bugs in the same file (11 before) with at least 57% of its serious findings real.
- Reported apart: findings that break a written standard or the plan, and how many of those are real.
- The owner's target stays 19 of 21 and under 10% false.

**Result: no-go. 11 of 21, the same as without the plan and standards; 13 were needed.**

| Terra, ten changes | Serious known bugs | All known bugs | Serious findings real | Judged critical or major | Median units |
|---|---|---|---|---|---|
| Without plan and standards | 11 of 21 | 15 of 38 | 28 of 49 (57%) | 14 | 21.2 |
| With plan and standards | 11 of 21 | 13 of 38 | 33 of 45 (73%) | 13 | 22.5 |

- One more known bug, `billing-header-shown-twice-for-own-turn`, appears only in a finding judged false (its second claim was judged true), so the all-known count leaves it out, as the earlier rounds would.
- Gained `background-return-judged-without-caller-or-headers`, lost `ensure-reverts-edits-made-during-sync`. The other ten are the same, and the same nine serious bugs are missed by both.
- **The rise from 57% to 73% is not established.** These judges disagreed with the earlier ones on 7 of 18 repeated findings: 5 went from false to real, 2 from real to false. On those 18 the same text gains three real findings from the judge alone. A share judged this way cannot measure a target of under 10% false.
- 20 of the 33 real findings are minor in use, though reported as critical or major.
- All ten fetched the declared standards, all five plans were opened, and nine of ten saw every changed line; kw-253 missed 130 of 811.
- Total 215.1 units for the ten. Findings are in `judged-round16.json`.

# The new judge against the owner's marks, 2026-12-31

`judge/judge.py` on the 15 claims behind the owner's 12 marks. Judge: `claude-sonnet-5.6` in Copilot CLI 1.0.130-12, because Copilot does not offer Opus here. The instructions were committed before the first run and not changed after it. Every answer is in `judge/judged-marked.json`.

**Result: failed. 6 of 12 marks match; 10 were needed.** No mark was swapped between "wrong" and "worth fixing". No score from this judge can be trusted yet.

| Mark | Owner | Judge | Why they differ |
|---|---|---|---|
| 1 malformed metric accepted | worth fixing | nitpick | Two judges to one: only a broken sender does this |
| 2 fixed path in a test | nitpick | nitpick | |
| 3 unescaped path in a suggested command | worth fixing | worth fixing | |
| 4 missing hint in the health check | worth fixing | worth fixing | |
| 5 four missing test cases | nitpick | worth fixing, all four | The judge says three of the cases hide a real fault in the code |
| 6 comment contradicts the code | worth fixing | worth fixing | |
| 7a prompt text lost | worth fixing | cannot happen | The judge found nothing that sends the header and prompt text as one part |
| 7b header shown twice | nitpick | worth fixing | It happens on ordinary turns. The known-bug list has it as a bug too |
| 8 status bar cut off | by design | worth fixing | The file says the host cuts the row and that the bar stays compact. The judge says that does not choose to lose the last segments |
| 9 quoted git paths | wrong | wrong | |
| 10 two calls merged | by design | worth fixing | The judge followed the design's rule that a decision never excuses lost data |
| 11 indentation | nitpick | nitpick | |

- **It reads the code well and weighs badly.** On whether a claim is true it agrees with the owner on all 12, but only one of the 12 is wrong, so this says little about finding wrong claims.
- **Two misses follow a written rule that the mark goes against**: 10 (lost data is never by design) and 7a (an input must be shown to happen). Counting both as matches gives 8 of 12, still a fail.
- The two judges agreed on every claim for true, can happen, by design and belongs. On severity they agreed on 10 of 14 (71%; 85% needed), so severity fails without the marks too.
- **Price: 262.3 units ($2.62) for 15 claims, about $0.17 a claim** for two judges and a third where needed. The newest reviewer has 62 findings and about 104 missing test cases, so about 170 claims and $30. These claims came about two to an agent; full batches should cost less.
- Splitting one review gave 11 claims, the number counted by hand. The two matching agents agreed on all 15 claims, with only one real match among them. Together with a model check these cost 51.6 units.

Next, by the design: correct the instructions and test them on **other** findings, which need new marks from the owner. Correcting them until these 12 match would prove nothing.

# Against Kilo's first reviews, 2026-12-31

The owner stopped the judge and chose a simpler test: run our reviewer on the commit Kilo first reviewed, and treat what Kilo found and we did not as the feedback. Repeat until we are close to Kilo.

Five merged pull requests (844, 847, 849, 859, 872), `skeptic`, `gpt-6.1-terra`, one run each. Kilo's first reviews hold 58 findings; the author fixed or accepted 57, which is the list. A match is the same failure in the same place, compared by hand by the lead, who also wrote the instructions. The changes are in `cases-kilo1.json`; each finding, and the rounds that caught it, are in `kilo-round1.json`.

| | Round 1: the skill as merged | Round 2: three additions |
|---|---|---|
| Kilo's accepted findings also found | 10 of 57 (18%) | 9 of 57 (16%) |
| Of those Kilo marked warning or critical | 6 of 27 | 5 of 27 |
| Code / tests / documents | 7 of 30 / 2 of 15 / 1 of 12 | 6 of 30 / 2 of 15 / 1 of 12 |
| Lines reported | 50 | 63 |
| Cost for each review | $0.29 | $0.34 |

**Round 2 did not help.** The additions were: walk each changed function through its failures, check every changed statement in a document against the code, and ask what broken code would still pass each test. The reviewer wrote more, but not more of what Kilo found. The two rounds together found 12 of 57, so luck between runs is as large as the effect of the text. The additions stay in the skill for now, unproven.

- **Kilo is not a complete list either.** Of the findings only we made, six were checked. Four are real: a failed re-import after a clean reported as success (872, fixed later), the receiver left paused when pausing fails (872), and two that are still in `main` on this date: updating a parent session drops its unchanged child's parent link, and a harness that reports zero cache reads shows no cache hit rate (859). Two follow a decision in the code or its tests. The rest were not checked.
- **The setup shortened REVIEW.md in both rounds.** It left out "Unbounded work", among others, which covers at least three of Kilo's findings. Runs prepared from now on get the whole file.
- 848, 837, 846 and 860 are kept unread by the reviewer, to confirm an improvement on changes it was not tuned on.

## Round 3: who wrote the code, and the whole REVIEW.md

The owner's instruction was added to the skill: the code was written by a junior developer or a weak model, assume it has bugs, review every touched file, and do not stop until every outcome is checked. The reviewer also got the whole REVIEW.md for the first time. Same five changes, model and matching by hand.

| | Round 1 | Round 2 | Round 3 |
|---|---|---|---|
| Kilo's accepted findings also found | 10 of 57 | 9 of 57 | 10 of 57 |
| Of those Kilo marked warning or critical | 6 of 27 | 5 of 27 | 6 of 27 |
| Code / tests / documents | 7 / 2 / 1 | 6 / 2 / 1 | 7 / 2 / 1 |
| Lines reported | 50 | 63 | 56 |
| Cost for each review | $0.29 | $0.34 | $0.45 |

**The instruction did not bring it closer to Kilo.** Two of the ten matches are loose: the missing test for a gate path that cannot be resolved (847) and the missing test for empty context peaks (859). One match is new, the reused process id (844). All three rounds together found 13 of 57, so running the same reviewer again does not add much either. The whole REVIEW.md did not help with unbounded work: none of those findings was made.

- **It reads the place and misses the problem.** Of the 47 misses, 38 were at a line the reviewer had opened in the file itself, and the other 9 were in the diff, which it read in full each time.
- **It does not do what the instruction asks.** On 849, 859 and 872 it lists files it did not finish. It opened 11 of the 30 changed files on 872 and 16 of 26 on 859.
- **It thinks little.** Every run used Copilot's default effort for this model, `medium`, and wrote 6,700 to 14,700 tokens. Kilo's comments say it runs `muse-ember-1.1`, which Copilot does not offer. On 844 its last re-check, of a small update, wrote 19,900 tokens. The tokens of Kilo's first reviews are not known.
- **Too many false alarms.** The 23 critical and major findings outside the test gaps and the placement and seam rules that Kilo did not make were checked against the code by the lead: 10 are real, 9 follow a written decision or need a state nobody could show, and 4 are not settled. The nine: 844 `ParentProcessWatch.cs:52`; 847 `GateRunService.cs:510`; 849 `ArbiterHostConfig.cs:61`, `HookCommand.cs:700`, `ArbiterPromptHooks.cs:203`, `ProjectDispatchHookProbe.cs:278` and `:418`; 872 `DashEndpointMappings.cs:992` and `CleanService.cs:278`.
- **Real and still in `main` on this date**, beside the two above: the receiver stays paused when the flush inside the pause fails (`CleanService.cs`), and neither clean dialog says what a clean keeps, although 872 says both do.

The three rounds used 541.1 units ($5.41). The next thing to try is more thinking effort with the same text, before a stronger model or separate passes for code, tests and documents.

## Round 4: maximum effort, and one pass each for code, tests and documents

Same five changes and model. Each change got three reviews: the whole skill plus `pass-code.md`, `pass-tests.md` or `pass-docs.md`, at effort `max`. The findings of the three are joined and matched by hand.

| | Round 3 | Round 4 |
|---|---|---|
| Kilo's accepted findings also found | 10 of 57 | 32 of 57 |
| Of those Kilo marked warning or critical | 6 of 27 | 15 of 27 |
| Code | 7 of 30 | 13 of 30 |
| Tests | 2 of 15 | 8 of 15 |
| Documents | 1 of 12 | 11 of 12 |
| Lines reported | 56 | 401 |
| Cost for each review | $0.45 | $4.85 |

**This is the first change that brought it closer to Kilo.** Two matches are loose: the process-id parser test without a case that must succeed (844), found as a missing overflow case, and the earlier-work text without a size limit (849), found as a wrong statement in a document. Three findings of earlier rounds were missed this time (one each of 849, 859 and 872).

- **Both changes seem to help, on little evidence.** One pass at maximum effort was finished for two changes only, 844 and 847: 9 of 22, against 6 in round 3 and 13 with three passes. The owner stopped the other three: from now on one run for each change of the instructions, with no comparison runs.
- **Most of the extra lines are true.** Of 24 drawn at random, eight from each pass, and checked against the code: 14 are real and useful, 5 are true but nitpicks, 3 are false and 2 are not settled. Two of the false ones and both unsettled ones are from the code pass. With so few, the shares are rough.
- **The same false alarms came back.** 844 `ParentProcessWatch.cs:52` and 872 `DashEndpointMappings.cs:992` were already judged false in round 3.
- **The code pass looks away from the change.** 79 of its 144 findings are not within ten lines of a changed one. On 859 that is 27 of 45, while it found 2 of Kilo's 8 code findings there.
- **It costs too much.** $4.85 is above the owner's $3.00. The passes used 2,422.6 units, the two finished comparison runs 348.6. A first start was stopped before any report, after 553.5 units.

Next: `pass-code.md` now asks for the changed functions first, with an answer for each, and leaves out what cannot happen in normal use. Its questions follow the kinds of problem round 4 missed, so a better score on these five changes proves little until the unseen 837, 846, 848 and 860 confirm it.

## Round 5: the code pass with stricter instructions, no better

Only the code pass was run again, once on each of the five changes, with the same model and effort. `pass-code.md` (commit `f09617936`) asked for the changed functions before anything older, one written line for each of them, a normal use that makes each finding happen, and a search for a decision behind it.

| Code pass alone | Round 4 | Round 5 |
|---|---|---|
| Kilo's 30 accepted code findings also found | 12 | 8 |
| Of those Kilo marked warning or critical, of 17 | 6 | 6 |
| Lines reported | 144 | 106 |
| Findings not within ten lines of a change | 79 (55%) | 56 (53%) |
| Cost for each review | $2.00 | $2.31 |

Round 4 found 13 with the other passes included: the documents pass found the thirteenth.

- **The instruction was not followed.** The share of findings away from the change stayed the same, and on 859 the reviewer says that its walk through the outcomes is incomplete for every file.
- **It saw one of Kilo's findings and did not report it.** On 844 its list says that an `AggregateException` can leave the shutdown callback. Kilo's finding is what follows from that: the forced exit never runs.
- **The known false alarm on 872 `DashEndpointMappings.cs:992` came back**, although the instruction asks for a normal use and a decision.
- One run each: part of the difference of four can be chance. It is no sign of an improvement.

As of round 5, fifteen of the 30 code findings have not been found in any round (12 after round 10). The instructions of round 4 are restored. Rewording has not moved the code score in rounds 2, 3 and 5; effort and separate passes did. The model is not the next thing to change (owner, 2026-12-31): the wording and the approach are. [WORKFLOW-DRAFT.md](WORKFLOW-DRAFT.md) takes the skill apart and proposes the next version.

## Round 6: one changed file at a time in a session that stays open, tried on one change

The owner's idea: a reviewer gets a list and works through it in one session, so that the instructions are loaded once and it has one thing in front of it. The new kind `walk` does this with at most four sessions at once: each changed file by itself, then four questions about where the changes meet (`walk.md` and `walk-<part>.md`). Model and effort as in round 4. It was tried on 844 only (8 files, 11 accepted Kilo findings), twice, with a change of the design in between.

| 844 | Round 4 | First version | Second version |
|---|---|---|---|
| Kilo's findings also reported | 7 | 7 | 5 |
| Noticed, but not reported as a finding there | not counted | 1 | 5 |
| Findings reported | 60 | 91 | 38 |
| Old problems and not proven | | 60 | 36 |
| Cost | $3.06 | $8.27 | $3.80 |
| Sessions for 12 items | | 12 | 9 |

- **No better than round 4, and dearer** on this change: 2.7 times the price for the first version, a quarter more for the second. One run each: a difference of two findings can be chance.
- **The first version never looped.** One file alone filled a session to between 140,000 and 220,000 tokens, in 14 to 40 steps. Every item therefore started a new session and loaded the instructions again.
- **The second version looped three times.** It hands over each change inside the text of its file, allows four reading steps for an item, and passes on what was already reported. The model kept to about four steps, but opened 26 to 60 files and searches in them. One item still took about 75,000 tokens.
- **The list was cut the wrong way.** In the second version 92% of the file text that was opened belongs to files opened for two or more items: `Program.cs` for 11 of the 12, its test for 10. The files of one change need the same surroundings, so a list of files reads them again and again. A list of checks over the same files would read them once.
- **The model sees more than it reports.** In the second version only the Ctrl-C handler that goes around the guarded `Cancel()` was not noticed at all. The throwing shutdown callback, never found before, the cleanup that can throw and the Windows home folder are under "not proven"; the process-id parser test was dropped; the too-broad sentence was reported for the other document only. The rule to name who makes a problem happen, and the rule to report a problem once, held them back.
- The clean exit code of the forced exit was reported for the first time.

The other four changes were not run: at this price for each file they would have cost about $35. The two runs used 1,206.3 units ($12.06). In `kilo-round1.json`, round 6 stands for the first version.

Next, if the owner agrees: one session for each part that reads the files once, in chunks of up to 50,000 tokens, and then loops over the checks. A suspicion with a clear line and a clear consequence is reported, and "not proven" is only for what the code could not settle.

## Round 7: the short text, tried on one change

The owner asked to keep the flow and cut the prose. `flow.md` has the sceptical opening, the paragraph about the junior developer and a small drawing of the flow: 132 words, against about 1,200 in round 6 and 1,845 in the live skill. The kind `flow` gives it to one session each for code, tests and documents, and then to one for where the changes meet. Only the paths, the matching rules and the list of files are added. Same model and effort, 844 only, one run.

| 844 | Round 4 | Round 6, second version | Round 7 |
|---|---|---|---|
| Kilo's 11 findings also reported | 7 | 5 | 8 |
| Of the 4 that Kilo marked as warning | 2 | 3 | 4 |
| Findings reported | 60 | 38 | 141 |
| Cost | $3.06 | $3.80 | $5.65 |

- **The best score on this change so far, with the least text.** The throwing shutdown callback is reported for the first time. Missed: the Ctrl-C handler, the parser test without a case that must succeed, and the Windows home folder. One run: a difference of one or two findings can be chance.
- **It reviews whole files, not the change.** 104 of the 141 findings are not within ten lines of a changed line, and 56 of those are from the documents session. That session took 102 steps and cost $1.85, the one for where the changes meet $1.48. Every session had its memory shortened.
- **Few of the findings are false.** Of 18 drawn at random and checked against the code (6 near the change, 12 away from it), 17 hold and 1 does not: a comment beside the code chooses that behaviour. About five of the 17 are nitpicks.
- **The severities are too high.** 50 of 141 are Critical, among them wrong sentences in a document.
- **The documents are wrong in many places.** Three of five sampled statements are still in `main` on this date: the `cursor-hook` command that does not exist, the model catalog refresh that refreshes nothing, and the comparison of two named runs.

The run used 565.4 units ($5.65). Next, if the owner agrees: one more line that keeps the review on what the change did, and a run on a change this text has not been tried on.

## The four tracks, as built before round 8 ran them

The owner asked for the docs tools on the documents, a track that compares the code with the plan, use of the code graph, and a narrower review. Until now the kind `flow` had none of those tools; the live agent has two docs tools and no code graph. Every tool was first tried without a model on the test changes. Round 7's version of the text and the flow is in commit 343c559fb.

- **Staying on the change loses nothing.** All 57 accepted findings of Kilo are within three lines of a changed line, 51 of them on one. `flow.md` now says to report only what the change did or made wrong. This replaces, for this pass, the earlier rule that an old problem in a touched file counts.
- **The session for where the changes meet is gone.** In round 7 none of the 8 matches came only from it, and it cost $1.48. The plan track takes its place, so there are still four.
- **The code graph gives the callers.** `code_list_callers_of_symbol` and `code_show_impact_of_changing_symbol` answer in about a second or two with file and line. Measured on 865 against the source: about 98% of the direct calls to uniquely named product methods are in the graph, and 13 of 24,831 ordinary calls from product code point into test code, which cannot be true. The gap is types named as a type argument: 3 of 617 uses in a service registration, 109 of 2,915 in any generic call and 126 of 515 in `typeof` are there, so 47 of 371 registered types look unused. CodeGraph keeps the references it could not connect in its `unresolved_refs` table, and our lookup does not show them. A link made by text, such as an environment variable, is not a call and is not in the graph. The text therefore also asks for a search.
- **The docs question tool is the main check for contradictions.** Asked whether captured text is purged after 14 days, it returned the document that says it is not, which is one of Kilo's findings on 872. Two broader questions got a passage with a confidence of 0.00, so the questions have to be narrow.
- **The conflict list is useful only when cut to the changed lines.** It stops at 500 entries for the whole repository. On 844, 847, 849 and 872 one entry was on a changed line, and it pairs the two table rows behind one of Kilo's findings on 847. It points at none of the other ten document findings checked. The runner now hands over just those entries. The live agent has no shell and cannot do this cut itself.
- **A change without documents still gets the documents track**, because its job includes what the change made wrong elsewhere.
- **Less text around a changed document.** Ten lines on each side in place of sixty, and no whole file above 40,000 characters. The index of archived plans alone was 70,000 tokens for one added line.

None of the five test changes has a plan; 847 and 849 have decision records. 865 has one and is prepared as a case, with 6 Kilo findings on its first commit. Kilo's findings there have not been checked yet.

## Round 8: the four tracks, tried on 877

The owner chose 877 in place of 847: Kilo had just reviewed it, and no version of the text had seen it. One run, same model at max effort, $1.80 cap for each session. The docs and code tools were a local build of 877 and 878 (at commit 35111a9a7) together, so the installed version played no part. All 14 findings of Kilo were checked against the code before the run ended, and all 14 hold.

| 877 | Kilo | Ours |
|---|---|---|
| Kilo's 14 findings reported | 14 | 11 |
| Of its 6 warnings | 6 | 5 |
| Findings reported | 14 | 83, about 59 different ones |
| Cost | not known | $4.40 |

- **Missed:** the sentence that calls the embedding pairs the best ones; an option in front of the command, which ends the command check (a neighbouring case, a malformed command word, is reported at the same place); the unguarded casts in a static initializer.
- **Counted although the match is looser:** the rename setting is reported at the test of the git arguments and not at the call, and the npm README without the frozen handover files.
- **It stays on the change.** 81 of 83 are within three lines of a changed line. In round 7 it was 37 of 141 within ten.
- **Few are false.** Of 18 drawn at random from those that are not Kilo's and not Critical, none was shown to be false; one, a test in the wrong project, is arguable. Seven of the 18 are nitpicks. Of the Critical ones the candidate limit that hides an exact repeat could not be made to happen in 24 tries: with one source the exact pair always keeps a place.
- **It found real problems that Kilo did not.** Made to happen with the local build: a document that git treats as binary, a file removed and written again without `git add`, a file name with a backslash, and a repeat in the text before the first `##` all pass the new check; `-5` and `+5` count as the same statement; wrapping an old repeat anew fails the check. The runbook still tells the reader to run `kyberdash kyber capture disable`, which does not exist.
- **It says the same thing several times.** About 24 of the 83 repeat another one, because the tracks do not see each other's findings.
- **The severities are too high.** 16 are Critical, among them file names with a different case on Windows.
- **What each track added to the 11 matches:** plan 3 that no other track had ($1.59), tests 3 ($1.25), docs 1 ($0.67), code none ($0.89). One change only.

## Round 9: the settler, on the saved findings of 877

The last step of the new version, alone: one session gets the 83 findings of round 8 without their severity and without who found them. It joins repeats, drops what it can disprove with a copied line, and rates the rest. One run, 2027-01-01.

| 877 | Before | After |
|---|---|---|
| Findings | 83 | 58 |
| Matches with Kilo's 14 | 11 | 11 |
| Critical / Major / Minor | 16 / 56 / 11 | 10 / 32 / 16 |
| Cost of this step | | $0.93, 12 minutes |

- **It joins well.** 24 findings went into another one and one was dropped, against about 24 repeats counted by hand. Every place that was reported is still named.
- **One join is wrong.** The untracked file that proves nothing in a test (a match with Kilo) went into the finding about a file that is removed and written again. It is left only as a part of that fix, so the match is counted but weak.
- **One drop, and it is a repeat.** The rewrapped duplicate was dropped as chosen on purpose, with a code comment as the proof, while the same finding from another track stayed.
- **The severities are still too high.** Ten are Critical. Two of them were raised by the settler: statements under five tokens, and an old store that is rebuilt. A page that shows zero rows is Critical too.

## Rounds 10 and 11: the whole new version on 847, at two efforts

One call to `kw-skeptic` in Copilot, as a caller would make it: the parent starts four workers side by side and then the settler. Same model. Round 10 is at effort `max`, round 11 at `high` with the same text for the workers. One run each, 2027-01-01.

| 847 | Round 4 | Round 10, max | Round 11, high | Kilo |
|---|---|---|---|---|
| Kilo's 11 findings also reported | 6 | 8 | 3 | 11 |
| Of its 2 warnings | 2 | 2 | 1 | 2 |
| Findings reported | | 26, from 52 | 11, from 14 | 11 |
| Critical / Major / Minor | | 3 / 6 / 17 | 1 / 5 / 5 | |
| Tokens written | | 346,000 | 39,000 | not known |
| Time | | 37.8 min | 5.7 min | 10.4 min |
| Cost | $3.73 | $4.83 | $0.89 | not known |

- **The design works.** In both runs the parent started every worker itself, each in a fresh context with the model and effort of the call, and the script joined the answers. No worker had to be started again.
- **The best score on this change so far is round 10.** A program path on another drive and an old setting that is not a list were never found before. Missed in round 10: two tests that only try one form of a path. A third, the name that already ends in `.exe`, is reported as a problem in the code and not as the missing test, and is not counted.
- **The effort decides both the time and the score.** The time of a session is the number of tokens it writes, divided by about 76 a second; tools and waiting are about 3%. At `high` a worker stops after about two minutes and 15 steps. At `max` the slowest needed 24 minutes.
- **The last half of the time at max found nothing that Kilo has.** All eight matches were written down in the first 11.4 minutes. After that the workers mostly reworded what they had and added rare cases. In round 8 three matches came after minute 12, so this is not settled.
- **Too many rare cases.** All four Critical findings of the two runs need an unusual setup, such as a linked folder or a path on another drive. The settler may drop what nobody here has, and dropped nothing in either run.
- **The parent loads the old skill first.** The description of `kw-code-skeptic` fits the request, so Copilot loads it before anything else. A line that forbids it did not help and was taken out. It costs about $0.06, the workers never see it, and it ends when the new version takes over the name.
- **The tools are used.** Round 10 made 583 look-ups in the code graph and 133 in the documents, next to 456 searches and opened files, in all its sessions together. Eight look-ups of a whole type failed: the docs tool cannot read the answer when the code graph gives a list of members. That bug gets its own pull request.

After these rounds Kilo reviewed the new version itself (pull request 882, 35 findings). The script is now stricter about the proof for a dropped finding, and the checklists say where a tool stops. Rounds 9 to 11 ran on the text and script from before that.

## Round 12: both versions on 847, with Claude Haiku 5.5 at max effort

The owner asked for both versions side by side on the cheapest fast model in the Copilot plan. One run each on 2027-01-01, at the same time, each on its own copy of the change. The new version ran with the text and script as merged in 882.

| 847 | Old version, Haiku 5.5 | New version, Haiku 5.5 | Old version, GPT-6.1 Terra | New version, GPT-6.1 Terra |
|---|---|---|---|---|
| Kilo's 11 findings also reported | 3 | 4 | 5 | 8 |
| Of its 2 warnings | 2 | 2 | 2 | 2 |
| Findings reported | 10 | 16, from 24 | 34 | 26, from 52 |
| Tokens written | 190,000 | 718,000 | not counted | 346,000 |
| Time | 13.0 min | 20.3 min | 13.4 min | 37.8 min |
| Cost | $0.91 | $2.81 | $1.23 | $4.83 |

All four at effort `max`. The Terra columns are saved runs: a comparison run of round 4, matched again by hand, and round 10. The Terra run of the new version used the text from before 882. In `kilo-round1.json`, round 12 stands for the new version on Haiku.

- **The new version finds one more, for three times the price.** It adds the `fix` key that the council gates do not have. With one run each, a difference of one can be chance.
- **The old version has one loose match that is not counted:** it says that no test uses a backslash, which is a part of two of Kilo's test findings.
- **No worker followed the loop.** Each of the five wrote its answer once, as its last step, and so did each worker of round 11. In round 10 they wrote 4 to 24 times. The text asked for that: it said to read every item first, and the worker agent said to write the answer after the work.
- **Files went missing without a word.** In each of rounds 10, 11 and 12, eight to twelve of the 19 files on the lists are not named in an answer. Nobody can tell whether they were checked.
- **The price step decides the cost.** Haiku 5.5 costs five times more in a request above 100,000 tokens. At the lower price the same tokens would have cost about $0.73 and $0.20.
- **Haiku hardly uses the code graph:** 14 look-ups there and 11 in the documents, next to 255 opened files and searches. In round 10 it was 583 and 133.
- **Its one Major is a false alarm.** It says that Windows does not add `.exe` to a program given as a path, so doctor would report a gate program that cannot start. A test on Windows settled it on 2027-01-01 (pull request 885): a gate starts `./check` with only `check.exe` there, and `./check.v2` with only `check.v2.exe`.

**What changed after it.** A worker now writes after each item, under the name of the item. The script compares those names with the list, and sends a worker back once for only the files it left out. A file that is still missing makes the review incomplete. No run has tried this yet.

Spent so far: 8,706.8 units.

## A case from another repository: work-hours, pull request 1

Added on 2027-01-01 at the owner's request. No model has run on it. It is the first change in Swift, shell and Python, and the reviewer's text was not written after reading it. The case is in `cases-work-hours.json` and Kilo's 29 findings are in `kilo-work-hours.json`. All 29 are on one commit, `eea1e6de3`, so later fixes do not change the case.

- **The answer list is not finished.** `accepted` is `null` until the owner has fixed or rejected each finding. Fill it in before scoring.
- **The whole change is too big for one cheap run:** 218 files and 14 workers, and their assignments are about 584,000 tokens, next to 96,000 on 847. At the same price per token, that is about $5 at effort `high` and $29 at `max`.
- **One worker covers half of it.** The list of `code1`, 34 files and 51,000 tokens, holds 14 of the 29 findings. The kit cannot start one worker alone yet.
- **Kilo did not see the first version.** The last commit before its review fixes three findings of an earlier skeptic review. What that review found is not in Kilo's list, so a low score here says less than one on 847.
- **No repository rules.** The base has no `REVIEW.md`; the change adds it. Our reviewer takes the rules from the base, so it gets none.

To prepare it, set `KW_REVIEW_CASES` to the case file, and `HC_WORK_HOURS_REPO` when the repository is not in `~/git/personal/work-hours`. Do not force-push that branch: the case needs the commit.
