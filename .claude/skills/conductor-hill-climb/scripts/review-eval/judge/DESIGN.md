# A judge for the whole review (built and stopped 2026-12-31)

The judge gives one score for each of six areas and no total. `judge.py` is the judge and says how to run it. Its first test against David's marks failed; `../RESULTS.md` has the result. Nothing here is a result. `judged-marked.json` is the record of that test, for reading: each claim with the answers of its judges. `judge.py` does not load it, and keeps its own answers in the work folder in another form.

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

- **Labelling.** Two agents make the lists separately, without seeing any review. An item one of them found alone goes to the judges. X is the share caught of the combined, confirmed list. The overlap is the number of items both agents listed, divided by the number either listed. If it is too low, the list is incomplete and the score reads "at most X%". **How low is too low is still for David to set.** If neither agent listed anything for an area in a change, that change adds nothing to the overlap or to X there. If that is so for all ten changes, the area shows "nothing listed" instead of a share.
- **Later finds.** A confirmed finding that is on no list is added, and every reviewer is scored again.
- **Bias.** Two of the three saved reviewers are the same model, so a list built only from their findings would flatter them.
- **Test gaps.** The test score uses the labellers' list, made from the change alone. A gap on that list that a review does not report is a miss, whether or not the review writes test-gap rows, so leaving rows out never helps. Only the newest reviewer was asked for a row for each function (49 rows; the older two wrote none), so the older two will score low here partly because of their instructions, and the result says so. A row that is not on the list is judged like any finding, and joins the list if confirmed. In the older reviews a check marked BROKEN counts only when no finding says the same. Checks marked "holds" are not scored.

## What the judge answers

Every finding is split into claims first, minor ones and test-gap rows included.

- **One claim is one problem that one fix would settle.** A cause and its effect are one claim. The same fault in several places is one claim: it is true if it holds in at least one of them, and the judge names the places where it does not. In a test-gap row, each missing case is its own claim, so a row that is right about one case and wrong about another gets no more credit than it earned.
- **The split is made once, before any judging.** A separate agent that is neither a judge nor a labeller makes it from the review text alone, in the reviewer's own words. It is saved as a numbered list, and every judge gets that same list.
- **Judges never change the split.** A judge who finds it wrong says so and answers anyway. If the list is corrected, both judges answer the changed claims again.

For each claim:

1. **Is it true in the code?** Yes, no, or cannot tell. "Wrong" means the code contradicts the claim, and nothing else. After "cannot tell", questions 2 to 5 are skipped.
2. **Can it happen?** Name the caller, file, program or user action. Input from outside that an attacker controls can always happen. If another layer prevents the harm, the answer is no.
3. **Is it by design?** Quote the plan, request, comment or decision that chose it. A decision does not excuse lost user data or a security hole: for those the answer is always no, so the claim is never counted as by design.
4. **Does it matter?** Critical, major, minor or nitpick, by what goes wrong in use.
5. **Does it belong to this change?** Yes for any problem in a file the change edits, however old, and for any problem elsewhere that the change causes, makes worse or relies on. A breach of a documented rule in another file is also yes, because `REVIEW.md` asks for it to be reported. Otherwise no. The old judge had this rule too, inside its "false".
6. **Which area?** One of the six. The headings in the reviews do not match them.

The judge does not see who wrote the finding, the severity the reviewer gave, or the list of known problems. Matching claims to the lists is a separate step afterwards:

- **A claim matches a list item only if both describe the same failure in the same file.** A related problem, or another failure in that file, is not a match. The right failure in the wrong file is noted, but does not count as caught.
- **One claim can match several items, and several claims can match one item.** Each item counts as caught once.
- **Only a claim counted as worth fixing can catch an item.** The lists hold only problems worth fixing, so if a claim in any other group describes a listed item, one of the two is mistaken. Both are checked again: either the claim becomes worth fixing, or the item leaves the list.
- Two agents match separately, without seeing who wrote the review, and a third settles what they disagree on. They need 85% agreement, counted only over the pairs of claim and item that at least one of them matched. Claims that both leave unmatched are not counted, because they would hide disagreement on the real matches. The figure is taken over all judged reviews together. If there is not one such pair, it reads "does not apply" and neither passes nor fails.

