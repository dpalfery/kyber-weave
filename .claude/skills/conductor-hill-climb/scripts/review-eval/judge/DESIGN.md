# A judge for the whole review (proposal, 2026-12-28, not built)

The judge gives one score for each of six areas and no total. It has not been run. Nothing here is a result.

## What each score rests on

A share caught needs a list of what should have been found. Today only bugs have one (38 known, 21 serious).

| Area | How the list is made | Can misses be measured? |
|---|---|---|
| Plan | Every requirement in the plan, or in the request when there is no plan, checked one by one | Yes. Five of the ten changes have a plan |
| Standards | Every rule in the standards the repository had at the time, checked against the changed files | Yes, only for technologies that had a standard |
| Tests | Every changed function and its cases, each marked proved or not proved by reading the tests | Yes |
| Bugs | The known list, plus every bug the judges confirm | Partly. The list is known to be incomplete |
| Security | The OWASP top ten, checked for each change | Barely. Ten changes will hold few real problems, so this is a count, not a percentage |
| Maintainability | No fixed list exists. Every problem the labellers or any reviewer found and the judges confirm | No. It shows a share of what is known, never proof of 90% |

- **Labelling.** Two agents make the lists separately, without seeing any review. An item one of them found alone goes to the judges. If the two lists overlap little, the list is incomplete and the score reads "at most X%".
- **Later finds.** A confirmed finding that is on no list is added, and every reviewer is scored again.
- **Bias.** Two of the three saved reviewers are the same model, so a list built only from their findings would flatter them.
- **Test gaps.** The test score uses the labellers' list, made from the change alone. A gap on that list that a review does not report is a miss, whether or not the review writes test-gap rows, so leaving rows out never helps. Only the newest reviewer was asked for a row for each function (49 rows; the older two wrote none), so the older two will score low here partly because of their instructions, and the result says so. A row that is not on the list is judged like any finding, and joins the list if confirmed. In the older reviews a check marked BROKEN counts only when no finding says the same. Checks marked "holds" are not scored.

## What the judge answers

Every finding is split into its claims, minor ones and test-gap rows included. For each claim:

1. **Is it true in the code?** Yes, no, or cannot tell. "Wrong" means the code contradicts the claim, and nothing else.
2. **Can it happen?** Name the caller, file, program or user action. Input from outside that an attacker controls can always happen.
3. **Is it by design?** Quote the plan, request, comment or decision that chose it. A decision does not excuse lost user data or a security hole.
4. **Does it matter?** Critical, major, minor or nitpick, by what goes wrong in use.
5. **Which area?** One of the six. The headings in the reviews do not match them.

The judge does not see who wrote the finding, the severity the reviewer gave, or the list of known problems. Matching findings to the lists is a separate step afterwards.

For counting, a claim lands in the first group that fits: wrong, by design, cannot happen, nitpick, worth fixing.

## When a score is trusted

- Two judges answer separately. A third settles what they disagree on.
- **"True in the code" needs 95% agreement**, because a judge that wobbles more than that cannot measure "under 10% false". The other answers need 85%.
- Agreement is also shown for the rare answers alone. If nearly everything is true, two judges can agree 95% of the time and still never agree on what is wrong.
- The same problem reported by two reviewers must get the same answers.
- The judge must match David on at least 10 of the 12 marks in [calibration.html](calibration.html), and may never call "wrong" what he would fix, or the reverse. A match means that David's pick is one of the answers the judge gave: a finding can be both by design and impossible, and either pick is right. Twelve marks can expose a bad judge; they cannot prove a good one.
- The sheet takes one pick for each claim, so it tests only that overall call. The 95% and 85% above are measured between the two judges, one question at a time, and need no marks. The area a claim is put in is checked only between the judges, never against David.
- Below any of these, the score is shown as "not trusted". The instructions are corrected and tested again on other findings.

## How it shows the targets

| Target | What is shown |
|---|---|
| 90% caught | Plan, standards and tests: a share, with the size of the list, that can meet or miss the target. Bugs and maintainability: a share marked "at most", which can miss the target but never prove it. Security: a count of problems caught and missed, left out of this target because ten changes hold too few |
| Under 10% false | Wrong, cannot happen and by design, each apart and added up. With about 110 findings the margin is about 6 points either way |
| Few nitpicks | Nitpicks for each review |
| Under $3.00 a review | Already recorded: $0.21, $0.53 and $0.22 on average for the three reviewers. The judge's own cost is kept apart |
| Nothing new on the second run after fixes | **Cannot be read from the saved reviews.** It needs the findings fixed and the changes reviewed again |

## Cost, at list price

- **Judging: $0.11 to $0.15 for each finding and judge.** Measured on the last three judges: 63 findings for $7 to $9.50, depending on the cache price. **Treat this as the least it will cost:** that judge gave one verdict for each finding, and this one answers five questions for each claim. Marking the calibration findings first gives the real price.
- The 30 reviews hold about 280 findings and 49 test-gap rows. Two judges, and a third on about a third of them, come to **at least $85 to $115**. The newest reviewer alone (about 110) is **at least $28 to $38**.
- **Labelling: $40 to $80, a guess.** Two agents on ten changes. One change goes first, to replace the guess with a measured price.

## Already visible without judging

Maintainability is thin. A word search of the 30 reviews found only a few such findings: a second configuration parser beside the main one, a page that rebuilds a scorecard it is already served, a scoring function nothing calls, a comment that contradicts its code. Only labelling can tell whether the changes had little to find or the reviewers missed it.
