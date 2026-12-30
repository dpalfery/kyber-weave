---
id: reference/autonomous-gates
title: Autonomous gates inventory
doc-type: reference
status: current
owner: dpalfery
last-reviewed: 2026-12-29
---

# Autonomous gates inventory

Full inventory of every gate reachable in autonomous mode on `main` `2089297`,
prepared as item A of the
[reduce autonomous gates plan](../archive/plans/2026-10-24-issue-386-reduce-autonomous-gates.md).
It classifies each gate as **keep**, **reduce**, or **collapse**, records the
autonomous behavior for each, and gives the irreversible-action justification
for every keep. Removals already made by PR #424 are recorded as
removed — not reinstated.

Baseline: `main` at `2089297`. Sources read on that baseline:
`products/kyber-squad/agents/conductor/references/autonomy.md`,
`execution-and-review.md`, `plan-path.md`, `spec-path.md`, `intake-path.md`,
`products/kyber-squad/agents/conductor.md`,
`products/kyber-squad/agents/code-reviewer.md`,
`products/kyber-squad/agents/architect/references/autonomy-decisions.md`,
`plan-authoring.md`,
`products/kyber-squad/skills/product-owner/SKILL.md`,
`products/kyber-squad/skills/code-review/SKILL.md`,
`review:` in `.kyber-weave/kyber-weave.yml`, and
`src/KyberWeave.Application/Review/VerdictEngine.cs` with `review verdict`
rules 1–4. See [review council architecture](../code-review/architecture.md),
[Kyber-Squad architecture](../kyber-squad/architecture.md), and the
[rule reference](../ci-pipelines/rule-reference.md).

Supervised mode is unchanged: every gate below is relayed to the user exactly
as its contract states. This page describes autonomous mode only.

## How to read this inventory

Each row names:

- **Gate id / trigger** — the status marker, contract section, or verdict rule
  that raises the gate.
- **Owning specialist** — the agent or skill that records the decision.
- **Autonomous behavior** — one of three:
  - `auto-approve with provenance` — conductor re-invokes the owner with
    `AUTONOMOUS_APPROVAL: <gate id>`; the owner records the approval in
    `## Decisions` with `autonomous: recommendation accepted`. The final plan
    approval is the exception: the conductor records it through the finalize
    tool, which writes only the approval row and the status.
  - `park` — stop reworking that one item (a circuit-breaker cluster, or a
    gap whose recommendation was accepted) and list its id in the draft pull
    request. Park never holds back delivery; the run continues with
    unaffected work. Review council findings are not parked: they follow the
    review loop in §5 until the verdict prints `fix round: none` or its hard stop.
  - `hard-stop` — the run relays to the user and stops; nothing proceeds
    past the gate without a human answer.
- **Disposition** — `keep` (stays human), `reduce` (stays but fires less
  often or on fewer severities), or `collapse` (two presentations merged into
  one without removing either approval).
- **Irreversible-action justification** — required on every `keep`: why the
  gate guards a destructive or otherwise irreversible action.

```mermaid
flowchart LR
    Intake["intake choice"] --> PlanSpec["plan / spec READY_FOR_REVIEW"]
    PlanSpec --> Tasks["tasks approval"]
    Tasks --> Exec["approve and execute"]
    Exec --> Mode["mode-change re-approval"]
    Mode --> TG["developer task-gate"]
    TG --> Draft["draft PR pushed (no gate)"]
    Draft --> Val["docs validate / docs drift"]
    Draft -.->|only if review.council.enabled| Council["whole-change council<br/>verdict rules 1-4"]
    Draft -.->|only if a person asks| PrePush["pre-push self-review (runs after the draft push)"]
    Council -.-> Val
    PrePush -.-> Val
    Val --> Delivery["ready once required CI passes<br/>(any verdict goes in the PR description)"]
```

## 1. Intake and promotion

