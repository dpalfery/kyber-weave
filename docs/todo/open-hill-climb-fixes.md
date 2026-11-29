---
id: todo/open-hill-climb-fixes
title: Open hill-climb fixes log - conductor defects still open after the 2026-11-28 climb and comparison run, with fix ideas
doc-type: todo
component: KyberSquad
status: draft
owner: dpalfery
last-reviewed: 2026-11-28
---

# Open hill-climb fixes log

The conductor hill climb of 2026-11-28 (runs 1 and 2) and the Kyber-versus-stock-Copilot comparison run
on the same day left these defects open. Each one needs an owner decision before it is fixed. The
fixes already approved ship on the climb branch `claude/fix/conductor-hill-climb-2026-11-28`.

Defect ids match the climb ledger. "Comparison run" is the Kyber run that opened
dpalfery/hotshot-logistics-demo#200.

## Decisions to make

| Id | Axis | What happens | Fix ideas | Decision needed |
|---|---|---|---|---|
| D16 | quality, cost | A review seat hit its 30-call budget (`KW-ARB-BUDGET-001`). 14 of its 31 calls were waste: 8 `docs_answer_question_from_repo_documentation` queries for the plan's Decisions and about 6 near-duplicate CodeGraph lookups. It wrote "not examined: integration-test input sites", that line is only a warning (`KW-REVIEW-054`), and the council approved anyway. | **A.** A section the query names comes back whole: a first answer is capped at 3,000 characters (`ExploreAnswer.WindowCharBudget`), so the 4,700-character Decisions table came back as a slice from D5, and a table is cut row by row. **B.** A query that names a document's id or path anchors to that document: today `ScoreExact` scores the id only when the whole query equals it. **C.** Don't follow a plan's own Closeout mapping table as an index (`TryAnswerFromIndexRow`): it sent a D1-D3 question to `architecture.md`, and the confidence went negative (-0.47) because it is not re-scored after the redirect. **D.** Tell agents to continue with the cursor when the answer continues in the same section, not "ask a narrower question". `ComputeTopicConfidence` measures the lead over the second-best match, so a correct answer next to a similar table scores 0.03-0.51. **E.** `review-lens.md:45`: when the packet names a file, read that file; the docs tool is for questions with no named file. | Owner said fix the tool and the reviewer so they get it right the first time, with no follow-up seat. Approve A-E as the scope. |
| D17 (D7) | efficiency | A worker's shell command ran in the canonical checkout, and the checkout guard (`KW-ARB-CHECKOUT-001`) refused it, costing a retry. 7 denials in run 1, 1 in the comparison run. | Put the run worktree path into every worker packet as the working directory, with an explicit `cd <worktree> &&` prefix rule in the worker baseline. Or have the guard's denial message print the exact corrected command. | Which of the two, or both. |
| D12 | efficiency | The Playwright stale-response race test draws a timing finding in nearly every review cycle. Each fix moves the wait, but the lens asks for an application-side completion signal the app does not expose. | **1.** Lens rule: raise the missing seam once, then a `PR note:`. **2.** The architect plans the test seam up front when a task carries a race test. | Rule 1 or rule 2. |
| D3 | efficiency | A worker's escalation named its gate report by a relative path. The architect looked in the run worktree, missed it, then searched. | The escalation digest prints the report's absolute path, or names the task worktree it is relative to. | Approve (small, mechanical). |
| D8 | speed, quality | A medium-rated UI task with timing-sensitive Playwright tests hit the 3-cycle cap in runs 1 and 2 and needed architect mediation and a `dev-hard` retry. It did not repeat in the comparison run. | Keep watching. If it repeats: rate tasks that carry race or timing tests as hard, or give `dev-medium` a skill on deterministic waits. | None yet. |
| D9 | speed | An escalation sat 6.5 minutes while a parallel task finished, because parallel task calls issued in one conductor turn all return before the conductor acts. | Check whether Copilot CLI can run sub-agents in the background; if so, dispatch parallel tasks that way. | None yet: needs the harness check. |
| D11 | quality | A lens re-seated to verify its own earlier finding skipped on its applicability rule, so the earlier finding was never re-checked. | A re-check seat never skips: verifying its own prior finding is always applicable. | Approve (prompt edit). |

## kw-docs code tools (owner approved 2026-11-28; conductor run after D16 and D19 land)

CodeGraph's `codegraph_explore` answers came back at 46-62K characters, so agents fell back to text
searches (33 in comparison run r8). Wrap the CodeGraph command line in kw-docs tools, each with a
character budget:

1. Find a symbol (`codegraph query`): name, kind, file and line, signature.
2. Callers (`codegraph callers`): one line each, production before tests.
3. Impact (`codegraph impact` plus `docs_find_documents_citing_code_symbol`): dependents, covering tests, citing docs.
4. Read one symbol (`codegraph node`): its line-numbered source only.
5. Flow between symbols (`codegraph explore --max-files 3`): the call path, bounded.
6. Writes: where a field or property is assigned. CodeGraph has no such command; design how to derive it.

Then run the kw-docs comparison twice, with the CodeGraph MCP server on and off. Remove it from
Kyber's deploy only if the kw-docs tools match or beat it on calls and cost.

## Review cost (owner's next focus after D16)

In the comparison run the review council used about 19M of the run's 31M tokens. The coordinating
`code-reviewer` alone used 10.5M over 3 dispatches and 489 tool calls, more than all 29 lens seats
together (8.5M). Kyber cost 4.5 times as much as stock Copilot (435 against 96 AI units) and took 5
times as long. Ideas, none decided:

- Measure where the coordinator's 489 calls go before cutting anything.
- Fix D16 first: its waste is part of this figure.
- Seat fewer lenses in a re-check cycle, and let the coordinator read seat files rather than re-derive them.

## Comparison run analysis still open

- The demo's user story was designed as a database-to-UI change. Neither PR 200 (Kyber) nor PR 201
  (stock Copilot) changed C# production code: both read the counts through the existing
  `GET /api/job?status=` endpoint. Find out whether the run used the wrong prompt or the backend half
  of the feature is already in `main`.
- Decide whether to rerun the comparison with matched coding models (stock Copilot coded on GPT-6.2 Sol,
  Kyber's workers on MAI Code 2 and MAI Code 2 Flash), twice each.
