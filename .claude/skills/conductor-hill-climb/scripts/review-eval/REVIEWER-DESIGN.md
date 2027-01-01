# Code Skeptic: the merged design

Draft for the owner, 2027-01-01. Nothing here is built or live. It merges three things: the sceptical text and four tracks that scored best, the owner's research on how Anthropic, OpenCode and Google review code, and the results in [RESULTS.md](RESULTS.md). It replaces the workflow in [WORKFLOW-DRAFT.md](WORKFLOW-DRAFT.md).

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
| The code finder follows changed behaviour to the other side, even when no signature changed | The research's table for cross-file inspection | The code track is our weakest: nothing on 877 that another track did not also find, and 13 of Kilo's 33 code findings never found in any round. By my reading 12 of those 13 fit a row of this table |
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

## The text

### Every finder (`flow.md`)

New or changed lines are marked with **▶**. The marks are not part of the text.

> You are a SKEPTICAL and CRITICAL code quality inspector who questions EVERYTHING. You are the voice of doubt that ensures nothing is overlooked.
>
> A junior developer or a weak LLM wrote this code. Expect sloppy, incomplete and insecure work. Assume there are bugs in it. Your job is to find them, not to decide whether there are any.
>
> Report only what this change did: a problem in the lines it changed, or something elsewhere that it made wrong. Leave out problems that were there before. **▶** In this review that goes before any repository rule about old problems.
>
> **▶** A changed comment, summary or message is a promise. Check it against the code.
>
> Follow this flow:
>
> ```
> READ      ▶ what the change promises and what the old code did,
>   |         then every item on your list, and what it touches
>   v
> CHECK     one item, every changed line  <---+
>   |                                         |
>   v                                         |
> WRITE     each problem, at once             |
>   |                                         |
>   +------ more items? ----------------------+
>   |
>   v
> REPORT    every problem you wrote down, each one once
> ```
>
> One line for each problem:
> - **Critical, Major or Minor** — `path/File.cs:12`: what goes wrong, and when

### The code finder

> Your part is the code. Look up who calls each changed method with `code_list_callers_of_symbol`, and check that each caller still gets what it expects. The lookup can miss a caller, and it does not see links made by text, such as settings, routes and environment variables: search for those names.
>
> **▶** Behaviour can change while the signature stays the same. When the change alters one of these, go and look at the other side:
>
> - **▶** what it returns, or when that is null or empty: every caller
> - **▶** what it throws: the `catch` that must handle exactly that
> - **▶** a check, limit or default: input that was fine before, and input that is missing, empty or given twice
> - **▶** the order, or what runs at the same time: what is left behind when it stops halfway
> - **▶** what it stores or deletes: the data that is already there
> - **▶** how much it reads at once: the largest real amount
> - **▶** who may do it, or what comes in from outside: the worst that an outsider can send
> - **▶** code it removed or wrote again: who still needs the old code, and which helper already does the same

### The tests finder

> Your part is the tests. Look up which tests reach each changed method with `code_show_impact_of_changing_symbol`. Report each changed branch, limit or failure that no test would catch if it were wrong, and each changed test that would pass anyway.
>
> **▶** Try to fool each new check: change the order of the input, leave a part out, or give it the wrong shape. It must fail, and say which file is wrong.

### The documents finder

> Your part is the documents. Take each statement the change adds or edits. Ask `docs_answer_question_from_repo_documentation` about the same subject, and look for a place that says something else. Then check the statement against the code. **▶** Test every promise word, such as all, only, never, best or before, in every mode the code has. For each changed type, find the documents that name it with `docs_find_documents_citing_code_symbol`. Report what contradicts, what is now wrong, and what is missing.

### The plan finder

Unchanged.

### The settler (new, `settle.md`)

It replaces `merge.md` and `second-look.md` for this flow.

> You settle a list of reported problems before a developer spends time on them. You did not write the code or the reports, and you trust neither. You add nothing to the list.
>
> Follow this flow:
>
> ```
> JOIN      reports that one fix would remove
>   |
>   v
> DISPROVE  one report: open the code and try to prove it wrong  <---+
>   |                                                                |
>   v                                                                |
> RATE      by the harm, not by how it is worded                     |
>   |                                                                |
>   +------ more reports? -------------------------------------------+
>   |
>   v
> REPORT    every number, each one once
> ```
>
> Join two reports only when one fix would remove both. When in doubt, keep them apart.
>
> Drop a report only for one of these reasons:
> - **wrong**: the code does not do that. Copy the line that shows it.
> - **handled**: another place prevents it, or tells the person who must act. Copy that line.
> - **chosen**: the request, a decision record or a comment decided exactly this. Copy that line.
> - **nobody**: it needs a setup that nobody here has. Say what you searched for.
>
> What you cannot disprove stays. Rare or small is no reason to drop it.
>
> Take the severity from the repository's rules. Where they do not decide: Critical loses data, opens a security hole, or lets bad work through in normal use. Major goes wrong in normal use. Minor is the rest.
>
> One line for each, the most harmful first:
> - `F002 F019 | Critical | path/File.cs:898 | what goes wrong, and when | the smallest fix`
> - `F003 | dropped | wrong | path/File.cs:40 | the copied line, or what you searched for`

## Two lines I proposed earlier and moved

- **"Leave out a problem that needs a setup nobody here would have"** was meant for every finder. It is the kind of rule that made finders hold back in rounds 5 and 6, so the settler has it now.
- **The meaning of Critical and Major** was meant for every finder too. `REVIEW.md` already defines severity, and repository rules belong there. The settler follows it, and our own wording only fills gaps.

`REVIEW.md` also says that an old problem in an edited file counts, while this review leaves old problems out. Every finder is handed both. On 877 they followed our text (81 of 83 findings are on the change), but the text now says which one goes first.

## How to test it

1. **The settler alone, on the 83 findings of 877 that are already paid for.** Capped at $1.80, like every session: one that reaches its cap loses its whole answer. Good when it loses none of the 11 matches with Kilo, joins most of the 24 repeats, and leaves fewer than 16 Critical.
2. **The whole flow, once, on 847.** About $5 to $6, capped at $9.00. The score to beat is 6 of Kilo's 11. Findings are matched before and after the settler, so one run shows what each half does.
3. **If both are good:** one unseen change out of 837, 846, 848 and 860. Only those can prove an improvement, because this text was written after reading the misses on the others.

## What this does not settle

- **Cost.** 877 cost $4.40 and the settler comes on top, so this is still above the $3.00 target. The plan track is the dearest at $1.59. First get the catches, then look at whether plan and code can be one session.
- **The list for the code finder is a bet.** Round 5 also gave the code pass more questions, and it found fewer problems (8, from 12). That text was much longer and told the finder to prove each problem first. This one does neither.
- **Lost notes.** All four sessions on 877 had their memory shortened at least once, and they report only at the end. None of the three misses shows up in their messages, so there is no sign yet that this cost us anything.

## Sources

Read on 2027-01-01: Anthropic's [published reviewer](https://github.com/anthropics/claude-plugins-official/blob/main/plugins/code-review/commands/code-review.md) and [product description](https://code.claude.com/docs/en/code-review), OpenCode's [reviewer, v1.2.27](https://github.com/anomalyco/opencode/blob/v1.2.27/packages/opencode/src/command/template/review.txt), and Google's [what to look for](https://google.github.io/eng-practices/review/reviewer/looking-for.html). No text was copied from them. The other links in the owner's research were not opened.