| Gate id / trigger | Owning specialist | Autonomous behavior | Disposition | Notes / irreversible-action justification |
|---|---|---|---|---|
| `intake choice` — `STATUS: INTAKE_RECOMMENDATION` (`PLAN` vs `SPEC`) in the intake-path assessment | `architect` (assessment), `conductor` (routing) | `auto-approve with provenance` — the architect's `RECOMMENDED` choice is recorded as the choice; `AUTONOMOUS_APPROVAL` provenance per the autonomy contract | keep | Choosing the wrong artifact type wastes the run and orphans downstream approvals. The choice is cheap to record but expensive to redo, so the recommendation is accepted with provenance rather than silently routed. Supervised mode asks the user. |
| Defect diagnosis — `TRIVIAL \| NEEDS_ARCHITECT` before promotion | `bug-crusher-investigator`, `architect` | `auto-approve with provenance` for `TRIVIAL`; `NEEDS_ARCHITECT` routes per contract | keep | Diagnosis gates implementation authority. Skipping it would authorize work from symptoms. Irreversible in the sense of wasted execution and scope creep — keep the ordering. |
| Promotion — pre-create empty plan/spec file on harnesses that withhold file creation | `conductor` | `auto-approve with provenance` — mechanical step, no decision | keep | File-system write that enables the author. No human judgement involved; keep as automatic. |

## 2. Plan-path gates

| Gate id / trigger | Owning specialist | Autonomous behavior | Disposition | Notes / irreversible-action justification |
|---|---|---|---|---|
| Plan Draft `STATUS: NEEDS_DECISION` (non-hard-block) | `architect` | `auto-approve with provenance` — accept `RECOMMENDED`, record `autonomous: recommendation accepted` | keep | Plan decisions constrain all downstream execution. Auto-approval preserves the decision record while keeping the run moving; the draft pull request review is the human safety net. |
| Plan Draft hard-block `ESCALATION: hard_block` with `RECOMMENDED: none` | `architect` | `hard-stop` — relay with `SOURCES_SEARCHED` + `COST_OF_WRONG` + `RECOMMENDED: none` and stop | keep | **Irreversible-action justification:** high risk of being wrong AND no safe recommendation. Proceeding would commit execution to an ungrounded choice. Must stay human. |
| `STATUS: PLAN_READY` verification (`## Decisions` complete, mode + contract present, `docs validate` + `docs drift` pass) | `architect` | `auto-approve with provenance` — mechanical verification, recorded | keep | Guards executing an incomplete contract. Keep the check; autonomous mode does not weaken it. |
| Final **approve and execute** → plan finalized | `conductor` (records with `AUTONOMOUS_APPROVAL` through `docs_finalize_approved_plan_and_write_task_file`; fallback: re-invokes `architect`, which returns `STATUS: PLAN_FINALIZED`) | `auto-approve with provenance` | keep | **Irreversible-action justification:** authorizes execution and spend of the whole run. The approval is recorded twice (presentation + ledger row) so a silent execution cannot happen. |
| Mode-change re-approval — `development-mode` change reopens Test/verification contract approval | `architect` | `hard-stop` in effect: return to Draft and require re-approval; in autonomous mode the re-approval itself is `auto-approve with provenance` once re-presented | keep | Changing the contract after approval invalidates prior evidence. Keep the reopen; autonomous mode still records it. A change of `autonomy` alone is not a mode change and reopens nothing. |

## 3. Spec-path gates (per-phase READY_FOR_REVIEW)

