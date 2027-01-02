# Code Skeptic: what each part of the skill does, and a draft workflow

Draft for the owner, 2026-12-31. Nothing here is live. The workflow below is replaced by [REVIEWER-DESIGN.md](REVIEWER-DESIGN.md); the analysis of the old skill still holds. The evidence is the runs already paid for on pull requests 844, 847, 849, 859 and 872 (rounds 1 to 5 in [RESULTS.md](RESULTS.md)); no new run was made for the draft. What rounds 6 and 7 showed was added later, under "What the first try showed".

## What the model did with our instructions

| What we saw | Numbers | What it means |
|---|---|---|
| It filled its memory and lost detail | Every code review had its memory cut to a summary 1 to 5 times. The first cut came after about 160,000 tokens of reading | It ends the review from its own notes, not from the code |
| It did not take one item at a time | It opened up to 11 changed files in one step, and came back to each file 3 to 8 separate times | "Take them one at a time" does not hold when the whole change is in front of it |
| It opened the right place and still missed the problem | All 15 code problems we never found sit in files and lines it opened, in both rounds | The misses are not a search problem |
| It saw problems and did not report them | 4 of those 15 are in its own notes or closing checklist (list below) | Finding and deciding get in each other's way |
| It spent its effort on old code | More than half of the code findings are away from the changed lines | Our text sends it there |
| The largest change went worst | 859, 17 code files: 2 of Kilo's 8, then 0 of 8. The smallest was not the best (844: 2 of 5, then 1) | Size matters, but is not the whole cause |

The four it noticed and did not report:

- **844, the shutdown callback can throw.** Written in the closing checklist, never as a finding.
- **872, a null harness name crashes.** Written in the closing checklist, never as a finding.
- **872, a repeated `--reingest-weeks` takes the last value.** Noted early as "assess whether to refuse", then lost.
- **859, no limit on the ids in one query.** Dropped in both rounds because of our rule "if you cannot prove it can happen, do not report it".

## The skill, piece by piece

The skill is 1,781 words. Each review also gets 130 words of task text, about 250 words for its part, and 4,000 to 5,000 words of repository rules.

| Piece | Share | What it did | Verdict |
|---|---|---|---|
| Opening, "who wrote this code" | 12% | Adding it moved nothing (9 to 10 of 57). "Every file from top to bottom" sends the model into old code. "Do not stop until every outcome has been checked" has no end point | Keep the attitude. Move the old-code part to its own step. Give it an end point |
| "Focus heavily on OWASP" | 1 line | 3 or 4 findings of more than 100 mention anything about security | Replace with one concrete question |
| Sections 1 to 5, 8 and the closing: logs, claims, "make the agent go back" | 20% | There is no agent and no log in these reviews. The headings "Skipped steps" and "Unverified claims" got no finding in any round | Take out of the review of a change. Keep for checking an agent's claims |
| Section 6 and part of 9: project rules | 8% | Rule findings in every round, so it earns its place, but the skill says "read the rules" three times | Keep once |
| Section 7: report headings | 5% | The model spends notes on the format. Three places define it (skill, task, agent) | One place, fewer headings |
| Section 10: no claims or logs | 6% | Only needed to undo sections 1 to 5 | Goes away with them |
| Section 11: plan, technologies, standards, failures, documents, tests | 42% | The real review method, but it covers all three parts, so each reviewer reads the text of the other two | Split over the three parts |
| "Prove it can happen, or do not report it" | in 11 | Right rule, wrong moment: it silences a suspicion before anyone looks | Keep, but in the deciding step, and show what was dropped |
| Section 12: bug or by design | 6% | Used in every review. No sign that it cost us one of Kilo's findings | Keep, in the deciding step |
| The three part files | about 250 words each | With separate passes and maximum effort: 10 to 32 of 57 | Keep. This is the model for the rest |

**Said more than once:** walk through every failure (4 places), old problems count (2), read the project rules (3), show proof (6), how to write a finding (3).

**Why the documents part did best (1 to 11 of 12).** It has a small unit (one statement), one test (find the line of code that decides it) and an end (no statements left). The code part has the same shape on paper, but the skill above it widens the job again.

## Ways to split

| Split | Evidence | Use it? |
|---|---|---|
| By kind: code, tests, documents | On 844 and 847: 9 of 22 for one pass, 13 for three, both at maximum effort | **Keep** |
| By changed file, each with a fresh memory (owner, 2026-12-31) | Memory cuts in every code review. Kilo's own instructions hand a change of this size to 6 helpers by area | **Add. The micro level** |
| Finding first, deciding after | Four problems noticed and not reported | **Add, for every reviewer** |
| New code and old code apart | More than half of the code findings are away from the change | **Add. The rule that old problems count stays** |
| Where changes meet each other and other files (owner, 2026-12-31) | In the fourth test the look at the whole gave 17 real findings from 90 checks, the best return. At least two of the 15 missed problems sit between two files | **Add. The macro level** |
| By technology | Only decides which standard to read | Use it to choose the standard, not to split |
| By question: security, speed, two callers at once | Every reviewer reads the same code again. That is the council | Not now. Use the questions for each file |
| A separate checker for each finding | In the first test it cost 36% and removed 1 of 29 serious findings | No |

## How big is a chunk?

The owner's limit is 50,000 tokens for one reviewer. Measured on the five changes, at about four characters a token:

| | Code | Tests | Documents |
|---|---|---|---|
| Lines in 50,000 tokens | about 4,600 | about 4,600 | about 2,300 |
| Changed files | 50 | 34 | 26 |
| Typical size of one file's change | 450 tokens | 610 | 520 |
| Largest | 4,300 | 3,400 | 3,300 |

