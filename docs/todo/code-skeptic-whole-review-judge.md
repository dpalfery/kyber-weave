---
id: todo/code-skeptic-whole-review-judge
title: Build a judge that scores the whole Code Skeptic review, not only bugs
doc-type: todo
component: KyberSquad
status: draft
owner: dpalfery
last-reviewed: 2026-12-31
---

# Build a judge that scores the whole Code Skeptic review

**Next action: the owner answers the three questions, then the judge is built.** The owner's twelve marks on eleven sample findings are saved.
The design is written. No judge code exists, no judge has run, and there are no scores.

The Code Skeptic is a low-cost, single-agent code reviewer (skill `kw-code-skeptic`, added in
[pull request 829](https://github.com/dpalfery/kyber-weave/pull/829)). Its old judge scored almost only bugs, and called
a finding "false" even when it was true but unlikely or by design. The new judge scores six areas separately: tests,
standards, plan, security, maintainability and bugs.

## Continue on another machine

Check out the branch `claude/docs/code-skeptic-judge`, or `main` once its pull request is merged. Everything needed is in
`.claude/skills/conductor-hill-climb/scripts/review-eval/`:

| File | What it is |
|---|---|
| `judge/DESIGN.md` | The proposed judge, its trust rules and its costs |
| `judge/calibration.html` | The sheet the owner marked |
| `judge/marks.json` | The owner's twelve marks, made 2026-12-31, by finding number and answer code |
| `judge/reviews/` | 30 saved reviews, already paid for: `kw-<change>-run<n>.md` |
| `judge/old-instructions.md` | What the old judge was told, for comparison only |
| `cases-round13.json` | The ten changes with their 38 known bugs, 21 of them serious |
| `judged-round13.json` to `judged-round16.json` | The old judge's verdicts |
| `RESULTS.md` | Every test so far; the judge's results go here too |

The three reviewers: `run1` is gpt-6.1-terra with the old instructions, `run62` is gpt-6.2-sol with the old instructions
and was never judged, and `run100` is gpt-6.1-terra with the plan and the standards.

The code of the ten changes is not in the branch. This command, run from the repository root, rebuilds it in a new folder:

```bash
for n in 536 253 592 266 404 577 87 669 409 257; do
  git fetch origin "$(python3 -c "import json;print(next(c['head'] for c in json.load(open('.claude/skills/conductor-hill-climb/scripts/review-eval/cases-round13.json'))['cases'] if c['id']=='kw-$n'))")"
done
work="$(mktemp -d ~/kw-review-eval.XXXXXX)"
KW_REVIEW_EVAL="$work" HC_KW_REPO="$PWD" \
  KW_REVIEW_CASES=.claude/skills/conductor-hill-climb/scripts/review-eval/cases-round13.json \
  python3 .claude/skills/conductor-hill-climb/scripts/review-eval/review_eval.py prepare
echo "The ten changes are in $work/cases"
```

Each run makes a fresh folder on purpose: an old one stays tied to the checkout that made it and fails from any other.

## Decisions waiting for the owner

1. Does "under 10% false" also count findings that are true but cannot happen, are by design, or do not belong to the change? Recommended: yes, each shown apart.
2. Pay for listing what should have been found, a guessed $40 to $80 for the ten changes? Recommended: yes, one change first to get the real price.
3. Judge the newest reviewer first (at least $28 to $38), or all 30 reviews (at least $85 to $115)? Recommended: the newest first.

"Build it" accepts all three recommendations.

## Steps after the yes

1. Done: the owner's twelve marks are in `judge/marks.json`. Before using them, settle mark 7b with the owner. It is marked `wrong`, but the code does show the header twice: once in the shared context and once in the turn's own block. The sheet did not say where the second copy appears.
2. Build the judge in `judge/`: one agent splits the findings into claims once, two blind judges answer the same list, a third for disagreements, and matching to the known lists as a separate step.
3. Run it on the eleven marked findings, using the split on the sheet. It must match at least 10 of the 12 marks (`judge/DESIGN.md` says what happens when a mark is "Can't tell") and must not swap "wrong" and "worth fixing". Record the real price.
4. Label one change, report the price, then label the other nine.
5. Judge the newest reviewer (`run100`), then the other two if agreed.
6. Record the scores, the agreement between judges and the cost in `RESULTS.md`, and commit.

## Rules the owner has set

- No scoring by breaking the code on purpose and running the tests.
- Buy no new reviews, and run no scoring judge before the design is agreed. Ask before spending.
- A file the change touches belongs to the change, with every problem in it, however old.
- A finding about an input must show that the input can happen.
- Repository rules live in `REVIEW.md` and `docs/standards/`, not in the skill.
- The existing review skills, review agents and council stay unchanged.
- Targets: over 90% caught, under 10% false, few nitpicks, under $3.00 a review, nothing new on the second run after fixes.
  The last one cannot be read from the saved reviews: it needs the findings fixed and new reviews.