| Gate id / trigger | Owning specialist | Autonomous behavior | Disposition | Notes / irreversible-action justification |
|---|---|---|---|---|
| Requirements `READY_FOR_REVIEW` | `product-owner` | `auto-approve with provenance` via `AUTONOMOUS_APPROVAL: <gate id>` | keep | Requirements bind design and tasks. Keep the per-phase approval; autonomous mode only changes who answers it. |
| Design `READY_FOR_REVIEW` | `product-owner` | `auto-approve with provenance` | keep | Same as requirements: approving a design authorizes downstream task derivation. |
| `tasks approval` — tasks-phase `READY_FOR_REVIEW` (`GAPS`, `OPEN_QUESTIONS`, Test/verification contract) | `product-owner` | `auto-approve with provenance` today; **collapse** proposed (see §13) | collapse | Happy path (no gaps, no open questions) merges this presentation with approve-and-execute into one consolidated review carrying two `AUTONOMOUS_APPROVAL` rows. Any gap or question disables the collapse. Supervised mode keeps separate gates. |
| Final **approve and execute** → `STATUS: SPEC_FINALIZED` (with validation evidence) | `product-owner` | `auto-approve with provenance` | keep | **Irreversible-action justification:** authorizes execution of the task graph. Never execute a Draft artifact; this gate is the Ready transition. |
| Mode-change re-approval — post-approval `development-mode` change reopens tasks + contract | `product-owner` | `auto-approve with provenance` once re-presented; revision reopens downstream phases | keep | Same rationale as the plan path: the contract changed, so the approval must be re-earned. |
| `STATUS: REQUIREMENTS_GAP` / `DESIGN_GAP`, `SPEC_WRITE_ERROR`, `BLOCKED` | `product-owner` | `park` for gaps with recommendations accepted; `hard-stop` for write errors, missing credentials, or unresolvable `BLOCKED` | keep | Missing facts no one can supply and write errors are unresolvable by the run. **Irreversible-action justification:** proceeding without the artifact would execute against a stale or absent contract. |

## 4. Execution gates

| Gate id / trigger | Owning specialist | Autonomous behavior | Disposition | Notes / irreversible-action justification |
|---|---|---|---|---|
| Developer `task-gate` — `TASK_GATE: PASS \| FAIL \| NONE_DECLARED \| NONE_APPLICABLE \| UNAVAILABLE` per `review.task-gates` | Owning developer (`dev-easy`, `dev-medium`, `dev-hard`, `devops`) | `auto-approve with provenance` on `PASS` / `NONE_DECLARED` / `NONE_APPLICABLE`; rework on `FAIL` or missing line, to the same worker session (circuit-breaker after 3 reworks per key) | keep | **Irreversible-action justification:** the deterministic exit gate is the only evidence a task is done. No agent audits a single task; removing this gate would let unbuilt or unformatted code reach the council. `code-reviewer` remains the single whole-change council, never a per-task reviewer. |
| Iteration circuit-breaker (`ITERATION_CAP_EXCEEDED`, `THRASH_OSCILLATION_DETECTED`, `INVARIANT_CONTRADICTION`, `BLAST_RADIUS_EXCEEDED`), `STATUS: ESCALATION` | `conductor`, `architect` (mediation) | `park` — halt rework for that cluster, record `ESCALATION: circuit-breaker`, continue unaffected work | keep | Prevents thrash loops from consuming the run. Keep: unbounded retry would spend execution without converging. |
| Unresolved circuit-breakers | `conductor` | `report` — never blocks or parks anything. Listed in the draft pull request and final report as pending human review; delivery continues. Keeps rework on its cluster halted and is listed in the PR as an open finding | reduce | Non-fatal in autonomous mode by design: the draft pull request is the human review. Supervised mode is unchanged. |

## 5. Whole-change council gate

This gate runs only when the host turned on `review.council.enabled`. It is off by default, and then
the run goes from the documentation closeout to delivery with no council.

| Gate id / trigger | Owning specialist | Autonomous behavior | Disposition | Notes / irreversible-action justification |
|---|---|---|---|---|
| Whole-change `council` — `code-reviewer` over the accumulated diff at the end of the run, then again after each fix round (procedure steps 1–5, adversarial confirm, adjudication, `review verdict`) | `code-reviewer` (orchestrator and adjudicator), `review-lens` / `review-triage` seats | `auto-approve with provenance` on `APPROVE`; at the loop's hard stop the open findings are listed in the PR description as pending human review, and delivery continues | reduce | The draft pull request is pushed before this runs. The verdict goes in the PR description and does not gate ready-for-review; required CI does. The verdict's `fix:` lines start the review loop: every finding at or above `review.policy.fix-level` (default `minor`) and every failed blocking gate goes to its owning worker (after an `APPROVE` too), and the council re-reviews in verifier mode until the verdict prints `fix round: none`. The hard stop is 5 cycles, or 3 in a row without the critical and major count falling. Each cycle's gates run as `review gates . --base <base> --council --deadline --out <cycle>/gates.json`: `--deadline` bounds the run at `review.council-deadline-seconds` (default 600), and a gate that times out or that the deadline stops is NOT RUN, never a blocking failure. Without `--deadline` nothing changes for CI, task gates or `--gate` re-checks: a timed-out blocking gate still fails there. Council findings are reported rather than stopping delivery. |
| Per-task council invocation (without a human asking) | — | Refused: the reviewer says the routing is wrong rather than proceeding | keep (as a ban) | Per-task LLM review was removed by #424 and is not reinstated; the `task-gate` owns per-task evidence. Running fifteen lenses per task is cost without coverage gain. |