- **A whole change is only 5,000 to 24,000 tokens**, so a limit on the change alone would never split one of these. Going file by file does the splitting.
- **What fills a reviewer is what it opens.** So the 50,000 counts everything it reads: the change, the code around it, callers and rules.
- **Five of the 110 changed files are over 50,000 tokens on their own.** Nobody opens those whole; the reviewer opens the changed function and what touches it.
- **Starting a reviewer costs about 22,000 tokens** before it reads any code: 11,000 for Copilot itself, 3,000 for our text and 8,000 for the repository rules. Sending only the rules that fit the file must bring that down.

## What the first try showed (2026-12-31)

The draft below was built as the kind `walk`, with one list of changed files for each session in place of a new reviewer for each file. It was tried on 844 only; see round 6 in [RESULTS.md](RESULTS.md). The files of one change need the same surroundings, so going file by file reads the same text again for every file and fills the session. The proposal is now to read the files of a part once, up to 50,000 tokens, and to loop over the checks. The owner then asked for the same flow with far less text: see `flow.md` and round 7, and "The four tracks" after it.

## Draft workflow

**Micro: each changed file by itself**

1. **A script cuts the change up (no model).** One changed file is one chunk, sent at its real size: a 20-token change is sent as 20 tokens. If a file's changes and the functions around them pass 50,000 tokens, it is cut between functions, never inside one.
2. **One fresh reviewer for each chunk.** It gets that file's change, the request, the list of changed functions, and only the rules for that kind of file. Code, tests and documents have their own questions.
3. **It finds, then decides.** Every suspicion is written down first and settled afterwards.
4. **It hands over two things:** its findings, and its **changed promises**: what others can no longer rely on, or must now do. Examples: a new exception, a limit, an order, a default, a renamed option.

**Macro: where changes meet**

5. **A script groups the changed files that call or describe each other (no model).** A group is one chunk, up to 50,000 tokens. The whole change goes in one chunk when it fits.
6. **One fresh reviewer for each group.** It gets those changes together, the changed promises, and the files outside the change that use them. It looks only for problems that need two places to see.
7. **One reviewer for the request.** Is everything asked for there? Does a test prove the main behaviour?

**Finish**

8. **Old problems in the touched files.** A separate pass under its own heading.
9. **One report.** Repeats joined, every suspicion accounted for.

## Draft text: the reviewer (persona and way of working)

> You review one part of a finished code change. A junior developer or a weak LLM wrote it. Expect sloppy, incomplete and insecure work. Your job is to find what is wrong, not to decide whether anything is.
>
> You get a list of items. The list is your whole job: the rest of the change belongs to other reviewers. Read outside the list only to understand an item.
>
> **Find.** Take the first item. Open all of it, what calls it and what it calls. Answer every question for it. Write each suspicion down at once, as `Suspect: file:line, what goes wrong`, even when you are not sure. Then take the next item. Do not open two items in one step.
>
> **Decide.** When every item is done, go through your suspicions one at a time and open the line again.
> - It goes wrong, and you can name the caller, file, person or program that makes it happen: report it.
> - It goes wrong, but you found nobody who makes it happen: list it under NOT PROVEN, with what you looked for.
> - The request, a decision record or a comment beside the code chose this behaviour: drop it and name the line. Lost data or an open security hole is reported anyway.
> - The code already handles it: drop it and name the line.
>
> **Hand over.** List each changed promise of this file: what its callers, readers or users can no longer rely on, or must now do. Write `None` if there is none.
>
> **Finish.** You are done when every item has an answer and every suspicion has a decision. A problem you mention anywhere in your answer must also be a finding, a NOT PROVEN line or a dropped line.

## Draft text: the code questions

> For each changed function, handler, query or workflow step:
> 1. **Before and after.** What did the old code do that the new code does not? Who relied on it?
> 2. **Every call inside it.** What can it throw or return? Which `catch` or check handles exactly that? What does the user see: message, exit code, status?
> 3. **The input.** Nothing, null, blank, the same one twice, a different order, thousands. Which of these is not handled?
> 4. **The state.** It stops halfway, runs twice, or runs beside another caller. What is left behind? What was there before that it does not put back?
> 5. **Its neighbours.** Which code nearby does the same job? Name one guard, limit, error type or helper that it uses and this one does not.
> 6. **An outsider.** If the input comes from a file, a request or another program, what is the worst it can do?

The questions come from the kinds of problem we missed, so these five changes can no longer prove that they help. Pull requests 837, 846, 848 and 860 are still unseen and must confirm it.

## Draft text: the macro questions

> Every file in this group has already been reviewed by itself. Do not repeat that. Look only for problems that need two places to see. For each changed promise, and for each pair of files that touch each other:
> 1. **Does the other side know?** Open everyone who uses it, inside the change and outside it. Who still expects the old behaviour?
> 2. **Do two places answer the same question differently?** The same path, limit, name, default or rule, worked out twice.
> 3. **What happens when one side fails?** Follow the error from the file that raises it to the one that must handle it.
> 4. **In which order do they run?** What if the second runs first, or both at once?
> 5. **What should have changed too?** A caller, test, document, message or setting that is not in the change.

## What this does not settle

- **Cost, the main risk.** File by file means about 22 reviewers for each change at the micro level, against 3 today. To stay under $3.00 each may cost about 13 cents, before the macro level. Not measured.
- **Nine of the 15 missed problems were never noticed at all**, and two more only came close. Smaller chunks and sharper questions are aimed at them, but that is a theory until it is tested.
- **The questions are not neutral.** They were written after reading the misses.
