---
id: todo/code-skeptic-whole-review-judge
title: Build a judge that scores the whole Code Skeptic review, not only bugs
doc-type: todo
component: KyberSquad
status: draft
owner: dpalfery
last-reviewed: 2027-01-01
---

# Build a judge that scores the whole Code Skeptic review

**The owner stopped the judge on 2026-12-31.** It matched 6 of their 12 marks where 10 were needed, and a judge that checks a
reviewer was not worth its cost. No review was scored with it.

**Next action: get closer to Kilo.** Our reviewer now runs on the commit Kilo first reviewed, and what only Kilo found is the
feedback. Three rounds on five pull requests found 9 or 10 of Kilo's 57 accepted findings. Round 4, with maximum effort and
separate passes for code, tests and documents, found 32. The code pass is the weak one (13 of 30). Stricter
instructions did not help it (round 5), and a session that loops over the changed files cost
more on 844 and found no more (round 6). A text of 132 words with the same flow found the most
on 844, 8 of 11, but reported 141 findings for $5.65 (round 7). Four tracks (code, tests, documents, plan) with the docs and code graph tools, kept to the change, found 11 of 14 on 877,
a change no version had seen, for $4.40 (round 8). A new version stands beside the current one: one call to the agent `kw-skeptic`, which starts
`kw-skeptic-worker` once for each list and once to settle (five times on 847), explained in `REVIEWER-DESIGN.md`. On 847 it found 8 of 11 for $4.83
in 38 minutes at the highest effort, and 3 of 11 for $0.89 in 6 minutes one setting lower (rounds 10 and 11). The next step is to get the score of
the first at close to the time of the second. Then confirm on the unseen pull requests 837, 846, 848 and 860, and bring the cost from $4.85 to under $3.00.
`RESULTS.md` has the rounds, and `kilo-round1.json` lists every finding. The rest of this file describes the judge and is kept as a record.

The Code Skeptic is a low-cost, single-agent code reviewer (skill `kw-code-skeptic`, added in
[pull request 829](https://github.com/dpalfery/kyber-weave/pull/829)). Its old judge scored almost only bugs, and called
a finding "false" even when it was true but unlikely or by design. The new judge scores six areas separately: tests,
standards, plan, security, maintainability and bugs.

## Continue on another machine

Check out the branch `claude/feat/code-skeptic-agent`, or `main` once it is merged. Everything needed is in
`.claude/skills/conductor-hill-climb/scripts/review-eval/`:

| File | What it is |
|---|---|
| `judge/DESIGN.md` | The judge's design, its trust rules and its costs |
| `judge/judge.py` | The judge; its header says how to run it. `judge-test.py` holds its tests |
| `judge/split.md`, `judge/judge.md`, `judge/match.md` | What the splitting, judging and matching agents are told |
| `judge/marked-claims.json`, `judge/judged-marked.json` | The claims behind the owner's marks, and every judge's answer to them |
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

## Decided by the owner, 2026-12-31

1. "Under 10% false" also counts findings that are true but cannot happen, are by design, or do not belong to the change, each shown apart.
2. Listing what should have been found is paid for, one change first to get the real price.
3. The newest reviewer is judged first.

## Decision the judge was waiting for

Does an approved plan excuse lost data? The design says never, but the owner marked such a finding "by design" (mark 10).

## Steps

1. Done: the owner's twelve marks are in `judge/marks.json`.
2. Done: the judge in `judge/`. One agent splits the findings into claims once, two blind judges answer the same list, a third for disagreements, and matching to the known lists as a separate step.
3. Done, and failed: 6 of 12 marks, at about $0.17 a claim. Correct the instructions, have the owner mark about twelve other findings, and test again. It must match at least 10 of 12 (`judge/DESIGN.md` says what happens when a mark is "Can't tell") and must not swap "wrong" and "worth fixing".
4. Label one change, report the price, then label the other nine.
5. Judge the newest reviewer (`run100`, about $30), then the other two if agreed.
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