## 6. Pre-push self-review gate

| Gate id / trigger | Owning specialist | Autonomous behavior | Disposition | Notes / irreversible-action justification |
|---|---|---|---|---|
| Pre-push `self-review` — sync + whole-change council re-run over the final diff + defect-class checklist + evidence | `code-reviewer` skill procedure run by the delivery agent | `report` — the latest verdict and any open major-or-worse finding go in the PR description; the push is not stopped | reduce | The gate still fixes what has a bounded fix, re-reviews the fix as a verifier cycle, and uses that later verdict. A verdict computed before a fix is void. It no longer blocks the push: the draft pull request is pushed and required CI decides readiness. |

This gate runs only when a person asks for it. No session starts it, or any other code review, on its
own finished change; the declared deterministic gates are the check. The one exception is the end-of-run
whole-change council above, on a host that turned on `review.council.enabled` (off by default).

"Pre-push" is the name of this gate, kept for its heading and its references. It does not mean the
gate runs before the push. The draft pull request is pushed first, and a draft push never waits for
this gate. Required CI decides readiness.

## 7. Docs gates

| Gate id / trigger | Owning specialist | Autonomous behavior | Disposition | Notes / irreversible-action justification |
|---|---|---|---|---|
| `docs validate` (blocking gate, `KW-DOC-*`, `KW-CONFIG-REG-*`, `KW-DOC-LIFECYCLE-*`) | `docs-dev`, enforced by `GateRunService` | `hard-stop` — a failing blocking gate forces `REQUEST_CHANGES` per verdict rule 1; fix and re-gate | keep | Governance corpus must stay at zero findings. Removing it would let drift ship as truth. |
| `docs drift` (`KW-DOC-DRIFT-*`: `code-refs` and `api-endpoints` resolution against the code graph) | `docs-dev` | `hard-stop` on the same blocking-gate path | keep | Drift means the documentation claims coverage it no longer has. Keep; editing anything under `docs/` re-runs both checks in the same change. |

## 8. Verdict rules

The `verdict rules` are evaluated in fixed order by `VerdictEngine.Evaluate`.
The first rule that fires decides. Findings below `min-confidence` are dropped
before rules 2–3; coverage is reported, never decisive.

| # | Rule | Verdict | Autonomous behavior | Disposition |
|---|---|---|---|---|
| — | `KW-REVIEW-008` (formerly `always-human` reserved paths) | Retired | Retired by 2026-11-02 owner directive; Review Council verdict is binary (`APPROVE` or `REQUEST_CHANGES`) | Retired |
| — | `KW-REVIEW-009` (formerly `max-reviewable-lines` size ceiling) | Retired | Retired by 2026-11-02 owner directive; Review Council verdict is binary (`APPROVE` or `REQUEST_CHANGES`) | Retired |
| 1 | A blocking gate failed → `KW-REVIEW-005` (includes `docs validate`, `docs drift`, build, test, analyzers, and every other `blocking: true` gate) | `REQUEST_CHANGES` | `hard-stop` — cannot be approved past; the owning worker fixes it inside the review loop, and the next cycle's verdict governs | keep — **irreversible-action justification:** a failing blocking gate is failed evidence; approving past it would ship unverified claims |
| 2 | Any surviving `critical` finding → `KW-REVIEW-006` | `REQUEST_CHANGES` | Review loop until `fix round: none` or its hard stop (5 cycles, or 3 without the count of findings to fix falling; open findings listed in the PR, delivery continues); minor findings never block here (they are fixed in the loop) | reduce — gate only on Critical and Major per owner decision Q3; Minor/Info are reported, never blocking |
| 3 | Surviving `major` findings reach `major-count-blocks` (`3`) → `KW-REVIEW-007` | `REQUEST_CHANGES` | Same review loop as rule 2 | reduce — same Q3 scope as rule 2 |
| 4 | Otherwise | `APPROVE` | `auto-approve with provenance` — deliver per §11 | keep |