For counting, a claim lands in the first group that fits: wrong, cannot tell, by design, cannot happen, not this change's, nitpick, worth fixing. Shares are of claims, not of findings. Because one test-gap row can hold many claims, every share is shown with and without them, so a long list of test gaps cannot hide false findings elsewhere.

**"Cannot tell" is never hidden.** It counts neither as false nor as worth fixing, and its number is always shown. It makes the false figure a range: the low end leaves these claims out of the false ones, the high end counts them all as false. The target is met only if the high end is under 10%.

## When a score is trusted

- Two judges answer separately. A third settles what they disagree on.
- "Cannot tell" is an answer like any other: two judges agree on it only if both give it. If all three answer question 1 differently, the claim ends as "cannot tell".
- **"True in the code" needs 95% agreement**, because a judge that wobbles more than that cannot measure "under 10% false". The other answers need 85%.
- Agreement is also shown for the rare answers alone. If nearly everything is true, two judges can agree 95% of the time and still never agree on what is wrong.
- The same problem reported by two reviewers must get the same answers. After the judging, the two matching agents also group claims that describe the same failure in the same file, across all reviews. If the answers in a group differ, both judges answer all its claims again, side by side. Within one review, a repeated claim counts once.
- The judge must match David on at least 10 of the 12 marks in [calibration.html](calibration.html) (11 findings, one of them split into two claims; fewer matches are needed when he leaves marks undecided, as set out below), and may never call "wrong" what he would fix, or the reverse. A match means that David's pick is one of the answers the judge gave: a finding can be both by design and impossible, and either pick is right. Twelve marks can expose a bad judge; they cannot prove a good one.
- If David marks "Can't tell", that mark is left out, because it gives nothing to compare with. With 11 marks left the judge must match 9, and with 10 left also 9. The stricter bar at 10 is deliberate: 8 of 10 would be a lower share than 10 of 12. With fewer than 10 he is asked to mark a few more findings. If the judge says "cannot tell" where David decided, that is a miss.
- One mark on the sheet covers a whole test-gap row with several cases. His pick matches only if the judge gave that answer for every case in the row.
- The sheet takes one pick for each mark, so it cannot test the judge's answers one by one: the pick is matched as above, not against the group the claim is counted in. The 95% and 85% above are measured between the two judges, one question at a time, and need no marks. Whether a claim belongs to the change, and the area it is put in, are checked only between the judges, never against David: the sheet has no answer for either. If the judge says that a marked claim does not belong to the change, its other answers are still compared with his pick.
- Below any of these, the score is shown as "not trusted". The instructions are corrected and tested again on other findings.

## How it shows the targets

| Target | What is shown |
|---|---|
| 90% caught | Plan, standards and tests: a share, with the size of the list, that can meet or miss the target. Bugs and maintainability: a share marked "at most", which can miss the target but never prove it. Security: a count of problems caught and missed, left out of this target because ten changes hold too few |
| Under 10% false | Wrong, cannot happen, by design and not this change's, each apart and added up, as a range when some claims are "cannot tell". With 110 claims the margin would be about 6 points either way; the split sets the real number |
| Few nitpicks | Nitpicks for each review |
| Under $3.00 a review | Already recorded: $0.21, $0.53 and $0.22 on average for the three reviewers. The judge's own cost is kept apart |
| Nothing new on the second run after fixes | **Cannot be read from the saved reviews.** It needs the findings fixed and the changes reviewed again |

## Cost, at list price

- **Judging: $0.11 to $0.15 for each finding and judge.** Measured on the last three judges: 63 findings for $7 to $9.50, depending on the cache price. **Treat this as the least it will cost:** that judge gave one verdict for each finding, and this one answers six questions for each claim, with test-gap rows split into their cases. Marking the calibration findings first gives the real price.
- The 30 reviews hold about 280 findings and 49 test-gap rows. Two judges, and a third on about a third of them, come to **at least $85 to $115**. The newest reviewer alone (about 110) is **at least $28 to $38**.
- **Labelling: $40 to $80, a guess.** Two agents on ten changes. One change goes first, to replace the guess with a measured price.

## Already visible without judging

Maintainability is thin. A word search of the 30 reviews found only a few such findings: a second configuration parser beside the main one, a page that rebuilds a scorecard it is already served, a scoring function nothing calls, a comment that contradicts its code. Only labelling can tell whether the changes had little to find or the reviewers missed it.
