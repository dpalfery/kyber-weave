# Code Skeptic: what each part of the skill does, and a draft workflow

Draft for the owner, 2026-12-31. Nothing here is live. The evidence is the runs already paid for on pull requests 844, 847, 849, 859 and 872 (rounds 1 to 5 in [RESULTS.md](RESULTS.md)). No new run was made.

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
| By area, in small packs, each with a fresh memory | Memory cuts in every code review. Kilo's own instructions hand a change of this size to 6 helpers by area | **Add. Best next step** |
| Finding first, deciding after | Four problems noticed and not reported | **Add, inside each pack** |
| New code and old code apart | More than half of the code findings are away from the change | **Add. The rule that old problems count stays** |
| One look at the change as a whole | In the fourth test it gave 17 real findings from 90 checks, the best return | **Add, last** |
| By technology | Only decides which standard to read | Use it to choose the standard, not to split |
| By question: security, speed, two callers at once | Every reviewer reads the same code again. That is the council | Not now. Use the questions inside a pack |
| A separate checker for each finding | In the first test it cost 36% and removed 1 of 29 serious findings | No |

## Draft workflow

1. **Cut the change into packs (a script, no model).** Code, tests and documents apart. Files in the same folder stay together, up to about 200 changed lines. A larger file is a pack of its own. The five changes give 26 packs: 11 code, 10 tests, 5 documents. Today they take 15 passes.
2. **One fresh reviewer for each pack.** It gets its part of the diff, the request, the list of changed functions and the standard for its technology. Nothing about the other packs.
3. **It works down the list.** One item: open it, answer the questions, write down each suspicion, go on.
4. **Then it decides.** Every suspicion becomes a finding or a dropped line with its reason.
5. **One look at the whole.** Is everything in the request there? Which caller or document outside the change should have changed too? Do two packs disagree? Join repeats.
6. **Old problems in the touched files.** A separate pass, reported under its own heading.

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

## What this does not settle

- **Cost.** 26 packs instead of 15 passes. Each has a shorter history to re-read, but repeats the request and the standard. Not measured.
- **Nine of the 15 missed problems were never noticed at all**, and two more only came close. Smaller packs and sharper questions are aimed at them, but that is a theory until it is tested.
- **The questions are not neutral.** They were written after reading the misses.