`KW-REVIEW-001` (dropped, missing evidence), `KW-REVIEW-002` (below
confidence floor), `KW-REVIEW-003` (suppressed), `KW-REVIEW-004`
(suppression expired), `KW-REVIEW-010` (coverage below floor), and
`KW-REVIEW-012` (no coverage report) shape the accepted-finding set but never
decide the verdict. Blocking gates that fail shut the run regardless of how
clean the council was. Former rules `KW-REVIEW-008` and `KW-REVIEW-009` are
Retired in place, leaving the verdict binary (`APPROVE` or `REQUEST_CHANGES`).

## 9. Hard stops

These stay human in autonomous mode. No task in the reduction plan weakens
them. If implementation finds one of them in the way, the worker stops and the
conductor returns `STATUS: NEEDS_DECISION`.

- **merge, publish, delete, spend** — committing to a feature branch, pushing
  it, and opening a **draft** pull request are allowed; merging is not.
  CI minutes triggered by the push are expected cost, not the spend hard stop.
- **Unresolvable `STATUS: BLOCKED` or write errors** (`PLAN_WRITE_ERROR`,
  `SPEC_WRITE_ERROR`), such as missing credentials or access — relay the
  evidence and stop. A check that a missing local dependency stops (a database
  not running, an unset environment variable) is not one: it is recorded as
  `NOT VERIFIED: <command> — <reason>` and delivery continues to a draft pull
  request ([autonomy contract](../../products/kyber-squad/agents/conductor/references/autonomy.md#hard-stops)).
- **`RECOMMENDED: none` hard blocks** — the only item relayed mid-run, batched
  with `SOURCES_SEARCHED` + `COST_OF_WRONG`. A hard block carrying a real
  `RECOMMENDED` option is decided as
  `autonomous: low-confidence, no authoritative source`, not relayed.
- **Blocking-gate failure → `REQUEST_CHANGES`** (verdict rule 1) — a failing
  blocking gate cannot be approved past.
- **Standard review procedure** — the `code-reviewer` per-task ban, the
  whole-change council, and the on-request pre-push self-review's sync/council/checklist/
  evidence steps stay as written; only finding-severity gating changes per Q3.

The opt-in operator channel ([ADR 0045](../adr/0045-conductor-operator-channel-opt-in.md)) supplements
these hard stops; it never replaces them. When it is on, an unattended run may send a hard-block
question to the operator and wait for one reply. The MCP server that carries it is named by the
operator, through `KYBER_SQUAD_OPERATOR_CHANNEL_SERVER`, so the product does not fix a name. That
reply answers that question only and cannot clear any hard stop above. The channel exists only on
Copilot CLI at global scope, so on every other target the hard stops work exactly as before.

## 10. Always-human paths

**Retired.** By the 2026-11-02 owner directive, `NEEDS_HUMAN`, `always-human` paths (`KW-REVIEW-008` / `KW-REVIEW-011`),
and the `max-reviewable-lines` size ceiling (`KW-REVIEW-009`) are retired. The Review Council verdict is now
strictly binary: `APPROVE` or `REQUEST_CHANGES`.

Historically, touching paths such as `products/kyber-squad/profiles/capabilities.yml`,
`products/kyber-squad/agents/**`, `.kyber-weave/kyber-weave.yml`, `**/*secret*`, or `**/*credential*`
forced `KW-REVIEW-008` → `NEEDS_HUMAN`. Under the autonomous delivery model, the draft pull request itself
is the human review before merge. Any critical or major defect discovered in these files is adjudicated through
standard council findings requesting changes (`REQUEST_CHANGES`), or auto-approved (`APPROVE`) when clean,
without needing a separate `NEEDS_HUMAN` escape hatch.

## 11. Push rule (Q5)

Autonomous delivery follows the current `autonomy.md` contract verbatim. This
replaces the earlier rule that held an unapproved change back from the remote.

- Push a **draft** pull request whatever the council verdict. The council
  reviews the pushed branch, or the local branch when the push fails, and never
  waits for a pull request. A pull request that cannot be opened stops nothing:
  the run finishes locally and reports `NOT DELIVERED: pull request — <reason>`.
- Mark it ready once required CI passes. Its wait is at most 60 minutes. If CI
  fails or is not done, it stays draft and the report says what it is waiting for.
- The council verdict, every `autonomous: low-confidence` decision, the
  auto-approved gate count, and every pending human review item (an unresolved
  circuit-breaker) go in the PR description. None of them blocks delivery.
- **Never** merge. Assign the PR to the invoking user.

Before the push, sync the remote head and base branch (merge, never rebase,
never force-push). After the push, run the self-review only when a person asked
for it: review the whole accumulated diff, fix what has a bounded fix, re-review
the fix as a verifier cycle, and use that later verdict in the PR description. A
pre-fix verdict is void. The end-of-run council, when the host turned it on, is
the separate review in section 5.

## 12. Removed by #424 — not reinstated

These gates were removed by PR #424. They are listed here so a future
reduction does not re-litigate them, and they are **not** reinstated by this
inventory.

- Per-task LLM audits — replaced by the deterministic `task-gate` exit gate
  per ADR 0005 and the 2026-10-20 task-gate plan. Removed by #424 — not
  reinstated.
- Per-task `inspectcode` runs — removed by #424; the tool itself was later removed from
  the squad and this repository ([ADR 0075](../adr/0075-inspectcode-is-removed-from-the-squad.md)).
- Duplicate per-phase re-approvals collapsed by #424 — the remaining phase
  gates above are the post-#424 baseline. Removed by #424 — not reinstated.

## 13. Disposition summary

- **keep** — intake choice, defect-diagnosis ordering, promotion mechanics,
  plan Draft decisions, plan `PLAN_READY` verification, plan and spec
  **approve and execute**, mode-change re-approval, per-phase
  `READY_FOR_REVIEW`, `task-gate`, per-task council ban, `docs validate`,
  `docs drift`, verdict rules 1–4, hard stops, and blocking gates.
  Every keep above carries its irreversible-action justification: without the
  gate, the run would execute, publish, or approve past missing evidence or
  failed blocking gates.
- **reduce** — verdict rules 2–3: gate only on Critical and Major findings;
  Minor findings never block or force `REQUEST_CHANGES`, but under the default
  `review.policy.fix-level: minor` they join the fix round and the loop runs until none is left. Unresolved circuit-breakers are reported in the
  draft pull request and no longer hold back delivery. Circuit-breaker items,
  the whole-change council, and pre-push self-review report into the PR
  description rather than gating the push. A failing blocking gate still forces
  `REQUEST_CHANGES` in the verdict. `NEEDS_HUMAN`, `always-human` paths
  (`KW-REVIEW-008`), and `max-reviewable-lines` (`KW-REVIEW-009`) are retired,
  yielding a binary `APPROVE` or `REQUEST_CHANGES` verdict.
- **collapse** — `tasks approval` + **approve and execute** merge into one
  consolidated presentation (max 2 gates total in the happy spec path) when
  there are no gaps and no open questions; any gap or question reopens
  separate gates. Supervised mode keeps every gate separately. The plan path
  (single approve-and-execute already) does not collapse further.

## Related

- [Reduce autonomous gates plan](../archive/plans/2026-10-24-issue-386-reduce-autonomous-gates.md) — items A–E, decisions Q1–Q5 and D1–D5
- [Review council architecture](../code-review/architecture.md) — three layers, task gates, verdict rules 1–4
- [Rule reference](../ci-pipelines/rule-reference.md) — every `KW-REVIEW-*` id
- [Kyber-Squad architecture](../kyber-squad/architecture.md) — conductor delivery and rendering
- [Configuration](../configuration.md) — `review:` and `task-gates:` host configuration
