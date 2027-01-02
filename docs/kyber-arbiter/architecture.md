---
id: kyber-arbiter/architecture
title: Kyber Arbiter architecture
doc-type: architecture
component: KyberArbiter
source-root: src/KyberWeave.Domain/Arbiter
owner: dpalfery
last-reviewed: 2026-12-30
status: current
decided-by:
  - adr/0053-kyber-arbiter-three-step-decision-gates
  - adr/0054-squad-owned-blocks-in-shared-hook-files
  - adr/0071-the-arbiter-enforces-the-architect-shell-allowlist-on-claude
  - adr/0072-the-arbiter-blocks-only-on-machine-facts-and-confident-model-answers
  - adr/0087-arbiter-rules-live-in-role-and-technology-folders
code-refs:
  - ArbiterEvaluator
  - RuleEngine
  - ArbiterRule
  - ArbiterConfig
  - ArbiterConfigLoader
  - PlanDocumentParser
  - TriggerFactBuilder
  - HeaderBlock
  - CallerResolver
  - InFlightLedger
  - DecisionLog
  - SystemOneClient
  - ArbiterKeyResolver
  - ArbiterEscalationEnvelope
  - CodexHookAdapter
  - CursorHookAdapter
  - PluginHookAdapter
  - FactoryHooksShadowing
  - ArbiterTools
  - ArbiterPluginShim
  - SecondaryTriggers
  - ArbiterTriggerFamilies
  - ArbiterModelTargets
  - CommentSyntax
  - RuleEffects
  - PlanFacts
  - PlanRootResolver
  - HookRunContextResolver
  - HookRunContext
  - HookEvent
  - HarnessHookEventReader
  - ArbiterRuleAdvisory
  - TextExcerpts
  - ArbiterHookTimeout
  - ILostReturnRecovery
  - ArbiterLogFiles
---

# Kyber Arbiter architecture

The Arbiter is a rule engine that gates Squad delegations and review fan-out. It evaluates
each decision in up to three steps inside the hook process, then gets out of the way: step 2
— the reasoning agent — always runs after the block, outside the Arbiter. Decided by
[ADR 0053](../adr/0053-kyber-arbiter-three-step-decision-gates.md), with the blocking contract
below set by [ADR 0072](../adr/0072-the-arbiter-blocks-only-on-machine-facts-and-confident-model-answers.md).

## The blocking contract

**The Arbiter blocks only on a machine fact or a confident model answer that names a violation.**

- **Step 0 decides only what the machine produces itself:** git diffs, files on disk, the harness
  payload and the embedded Squad catalog, plus the answers that let a dispatch proceed.
- **Any judgment that rests on reading agent-written prose is a step-1 question** to the decision
  model (Jev, see [the Jev decision model](jev-decision-model.md)), with a confidence floor. Routing
  headers, plan markdown, task labels, return markers and `TASK_GATE:` lines are all agent-written prose.
- **When the Arbiter cannot decide, it allows and logs.** A parse miss, provider `none`, a provider
  error or timeout, a request over budget, an answer below its floor, and an exception inside the
  evaluator or the hook host are all "cannot decide". `undecidable` maps to the proceeding effect in
  every trigger family, and the decision record keeps the `undecidable` answer with its provider
  status, so the audit trail shows what happened. The one exception is a project config file that
  does not load, which denies a task dispatch (ADR 0072, decision 3).

An agent that writes `plan_file:` instead of `PLAN_FILE:`, or a path with a space, no longer
stops a run: the header tier keeps the raw value, the plan lookup tries it against the file on
disk, and anything still unread goes to the model.

## Terminology

This repository has no managed glossary, so the two overloaded names are fixed here:

- **Arbiter** — the feature: the rule engine, the `kyber-weave-arbiter` hook binary, and the
  `kyber-weave arbiter` CLI surface. Commands are `kyber-weave arbiter …`, the binary is
  `kyber-weave-arbiter`, rule ids are `KW-ARB-*`, and the configuration section is `arbiter:`.
  The **MCP server key** is a fourth name and the only one that changed: `kw-arbiter`, taken from
  `McpServerNames.Arbiter` in `src/KyberWeave.Core/Configuration/` rather than restated here. A
  key, an executable, and a CLI verb are three contracts, so they do not share a spelling.
- **JEV** — one decision-model provider behind the Arbiter (TypeSafe's cloud `jev-*`
  models), alongside local Ollama decision models (`nimble`, `tev1`). JEV never names the
  feature.
  A future [edit hook](../kyber-hooks/README.md) step may ask Jev to judge ambiguous failures
  through the same decision-provider seam.

## Reference material

TypeSafe's skill is linked as reference and nothing more: it is not installed, vendored, or
shipped. Whoever implements the provider client or writes model rules installs it at that
time:

- [TypeSafe's skill](https://github.com/typesafe-ai/skills/blob/main/skills/typesafe-ai/SKILL.md)
- [The Jev decision model](jev-decision-model.md) — this repository's summary of the question
  types, the returned fields, and the one-question-per-judgment and threshold guidance the
  step-1 rules follow

## The engine

`ArbiterEvaluator` is the single entry point for the hook host and the offline `eval`
command. For each event it appends a ledger event first — so a hook killed mid-evaluation
still leaves an entry for `audit` — then builds the trigger's facts, runs step 0 over every
enabled rule bound to the trigger, makes at most one batched step-1 provider call, combines
the answers, and appends one decision record.

- **Step 0** (`RuleEngine` over `ArbiterRule` `decide` clauses) uses a closed predicate set:
  `all`, `any`, `not`, `exists`, `equals`, `in`, `matches`, `subset-of`, `intersects`,
  `count`. First match wins; no match is `undecidable`. Path predicates match through the
  review engine's `PathGlob`.
- **Step 1** (`SystemOneClient`) carries every enabled step-1 rule of the trigger whose
  `ask.when` holds in one `POST <endpoint>/systemone` call keyed by rule id. It is skipped
  once step 0 has produced the trigger family's strongest effect (`escalate`, `skip`, or
  `verify`): step 1 can add a red flag but never overturns plain code. Over budget, on
  provider error, or on timeout, answers are `undecidable` — and with provider `none`,
  step-1 rules report not evaluated, which is not `undecidable`. Both allow. A rule with
  both `decide` and `ask` asks only when step 0 is `undecidable`, and its decision record
  then keeps the step-1 row alone.
- **Combination.** Any escalating rule escalates the trigger; signals are never averaged.
  `undecidable` allows on every trigger. An evaluator exception returns an error result
  that allows; the hook logs `KW-ARB-HOOK-001` with the message, as it does for every
  decision whose provider call failed. Non-allow conductor outcomes render an `ArbiterEscalationEnvelope` in the style
  of the Squad's status handoffs; review outcomes render skip/verify/annotation notes for
  code-reviewer.

A trigger's secondary triggers are evaluated behind it, as described in
[Secondary triggers, families and effects](#secondary-triggers-families-and-effects).

Facts come from `TriggerFactBuilder`: the plan parser over `PLAN_FILE` at evaluation time
(nothing cached or written), git snapshots and diffs, the gate report, the ledger, and the
embedded Squad catalog. `HeaderBlock` parses the closed routing-header set
(`KYBER-ARBITER:`, `PLAN_FILE:`, `TASK:`, `LENS:`, `REFUTE:`); `CallerResolver` ranks the
harness payload above the rendered `--caller`, then header inference. Plan and task identity
come from the headers only — never inferred from the plan index. A `review-lens` or `review-triage`
dispatch carrying `LENS:` classifies as `lens.spawn`, and a `review-lens` dispatch carrying `REFUTE:`
as `refute.spawn`, whether `code-reviewer`, the conductor or `bug-crusher` sends it: the last two seat
the council through the `kw-review-council` skill where a sub-agent cannot dispatch. On a harness whose
hook names no caller, the `LENS:` or `REFUTE:` header itself infers `code-reviewer`. Any notes those
rules return reach the dispatcher, which relays them to the reviewer as the seat's outcome.

`PLAN_FILE:` is a repository-relative path. A value that starts with `/`, contains a
backslash, a space or a tab, has an empty or `..` segment, or appears twice is rejected
from `HeaderBlock.Headers`, and the name goes to `HeaderBlock.RejectedNames`, so a header
that was sent and rejected is distinct from one that was never sent. A second sighting of
a name leaves the validated value absent whichever sighting was valid.

Nothing is thrown away. `HeaderBlock.RawValues` keeps, for each closed name, the value the
prompt wrote in its first 40 lines: a rejected value, the first of a repeated name, a name in
another case or with `-` for `_`, and a header line that sits after the line that ended the
block. The raw values are evidence, never a gate:

- **`PlanFacts`**, the plan reader both the hook and the CLI share, tries the validated
  `PLAN_FILE` and else the raw one through `PlanPathResolver`. A file that resolves inside the
  repository and exists is a machine fact, so a path with a space or an absolute path inside
  the repository reads its plan. A `TASK` that is not an exact id matches the task whose id is
  its first word (`T3 — add the parser` names `T3`).
- **`PlanRootResolver`** finds the working tree the plan lives in. A conductor run writes its plan in
  a git worktree, untracked, while some harnesses run the hook in the main checkout. When the plan is
  not under the hook's directory, the resolver lists the repository's worktrees
  (`git worktree list --porcelain`) and uses the one that holds the plan for the plan, the task file
  and the git facts of that decision; several holding it prefer the one the dispatch names, then the
  newest plan. The dispatch hook builds the prompt it inserts from the same root, so a plan and task
  file that exist only in the run worktree still reach the worker. A return whose headers were
  stripped follows the worktree its body names. The ledger
  stays in the hook's directory, so a dispatch and its return still pair.
- **`delegation.plan-file-raw`** and **`delegation.task-raw`** carry the raw values to the model
  questions.

Model questions read bounded excerpts, cut by `TextExcerpts` to 3,000 characters so a batched
request stays inside the provider budget instead of going unasked: `delegation.head` (the raw
prompt with its headers), `delegation.body-head` (the prompt the worker reads),
`delegation.returned-tail` (the end of the worker's report, where its digest sits) and
`gate.report.claim` (the raw `TASK_GATE:` line). `plan.task-list` lists every task of the plan
as `id: title`, in plan order. `ledger.task-returns` holds up to four stored report tails for this task and
the tasks it depends on: on each `delegate.returned` the evaluator stores the last 2,000
characters of the report in the run store beside the plan (`stores/returns-*/returns.jsonl`),
never in the ledger, which holds no text.

The hook route fills the facts step 1 reads. All of it runs in `HookGitFacts`, except the
finding, which `TriggerFactBuilder` reads from the prompt:

- **`review.diff-summary`** is each changed path followed by its hunk headers, measured from
  the same base as `review.changed-paths`. It is never shortened: a summary missing the one
  file that makes a lens apply could skip that lens, so an oversized one goes over budget and
  answers `undecidable` instead. It is absent when nothing changed or the base cannot be read.
- **`finding.*`** on a refutation come from the finding block whose `id` equals the `REFUTE:`
  header. A prompt with no such block leaves them absent.
- **`file.surroundings`** is the 20 lines either side of `finding.line`, from the working tree.
  It is absent when the path falls outside the repository, the file is over 16 MiB, or the
  line is past the end of the file.
- **Lens instructions.** `instructions-from: lens:` sends the whole embedded lens file, with
  the lens named by `lens.name` when the rule names none. An unknown lens sends the rule's
  own question.

Limits on those facts:

- A repository-relative `instructions-from` path has no resolver, so such a rule sends its own
  question.
- `arbiter eval` is an offline dry run with no repository state, so these git and file facts
  stay absent there.
- Facts that have no filler yet are listed under [Phase 1 facts](#phase-1-facts). A rule that
  reads one of them answers `undecidable`.

`InFlightLedger` and `DecisionLog` persist `artifacts/arbiter/ledger.jsonl`
(`kyber-arbiter.ledger/v1`) and `artifacts/arbiter/decisions.jsonl`
(`kyber-arbiter.decision/v1`) as append-only lines under one lock file. Only the hook
appends; the CLI only reads. The lock is held for the append alone: each line is one write on an
`O_APPEND` descriptor, and a post's pairing is resolved from a lock-free read, then reconciled under
the lock against the lines that landed meanwhile. A fan-out of concurrent hooks therefore queues for
milliseconds per row rather than for one whole-ledger read each; while that read was under the lock,
twenty hooks in the same second exhausted the 500 ms wait budget and lost their rows. An append now
makes three 500 ms attempts, 100 ms apart, before it fails closed. A pre event's
`headers` carry the dispatch's `plan-file`, `task`,
`lens`, `refute` and `technology` values, which the worker guard reads to scope a read-only
dispatch's command allow-list. Prompts and code are logged as digests, never in full.
Each step-1 rule entry records what the model scored, so thresholds can be tuned from the log:
`probabilities` (in the rule's answer order; for `noul`, one value for the first answer),
`confidence`, and `threshold`, the floor or ceiling the score was compared against. A score
below its floor is still recorded, beside the `undecidable` it produced. Entries are null when
the answer could not be read, and `probabilities` is null unless every option has a value.

A worker's return reaches the rules through the ledger. The post event records the report's
`RESULT:` and `STATUS:` lines and the result its `TASK_GATE:` line claims, and only a planner return
may record `ATTESTED:`. It pairs with its dispatch by call id, or by a digest of the target and the
prompt with its headers removed, and a specialist's return takes its `TASK` from that dispatch
because its headers were stripped before it ran. On each `delegate`, `ledger.completed-tasks`
is the tasks of this plan whose report read `RESULT: PASS`, or whose completion digest read
`TASK_GATE: PASS` under `STATUS: PASS` or `STATUS: READY_FOR_REVIEW` (and no `RESULT: FAIL`). Any other
report leaves the task to the model's reading of the stored report. `ledger.in-flight.paths` is the
files of this session's dispatches that have not returned; a dispatch still unreturned four hours after it
started stops holding its files. A refused dispatch holds no files.
A task counts as complete on its worker's own report: no separate reviewer confirms it.

One project ledger serves every run of a repository, and two runs can use the same plan path, task ids
and files. Completed tasks, in-flight files and the stored reports are therefore counted for one run
only. The run is the record `kyber-weave run start` wrote for the directory the dispatch is evaluated
in: a dispatch belongs to it when its pre event was recorded after that record's `StartedAt` and names
the same directory in its `run` field (an event with no `run` field is placed by its time alone). The
start time is the boundary because it is the one fact that exists for every run and changes with each:
a session id can outlive a run, a branch name and a worktree path can be reused, and a plan's digest
changes when the plan is revised inside one run. A dispatch evaluated where no run is recorded is
counted as before, against the whole ledger.

## The run context

A hook is handed a harness payload and nothing else, and the payload's `cwd` is the directory the
harness session started in — not necessarily the worktree the work belongs to. A conductor run starts
in the operator's checkout while `kyber-weave run start` puts the run in a worktree of the same
repository, so a plan, its task file and the git facts live in a different directory from the one the
payload names. Reading paths at each call site is what made those places disagree: seven sites each
parsed the payload and resolved repository paths on their own, and a layout change broke every one.

One service now answers those questions once per hook invocation.

- **`IHookRunContextResolver`** (`KyberWeave.Contracts`) with `HookRunContextResolver`
  (`KyberWeave.Application`) resolves, over the existing seams — `IFileSystem`, `IPathResolver`,
  `IProcessEnvironment`, `IGitRepositoryFacts`, `IPlanFileResolver`, `IRunStateStore` and
  `IPlanRootResolver` — one **`HookRunContext`**:
  - `RepositoryRoot`: the directory configuration, the claim store and the ledger are read under.
  - `CommonDirectory`: git's common directory for that repository, which identifies the repository
    across its worktrees.
  - `ActiveRun`: the live run record that `kyber-weave run start` wrote for the run the chosen worktree belongs to; absent when the context is `Ambiguous`.
  - `Worktree`: the working tree the plan, its task file and the git facts are read from.
  - `PlanFile`, `PlanPath`, `TaskFile`: the dispatch's plan and the task file beside it, when both
    resolve inside the worktree.
  - `Worktrees`: every worktree of this repository, already checked to belong to it.
  - `Source`: which candidate chose `Worktree` (including `Ambiguous`, below), and `Notes`: the precise reason for each candidate
    that was refused and each path that was tried.

- **Resolution order** is fixed and documented, and each candidate must belong to this repository or
  one of its own git worktrees. A candidate that does not is refused with its reason and the next is
  tried; it is never silently trusted.
  1. **The worktree the event names** — an agent worktree, or a path in the dispatch prompt or packet
     that is a worktree of this repository and holds the dispatch's plan.
  2. **The payload cwd**, when it is inside a worktree other than the canonical checkout. The cwd is
     where the session works, so it outranks every run record: with several runs live, a worker in run A
     is judged against run A's worktree, never against the newest run's.
  3. **The command's leading `cd`**: the absolute target of a shell call's leading `cd <path> &&`,
     used only when the cwd is absent or is the canonical checkout. A `cd` that names a different
     worktree than the cwd's own is ignored with a note. `git -C <path>` is never a signal: it
     directs one git step, not the session.
  4. **The single live run**: the record `run start` wrote, when exactly one run is live and its
     worktree is still a worktree of this repository with the run's own branch checked out. A record
     outlives its run, and a worktree can be reused for another branch, so both are checked.
  5. **Ambiguous**: several runs are live and no signal chose one. `Source` is `Ambiguous`, no run is
     active, `Worktree` is the canonical checkout, `Worktrees` still lists every worktree, and a note
     names every live run; the hook host logs it as a guard note. An ambiguous context never relaxes a
     guard: planning-path guards still judge every worktree, the checkout guard still refuses (and now
     names every live run's worktree rather than the first), and a rule fact read without a plan
     file reads the canonical root, where no active plan lives. The review seat recorder refuses to
     save a relative packet path when no run is active, with a log line, so the missing seat is visible.

  A chosen worktree maps to its run in two ways: it is, or is inside, a live run record's worktree
  (the longest wins), or it is a task worktree whose checked-out branch has exactly one live run's
  branch as an ancestor. The ancestry check is the rule `run integrate` uses, asked through
  `ICheckedOutBranchReader.IsAncestor` (`null` when git cannot answer). Run start records only run
  worktrees; task worktrees are made beside them by the harness or the conductor, so containment alone
  cannot find a task worktree's run. A worktree that maps to no run, or to more than one, is ambiguous.

  The repository anchor itself is the adapter's workspace root, else the payload cwd, else the
  process directory, accepted only when git names its common directory. `Worktree` is chosen among
  the validated candidates by the existing `IPlanRootResolver` rule: the anchor when it holds the
  plan, else the worktree that holds it, with the worktree the dispatch names winning over the newest
  plan when several do.

- **Adapters are the only readers of raw harness JSON.** `HarnessHookEventReader.Read` turns one
  payload into a typed `HookEvent`: cwd, agent identity and type, tool name and arguments, session and
  call ids, and the dispatch prompt when the event carries one. The plugin shim's envelope
  (`PluginEnvelope`) and the conductor guard's Copilot payload are read by the same kind of adapter.
  Guards, rules and the hook host consume the typed event and the run context; none of them parses
  `cwd`, `agent_id` or `tool_input` again.

- **Missing input never blocks on its own.** A plan, task file, run record or receipt that is absent or
  unreadable is an input the Arbiter could not read, not a finding: the guard or rule *escalates* (or
  warns, where the harness has no escalation channel) with the precise reason and the path it tried,
  and the dispatch continues. Only a positive finding — a machine fact or a confident model answer
  that names a violation — blocks. A project config file that is there but does not load is such a
  fact: it denies a task dispatch
  ([ADR 0072](../adr/0072-the-arbiter-blocks-only-on-machine-facts-and-confident-model-answers.md),
  decision 3). Security checks stay fail-closed: a path that escapes the
  repository or its worktrees, a plan outside them, and a credential failure are still refusals.
  Each guard and rule applies the same policy, and the prompt guard's "no prompt" refusal is one of
  them: a missing task file warns instead of stopping the dispatch.

- **Advisory rules are marked in the rule data.** A rule is **advisory** when every answer it can give
  maps to the trigger family's proceed effect — `allow`, `keep`, `spawn` or `applies` — so no answer can
  gate. `ArbiterRuleAdvisory.IsAdvisory` computes it from the rule's own effects, and `arbiter rules`
  lists it in its `Gates` column. `KW-ARB-OWNER-002` is advisory by construction; `KW-ARB-MODE-002` is
  advisory as it ships, because every answer allows and only a host's `effects` override makes
  `no-failing-run` escalate. Marking changes no rule's effect: an advisory rule is still evaluated,
  logged and recorded.

### The autonomous plan-approval nudge

An autonomous conductor run is told to call the finalize tool right after the architect returns
`STATUS: PLAN_READY`, and a model sometimes asks the user "Approve and execute the plan?" instead
(Copilot CLI runs 7 and 14). Prompt text alone did not fix it, so the hook adds a deterministic nudge.

- **Trigger and condition.** The hook records the return of a planner dispatch (trigger
  `delegate.planner.returned`, target `architect`) whose return carries `STATUS: PLAN_READY`, and the
  run's recorded autonomy is `autonomous`.
- **The note.** It is attached to that return, word for word: "AUTONOMOUS RUN: the plan is ready. Call
  docs_finalize_approved_plan_and_write_task_file now with the approval 'AUTONOMOUS_APPROVAL:
  plan-approve-execute (autonomous: recommendation accepted)'. Do not ask the user to approve; then
  dispatch the ready tasks." The quoted approval is the finalize tool's `approval` argument; the tool's `approvalMode` is `autonomous`.
- **Autonomy source.** `kyber-weave run start` records the autonomy it resolved (the `--autonomy` value,
  else the repository's `AGENTS.md` Config Reg value, else the configured `autonomy:`) as an `Autonomy`
  field in the run record under `~/.kyber-weave/runs`. When none of the three is set, nothing is recorded.
  The hook reads it as `HookRunContext.ActiveRun.Autonomy`. A record written before the field existed, or
  a run with no record, reads as unknown, and unknown never nudges. The hook never infers autonomy from
  prompt text.
- **Delivery.** The note travels the existing post-return annotation paths: the `PostAnnotation` outcome
  that Claude renders as `additionalContext` and Copilot as a post annotation, and, for a Copilot
  background return, the pending note `TakePendingNotes` hands over on the conductor's next dispatch. A
  harness that cannot deliver a post note (Antigravity) gets none.
- **Once per plan revision.** A return is nudged once. When the ledger already holds a `PLAN_READY`
  planner return paired with the same dispatch, a second recording of it adds no note. A re-dispatched
  planner is a new dispatch and is nudged again.
- **Never blocks.** The note is advisory and never turns an allow into a block. A return the rules
  already escalated or blocked keeps its own text. A failure to build the note is logged and ignored
  (the missing-input policy above).

## The rules

Thirty-six rules ship with permanent `KW-ARB-*` ids, in three role files — the `conductor` file
holds 21, `architect` 2 and `reviewer` 13 — and a host may replace any of them from a role or
technology folder. A rule is tuned by id through `enabled`, thresholds, `shadow` where the rule
supports it, and per-answer `effects`. Host rules use the same shape under non-`KW-ARB-` ids and
may not use an effect that only a shipped rule may use. A rule that came from a technology folder
judges only an event whose task is in that technology or in a technology that builds on it; role
folder rules and `arbiter.rules` judge every event. Where the files are and in what order
they load is [Where the rules come from](#where-the-rules-come-from), and the decision is
[ADR 0087](../adr/0087-arbiter-rules-live-in-role-and-technology-folders.md).

| Rule | Trigger | Step | Question |
|---|---|---|---|
Each conductor rule below that reads prose has a step 0 that answers only proceeding answers and
machine facts, then one step-1 `choice` question at a confidence floor of 0.8. The table names, for
each, what stays at step 0 and which answer only the model can give.

| Rule | Trigger | Step | Question |
|---|---|---|---|
| `KW-ARB-PLAN-001` | `delegate` | 0, then 1 (`choice`, ≥ 0.8) | Does this dispatch name the plan or specification file its work comes from? Step 0: `has-tasks` when the named plan was read with tasks. Model only: `no-plan` (escalates). |
| `KW-ARB-SCOPE-001` | `delegate` | 0, then 1 (`choice`, ≥ 0.8), asked only when PLAN-001 is `has-tasks` | Is the work one of the plan's tasks? Step 0: the file-scope answers, all allow. Model only: `not-in-plan` (escalates). The model is told the target's capability profile and counts a documentation closeout or impact review sent to a documentation-profile target as `in-plan`. |
| `KW-ARB-SCOPE-002` | `delegate` | 0, then 1 (`choice`, ≥ 0.8) | Does the delegation ask for work the task does not describe? Step 0: `no-task` when no plan task was found (not asked). |
| `KW-ARB-READY-001` | `delegate` | 0, then 1 (`choice`, ≥ 0.8) | Has every task this one depends on finished? Step 0: `no-task`, `overlaps-in-flight` (escalates; another task's unreturned dispatch holds files this task also names — an earlier *served* evaluation of this same plan task never counts, because a served decision is advisory and the caller may not have dispatched, so a retry is not blocked by its own previous evaluation), `ready`, `returns-unobservable`, `returns-unread` (no stored reports can be found for a loosely named plan, so it is not asked). Model only: `waiting` (escalates), reading `ledger.task-returns`. |
| `KW-ARB-OWNER-001` | `delegate` | 0, then 1 (`choice`, ≥ 0.8) | Does the task name the target as its specialist? Step 0: `no-task`, `owner`, `no-mapping`. Model only: `not-owner` (escalates). |
| `KW-ARB-OWNER-002` | `delegate` | 1 (`choice`, ≥ 0.8) | Which roster specialist owns this task? Shipped disabled (a host sets `enabled: true` to log the pick); every answer allows: a plan task names capabilities, and the conductor chooses the agent ([ADR 0080](../adr/0080-plan-tasks-name-capabilities-and-the-conductor-chooses-the-agent.md)). |
| `KW-ARB-MODE-002` | `delegate.returned` | 0 | In test-first mode, did the worker's task gate fail on its new tests before it passed? Machine fact `gate.report.failing-run-first`: in the folder of the report the `TASK_GATE:` line claims as a pass, an accepted `--red` report (a gate summary starting `RED accepted`) written earlier. Step 0: `no-task`, `not-required` (standard mode, a task whose files are all test files — the machine fact `plan.task.files-all-tests` — a documentation target, or a `Not applicable` contract row), `failing-run-first`, `no-failing-run`. Every answer allows and is logged, `no-failing-run` included: a worker cannot make a failing run after implementing, so the answer is monitored rather than a stop (a host may override it to `escalate`). A claim or report that cannot be read leaves the fact absent: undecidable. A return whose harness stripped its routing headers names no plan task and answers `no-task`, as every return-side plan rule does there. It replaced `KW-ARB-MODE-001`, retired with the RED/GREEN task split ([ADR 0076](../adr/0076-test-first-is-one-worker-per-task.md)). The tests-only clause replaced naming the retired testing agent: a task whose files are all test files answers `not-required`, and one whose task names no file list is judged on the failing-run fact like any other target. |
| `KW-ARB-ROSTER-001` | `delegate`, `investigate` | 0 | Is the target in the caller's `delegates-to`? Machine facts: the embedded catalog and the host's `worker-roster`. The list read is the catalog's, translated to the run's roster: under `tiered`, a name the removal map replaces is read as the agent it names — a technology developer as a developer tier — and the developer ladder is complete, so the tiers are dispatchable even when the catalog is older than the deployed Squad; under `technology` the list is read as written. A refusal of a technology developer carries the tier the task's rating gives. Only a caller the catalog names with a `delegates-to` list is judged: an unidentified caller, a helper agent outside the Squad, and an agent that delegates to no one answer `no-roster`, which allows. |
| `KW-ARB-RUN-001` | `delegate`, `delegate.planner`, `investigate` | 0 | Has a run been started before an orchestrator hands a specialist that writes files any work? Machine facts: the catalog (the caller's `delegates-to` lists the target, whose profile is `worker`, `documentation`, `architect`, `architect-copilot`, `architect-devin`, `product-planning`, `product-planning-devin`, `root-fixer` or `root-fixer-copilot`: the planners included, because their plans belong on the run branch), and `run.started`, a run record under `~/.kyber-weave/runs/` for this repository whose worktree still has its branch checked out. `not-started` escalates; unreadable evidence leaves the fact absent and allows. See the [runbook](runbook.md#reading-a-run-start-refusal). |
| `KW-ARB-PLANREAD-001` | `delegate` | 0, then 1 (`choice`, ≥ 0.8) | Does the dispatch tell the worker to open a plan, specification or todo file? Step 0: `closeout`, `no-plan`. Model only: `names-plan` (escalates); `mentions-only` allows. |
| `KW-ARB-DIFF-001` | `delegate.returned` | 0, then 1 (`choice`, ≥ 0.8) | Are all changed files part of the task's work? It reads `git.changed-paths.attributed`: the paths changed since dispatch, less the task files of writer dispatches in flight in the same working tree during this one (`ledger.concurrent.paths`), because parallel workers share a run worktree. Step 0: `unattributed` (allows: a sibling declared no files and a path outside this task remains, or the return is not in the ledger), `out-of-scope` (escalates), `no-task`, `no-task-files`, `inside-task`. Model only: `outside-task` (escalates). |
| `KW-ARB-GATE-REPORT-001` | `delegate.returned` | 0, then 1 (`choice`, ≥ 0.8) | Does the report say the worker ran the task gate? Step 0: `verified`, `disagrees` (escalates, machine), `no-report`, `no-gates-declared` (no gate applies to the task: the host lists none for the returning agent, or every gate it resolves has an `include` that selects none of the task's files, as for a docs-only task; allows). Model only: `missing` (escalates). |
| `KW-ARB-PLANNER-001` | `delegate.planner` | 0, then 1 (`choice`, ≥ 0.8) | Does the dispatch ask the planner for planning work? Step 0: `recognised` for an exact marker and an in-directory or absent `PLAN_FILE`. Model only: `malformed` (escalates). Where the planner writes is checked by PLANNER-DIFF-001. |
| `KW-ARB-PLANNER-DIFF-001` | `delegate.planner.returned` | 0 | Did the planner write only plan, spec, and todo directories? Machine fact: git, read as `git.changed-paths.attributed`, the paths changed since dispatch less the task files of writer dispatches in flight in the same working tree during this one. When such a sibling declared no files and a remaining path lies outside the planning directories, the fact stays absent and the answer is `unattributed`, which allows. |
| `KW-ARB-READONLY-001` | `investigate.returned` | 0 | Did the read-only dispatch leave the tree unchanged? It reads `git.changed-paths.attributed`, as `KW-ARB-DIFF-001` does: files that belong to writer dispatches in flight in the same working tree are set aside, and a remaining change that cannot be attributed (a sibling declared no files) answers `unattributed`, which allows. A target the catalog classes as `implementation` or `planner` answers `not-read-only` and is allowed, except the `RUN-START: true` dispatch. |
| `KW-ARB-LENS-001` | `lens.spawn` | 0, then 1 (`noul`, skip below P 0.1) | Does the lens apply to this change? Asked by `review seats`. |
| `KW-ARB-QUOTE-001` | `lens.returned` | 0 | Is each finding's excerpt present at its `file:line`? |
| `KW-ARB-PREEX-001` | `lens.returned` | 0 | Is the excerpt inside a changed hunk? It reads `finding.changed-lines`. |
| `KW-ARB-CLAIM-001` | `refute.spawn` | 1 (`choice`, ≥ 0.9) | Do the quoted code and surroundings support the claim? Asked by `review verdict`. |
| `KW-ARB-GATE-CORROBORATED-001` | `refute.spawn` | 0 | Does a failed gate already corroborate the finding? |
| `KW-ARB-GATE-001` | `gate.select` | 0 | Does any changed path match the gate's `applies-when.paths`? |
| `KW-ARB-LENS-002` | `lens.spawn` | 0 | Is this lens one that has nothing to judge in a change with no code in it? See [hunk-level lens skipping](../code-review/architecture.md#hunk-level-lens-skipping-kw-arb-lens-002). |
| `KW-ARB-DIFFICULTY-001` | `delegate.model` | 1 (`choice`, ≥ 0.8) | How hard is this task: `easy`, `standard` or `hard`? Governed by `model-targeting.mode`; see [model targeting](#model-targeting-phase-2). |
| `KW-ARB-LADDER-001` | `delegate.model` | 0 | Did the previous attempt fail below the top of the ladder? Governed by `model-targeting.mode`; see [model targeting](#model-targeting-phase-2). |
| `KW-ARB-NITPICK-001` | `lens.returned` | 0, then 1 | Is a lens finding a nitpick or a substantive defect? Shadow. See [phase 3 facts](#phase-3-facts-review-shortcuts-stores-and-comments). |
| `KW-ARB-NITPICK-002` | `refute.spawn` | 0 | Did the nitpick filter drop this finding? Shadow. |
| `KW-ARB-DUP-001` | `refute.spawn` | 1 | Does an earlier finding of this review name the same defect at the same place? Shadow. |
| `KW-ARB-TRIAGE-001` | `triage.shortcut` | 1 | Is this defect a trivial single-site fix that needs no architect? Shadow. |
| `KW-ARB-INTAKE-001` | `intake.shortcut` | 1 | Does this request call for a written plan or a written specification? Shadow. |
| `KW-ARB-DOCIMPACT-001` | `docs-impact.shortcut` | 0, then 1 | Does this change need no documentation change? Shadow. |
| `KW-ARB-FAILURE-001` | `delegate.failure` | 0, then 1 | Is the current rework failure the same failure as the previous attempt of its cluster? Shadow. |
| `KW-ARB-TRIM-001` | `sections.select` | 1 | Does this section of a document bear on the task? Shadow. |
| `KW-ARB-COMMENT-001` | `comment.triage` | 1 | Is this bot review comment a real defect, a nitpick, or already fixed? Shadow. |
| `KW-ARB-SEVERITY-001` | `review.verdict` | 1 (`choice`, ≥ 0.8) | Does a finding's stated severity match its stated impact: `too-high`, `about-right` or `too-low`? Advisory only; the verdict keeps the seat's severity. |
| `KW-ARB-OVERRIDE-001` | `review.verdict` | 1 (`choice`, ≥ 0.85) | Does a finding that cites no host severity override belong to the class a `REVIEW.md` severity-override row describes? Asked once per applicable row; a confident `belongs` grades the finding at that row's severity. |
| `KW-ARB-CHECKOUT-001` | `delegate.returned`, `delegate.planner.returned`, `investigate.returned` | 0 | Did the dispatch leave files in the repository's canonical checkout while its run works in its own worktree? Machine fact: `checkout.stray-paths`, git's diff of the canonical checkout against a snapshot `HookGitFacts` takes at dispatch, only for a target that writes files while a live run works in a separate worktree. No snapshot leaves the fact absent, which allows. The step-0 evidence lists the paths. See the [runbook](runbook.md#reading-a-canonical-checkout-refusal). |

**The plan-read ban is enforced at dispatch (`KW-ARB-PLANREAD-001`).** Workers treat their dispatch
packet as their whole context and do not open plan or specification files, and until this rule the
only enforcement was a Read guard — advisory wherever a harness's hooks are. On a `delegate` trigger
the rule removes the routing header block, the run-mode lines beside it (`development-mode:`, `autonomy:`) and the product's own packet command (`kyber-weave docs packet …`, and the older `docs tasks` form that took a task id), then asks whether what remains names a path under
`config.planning-dirs`. The detector reads prose, so a named path goes to the model, which escalates
only when it is confident the worker is told to open the file; a dispatch that mentions its plan to say
which task it serves allows. The header is removed first because that
block names the plan by design, so a rule reading the raw prompt would fire on every dispatch. A
documentation-profile target answers `closeout` and is allowed, because a `docs-dev` dispatch that
names the plan while archiving it is the correct behaviour. The rule shares one detector with the
authoring-time prompt check (`KW-DOC-TASKS-005`), so the two cannot drift apart, and it may not fire
where dispatch hooks are unconfirmed: a harness with no hook runs no rule, and a decision claiming
otherwise would report a check that never executed ([ADR 0053](../adr/0053-kyber-arbiter-three-step-decision-gates.md),
decision 23).

**A claimed gate result is checked against the report it names (`KW-ARB-GATE-REPORT-001`).** A worker
ends its task with a `TASK_GATE:` line naming the report its gate run wrote, and until this rule
nothing read that path at task end: the fact existed and only the review council consumed it. On a
`delegate.returned` trigger the rule reads the named report — an absolute path from a worktree
worker, or one resolved against the event's working directory — and answers three ways. `verified`
means the claim was `PASS` and the report corroborates it: at least one gate passed and no blocking gate failed
([an advisory gate](../code-review/architecture.md#advisory-task-gates) never contradicts a pass).
`disagrees` means the report contradicts the claim, and it includes a claim no report can back — any
status other than `PASS`, except a `NONE_APPLICABLE` over a run in which no gate passed and no blocking gate failed (every gate skipped, or advisory and failing), and a `PASS` over a run whose every gate was not applicable, because a
skipped gate is evidence neither way (`KW-REVIEW-026`). `missing` means the claim names no readable
report, or the return carries no claim at all. A task owes no gate, and the rule answers `no-gates-declared`, when no resolved gate applies to it: it has no gate with no `include` and none whose `include` matches a file of the task. A task whose files are not known keeps the declared answer. `verified` allows and `disagrees` escalates: the report
contradicting the claim is a machine fact. `missing` is the parser failing to read a line, so step 0
leaves it undecidable and the model reads the report tail and the raw `TASK_GATE:` line; only a
confident "the report never mentions the gate" escalates, and a return with no text allows
(`no-report`). A report path with a space is tried whole as well as split. The comparison spans
two facts — the claim and the report — which the closed step-0 predicate set cannot express, so
`GateReportFacts` makes it and the rule reads a single boolean. Where a harness cannot observe returns
the post-dispatch hook never fires and the rule cannot run; the end-of-run gates catch that case
instead, and no decision claims otherwise.

**Changed paths are committed plus dirty, and an empty set is not Markdown-only.** `review.changed-paths`
is the review base against the working tree — the committed diff plus the dirty tree, computed by
`GitFacts.GetChangedPathsSinceBase` — not the dirty list alone. Per-task commits are the normal case
in a Squad run, and a dirty-only basis made a committed change invisible, so `KW-ARB-LENS-001` saw an
empty set, treated it as "no code to judge", and skipped `correctness` and `test-adequacy` exactly
when the run started committing each task. The rule now skips those two lenses only when the set is
non-empty **and** positively Markdown-only, so a tree the Arbiter cannot read is judged rather than
skipped (ADR 0053, decision 9). `KW-ARB-PLANNER-DIFF-001` evaluates `git.changed-paths.attributed` on `delegate.planner.returned` — the `git.changed-paths.since-dispatch` fact, computed by `HookGitFacts` against the pre-dispatch snapshot via `GitFacts.GetChangedPathsSinceSnapshot` and left absent when git cannot observe the repository, less the files of sibling writer dispatches in flight — so an empty planner diff allows and out-of-scope writes escalate. Unobservable git state leaves the fact absent, which is undecidable and allows (ADR 0072).

Two answers are return-dependent: on a harness whose adapter declares returns unobservable
(today only Antigravity), `READY-001`'s completion check answers
`returns-unobservable`, which allows and is logged, and `MODE-002` never runs. The in-flight overlap check finds nothing
there, because a dispatch that never reports back would otherwise hold its files for the
whole session.

Diagnostics are permanent too: `KW-ARB-CONFIG-001`…`-022` and `KW-ARB-INSTALL-001`
for configuration and scope validation (`-012` to `-015` cover model targeting, the store
limits, the bot logins and the savings-only keys, and `-017` to `-022` cover a role or
technology rule file), `KW-ARB-MODEL-001` for a missing or stale
model targets file, `KW-ARB-KEY-001` for a missing key,
`KW-ARB-LOG-001` for an un-ignored log directory,
`KW-ARB-BIN-001` for a missing binary, `KW-ARB-GUARD-001` for undeclared planning indexes,
`KW-ARB-PARSE-001`…`-005` for plan parsing and reading, `KW-ARB-AUDIT-001`…`-004` for the ledger audit,
and `KW-ARB-HOOK-001` for a hook or evaluator error, which allows and is logged, except that a project
config file that does not load denies a task dispatch.
`KW-ARB-CONFIG-016` warns when the provider timeout in force cannot fit the rendered hook timeout. See the
[rule reference](../ci-pipelines/rule-reference.md).

**Hook guards sit beside the read guard, outside the rules.** `ReadGuard` (the worker plan-read guard) and
`ConductorGuard` are stateless checks that run in a harness hook and write no ledger event. On Claude,
`ArchitectShellGuard` (`KW-ARB-SHELL-001`) joins them: it denies an architect `Bash` or `PowerShell` call
outside the command set `architect.md` documents, before the call runs. It is not a shipped rule, because
every dispatch decision becomes a ledger event, and a shell call has no
claim key, so a global and a project hook could both record one call. Hosts cannot tune or disable a guard by id; the only off switch is `arbiter.enabled: false`, which turns the whole
Arbiter off, and with it the guard. Each `ArchitectShellGuard` decision writes a hook-log line rather than a ledger event. The rule-engine count above is unchanged. See the [runbook](runbook.md#the-architect-shell-guard) and
[ADR 0071](../adr/0071-the-arbiter-enforces-the-architect-shell-allowlist-on-claude.md).

`WorkerGuard` (`kyber-weave-arbiter worker-guard`) is the hook guard on a Squad subagent's own tool calls. It
runs on every Copilot CLI, Claude and Factory tool call from the user-level hook file or settings block, and
it acts only on a call from inside a Squad subagent. Claude and Copilot report the subagent's id and type in
the call's own payload. Factory reports neither, so the guard keeps a small session ledger under
`~/.kyber-weave/arbiter/sessions/`: the root's `Task` pre event records the type in flight, the child's
`SessionStart` records the child-to-parent link through `calling_session_id`, and the dispatch's `PostToolUse`
text, which names both ids, resolves an ambiguous child and corrects an earlier guess. The child's entry is
deleted at `SessionEnd`. A child whose type is still unresolved after three seconds is judged by the rules
that hold for every profile (`KW-ARB-SECRET-001` and `KW-ARB-CHECKOUT-001`); the profile-specific rules are
skipped and one log line records it. It denies a write into the canonical checkout while a live run works in its own worktree
(`KW-ARB-CHECKOUT-001`, the same id as the return rule), and a shell command that would run there for the same
reason: the call's working directory is inside the canonical checkout, or one of its `cd`, `pushd` or `git -C`
steps moves into it, wherever in the command that step sits. A call's working directory inside the canonical
checkout does not count when no step of the command runs there: a `cd` or `pushd` into a directory moves the
shell before every later step, and a `git` step that names its own directory with `-C` runs there, so the guard
judges those directories instead. The walk follows the shell: a `cd` inside `( … )` ends at the closing `)`, so
a later step still runs in the outer directory; a pipeline stage starts in the directory the pipeline did, so a
`cd` in an earlier stage does not carry; and a step after `||` may run in the directory the previous step
started in, because the left side may have failed. A `cd` or `pushd` it cannot place (a bare `pushd`, `cd -`, or
a variable such as `$WT`) and any other step do run in the working directory, so it is judged on that. It denies
every call of a developer or `docs-dev` dispatch whose current turn is past `arbiter.dispatch-budget`
(`KW-ARB-BUDGET-001`), and denies once the call after a process-starting call that ran past
`dispatch-budget.call-minutes`, measured as the gap between the dispatch's consecutive calls; a file read is
never judged, because only a call that started a process, or waited on one, can hang. It also denies a call that
would put a secret into the transcript, which goes to the model provider (`KW-ARB-SECRET-001`): the rule applies to
every capability profile, reads no file and starts no process, and decides from the call's own command text or from
the path the harness's `view` or `Read` tool names. It refuses a command that reads a secret file (a name fragment
decides only when the file has no extension or a configuration or data extension, so a source file such as
`TokenService.cs` is not refused for its name), one that prints a
secret from a store (`dotnet user-secrets list`, `docker inspect` without a non-environment `--format`, `env` and
`printenv` with nothing to print or with a secret-named argument, a secret-named variable echoed or printed, `env:`
listings, the keychain and cloud token lookups, `kubectl get secret … -o yaml|json|jsonpath`, `/proc/*/environ`,
and a Python or Node one-liner over `os.environ` or `process.env`), and one that carries a literal secret
(`NAME=value` or `-e`/`--env` `NAME=value`, `Password=`/`Pwd=` in a connection string, `sqlcmd -P`, `mysql -p`,
`curl -u`, `Authorization: Bearer`). A value passed by reference (`"$VAR"`) is allowed, because it never enters the
transcript. The whole command text is matched, quotes and nested `bash -c`, `sh -c` and `pwsh -Command` strings
included, so wrapping a command in a shell escapes nothing, and a command the rule cannot read is refused: this rule
fails closed, unlike the others. It reads the run records, the checkout's git files and
one append-only counter file per subagent under `~/.kyber-weave/arbiter/budgets/`, starts no process, calls no
model, and allows anything it cannot read on the write, command and budget paths. A read through a grep tool carries
no command, so the checkout rule never judges it; a read through a `view` or `Read` tool is judged only by the secret
rule. A write a command makes to a file it does not name is left to the return rule below.

The rule reads `grep` and `rg` options and script paths precisely, and only ever refuses the same or more: the first
free word of a grep is its pattern, never a file. Short bundles (`-nA3`, `-nA`) are read letter by letter, and the
last value-taking letter (`e f A B C m d D g t T M j`) takes the rest of the bundle or the next word; long options
with a value (`--regexp`, `--file`, `--after-context`, `--context`, `--max-count`, `--glob`, `--include`, `--exclude`,
`--type`, and each with `=`) take it too, so `grep -A 3 token f` and `rg -g '*.yml' token` read `token` as a pattern.
`-e` or `--regexp` supplies the pattern, so the first free word is then a file. Every option value that names a file
is judged as a file: `-f`, `--file`, `--exclude-from`, `--include-from`, `--ignore-file`. A quoted span is one
pattern word, so a quoted multi-word pattern is a pattern. A heredoc body is judged as a script, not as shell steps,
only when the program that opens it is a known script interpreter (`python`, `python3`, `pythonN.N`, `py`, `node`,
`ruby`, `perl`); any other program (`bash`, `sh`, `ssh`, `cat`, an unknown one) keeps its body lines as shell steps. In
a script, `open(...)` and `Path(...)` fail closed: every quoted literal in the argument is judged, and so is every
quoted value assigned to an identifier in it anywhere in the command; only a lone identifier with no assignment,
whose own name was what matched, is not a path. Nested `bash -c`, `sh -c` and `eval` text is matched as before.

A command from a `platform-reader` dispatch (the `platform-researcher` agent) is seen. The guard raises
`worker.command` with the command's text, its *form* — the program and leading words, with a leading
`sudo` or `env` and every option and its value removed, so `az vm list -o table` and `az vm list` are one
form — a fact saying whether it is one command at all, the form's *head* (its words before the first
option), and every word the command names, and evaluates step 0 over the `worker.command` rules the
technology folders declare. The head is where a technology's rule refuses a mutating verb, and that
refusal wins over a read pattern that also matches: `az group delete list` ends in `list` but its head
holds `delete`, so it is refused. The words are what a rule reads to
find the tool however it was reached: a quoted program, an absolute path such as `/usr/bin/az`, a wrapper
such as `timeout 10 az …`, a subshell, or a second command on the same line all still name it, so the
technology's list refuses them. A redirect, a pipeline or a compound command is not one command, so it has
no form a listed read may match and its whole text is the form: that is how `az vm list > resources.txt`
is refused. A technology folder that declares no such rule refuses nothing. The tool-call event names no
dispatch technology, so the guard reads the ledger for the unreturned dispatch of the calling agent in
the same session and takes the `technology` header that dispatch recorded. It then applies only that
technology's `worker.command` rules and those of every technology it builds on. A dispatch that names
no technology, names one the host does not
declare, has already returned, or cannot be told apart from a parallel dispatch of the same agent
falls back to every declared technology's list, so a refusal is never lost; that is the fail-closed
reading for a read-only agent.
A judged command whose event
names no working directory is refused too, because the technology's list lives under that directory and
cannot be read; the missing directory is itself a machine fact. Factory's guard reads the same list, using
the parent session id its ledger recorded to find the dispatch's `technology` header. Where no worker guard
runs, nothing is refused: on every other harness the same verbs are stated in the technology's `rules.md`,
which reaches the prompt's `<technology-rules>` part, and are an instruction only. See Requirement 8.6 and the
[runbook](runbook.md#reading-a-canonical-checkout-refusal).

## Where the rules come from

`ArbiterConfigLoader` assembles one rule set for a configuration read, from four sources in a
fixed order. This is [ADR 0087](../adr/0087-arbiter-rules-live-in-role-and-technology-folders.md).

1. **The shipped role files.** `conductor`, `architect` and `reviewer`, embedded in the binary and
   copied to `products/kyber-squad/standards/<role>/<role>.arbiter-rules.yml`. The split is by
   role: 21, 2 and 13 rules, unchanged from the single file they replaced.
2. **The host's role folders.** `<docs-root>/standards/<role>/<role>.arbiter-rules.yml` for the
   same three roles. A folder rule with a shipped id replaces that rule whole, keeping its
   position in the set. A folder may also add rules of its own, under ids without the `KW-ARB-`
   prefix. `arbiter.rules` is the shorter route to tune a rule in place, because a folder
   declaration must restate the rule in full.
3. **The technology folders.** The file of every technology in `ontology.technologies`, and of
   each technology's `builds-on` ancestors from its `<name>.standards.md` frontmatter, root parent
   first so a child wins on a shared id. Each rule keeps the name of the folder it came from, so the
   evaluator applies it only to an event whose task is in that technology or in a technology that
   builds on it. An id that a role folder or another technology folder already loaded stays in force
   for the other technologies: the scoped declaration shadows it only where its technology matches,
   and a child's declaration shadows its parent's for the child. The technology templates that ship
   rules are `azure` and
   `aws`, one allow-list rule each; every other shipped technology file is empty.
4. **The host's `arbiter.rules`.** Applied last, over everything above, so it wins over a folder.

```mermaid
flowchart LR
    A["1. Shipped role files<br/>conductor 21, architect 2, reviewer 13<br/>embedded in the binary"]
    B["2. Host role folders<br/>&lt;docs-root&gt;/standards/&lt;role&gt;/<br/>&lt;role&gt;.arbiter-rules.yml"]
    C["3. Technology folders<br/>the task's technology,<br/>then its builds-on ancestors<br/>root parent first"]
    D["4. Host arbiter.rules<br/>and model-targeting.mode"]
    E["One rule set for the event"]
    A --> B --> C --> D --> E
    B -.->|"same id: replaces the rule whole"| A
    C -.->|"scoped: judges only an event<br/>whose task is that technology<br/>or builds on it"| D
```

A folder file is YAML with no frontmatter and may hold `rules` and `test-file-patterns`; a rule
keeps the shape it had in the shipped file. A file that cannot be read,
does not parse, or names a trigger the Arbiter does not know is reported by
`kyber-weave arbiter validate` as `KW-ARB-CONFIG-017` naming the file and the rule, and the
shipped rules for that folder stay in force. A rule that reads a fact its trigger does not
supply is `KW-ARB-CONFIG-002`, and a folder entry with a reserved id, a rule-level `for-each` or
an effect only a shipped rule may use is `-005` or `-015`; each is an error and skips the file
too, so the shipped rules for that folder still stay in force. `-018` reports a `builds-on`
parent with no standard, `-019` a `builds-on` cycle, `-020` (informational) a folder declaring
one of the 36 shipped ids, `-021` one file declaring an id twice, and `-022` a key the file shape
does not have. The shipped rules for the technology folders are not embedded, so a broken
technology file adds nothing rather than restoring a shipped set.

**No rule is locked.** A folder declaration, `arbiter.rules`, `shadow` on a rule that supports it,
and `model-targeting.mode` for the two model rules are each honoured, so a host can turn any rule
down to log only — the six that guard the tree and the run order included. A rule that is off
widens nothing: an answer the Arbiter cannot reach allows and is logged. The templates keep the
six guard rules enabled as they ship.

**A technology's rules judge only that technology's tasks.** Every declared technology's rule file
is loaded, because one configuration read has no task in hand, but each rule keeps the folder it came
from and `ArbiterRuleScopes` applies it only when the event's task names that technology or a
technology that builds on it. A scoped rule shadows an earlier rule of the same id only while its
technology matches, so a technology folder's override never removes a global rule for the other
technologies. The task's own `Technology:` label is used when its plan was read, and
the `TECHNOLOGY` header of a task-less dispatch otherwise. An event that names neither — a
`bug-crusher` fix with no task, the conductor's own action — is judged by role folder rules and
`arbiter.rules` alone. The worker guard applies the same scope to a read-only dispatch's command
allow-list: it reads the dispatch's `technology` header from the ledger's pre event for the calling
agent in the same session. A dispatch that names none, has returned, or cannot be told apart from a
parallel dispatch of the same agent falls back to every declared technology's list, so the fail-closed
reading holds for `platform-researcher`.

One limit holds today and is recorded rather than claimed away: **only the `conductor`, `architect`
and `reviewer` role folders are read** — `ArbiterConfigLoader` holds that list and `ontology.roles`
does not feed it, so a `devops` role file has no effect. A host that installs a role folder verbatim
also sees one informational `KW-ARB-CONFIG-020` per rule in it, because the copied template declares
every shipped id.

## Secondary triggers, families and effects

Every trigger belongs to one family. `ArbiterTriggerFamilies` fixes the effects the family's
rules may use, the effect an `undecidable` answer maps to, and how the answers combine. A host
cannot change any of it.

| Family | Triggers | Effects its rules may use | `undecidable` maps to | Combines to |
|---|---|---|---|---|
| Conductor | `delegate`, `delegate.returned`, `delegate.planner`, `delegate.planner.returned` | `allow`, `escalate` | `allow` | `escalate` when any rule escalates |
| Investigate | `investigate`, `investigate.returned` | `allow`, `escalate` | `allow` | `escalate` when any rule escalates |
| LensSpawn | `lens.spawn` | `allow`, `skip` | `allow` | `skip` when any rule skips |
| RefuteSpawn | `refute.spawn` | `allow`, `verify`, `drop`, `duplicate` | `allow` | `verify`, else `drop`, else `duplicate`, else `allow` |
| LensReturned | `lens.returned` | `allow`, `annotate`, `drop` | `allow` | `annotate` when any rule annotates (a `drop` on the same finding is then suppressed and logged), else `drop`, else `allow` |
| Gate | `gate.select` | `applies`, `not-applicable` | `applies` | `applies` when any rule applies |
| ModelTarget | `delegate.model` | `keep`, `retarget` | `keep` | `retarget` when any rule retargets, else `keep` |
| Shortcut | `intake.shortcut`, `triage.shortcut`, `docs-impact.shortcut` | `spawn`, `answer` | `spawn` | `answer` only when every rule answers `answer`, else `spawn` |
| FailureCluster | `delegate.failure` | `allow`, `same-failure` | `allow` | `same-failure` when any rule answers it, else `allow` |
| Advice | `sections.select`, `comment.triage` | `keep`, `advise` | `keep` | `advise` only when every rule advises, else `keep` |
| WorkerCommand | `worker.command` | `allow`, `escalate` | `allow` | `escalate` when any rule escalates |

`worker.command` is the one trigger no dispatch raises: the worker guard raises it on a read-only dispatch's
own command call, as described above, and its `escalate` is the refusal. The other triggers all arrive on a
dispatch or a return.

The catalogue also accepts the family names `model.target`, `shortcut`, `failure.cluster` and
`advice` as trigger names. Phase 1 emits none of them.

Phase 1 catalogued the seven new triggers and their facts. Since phase 2, `SecondaryTriggers.For`
derives `delegate.model` from every `delegate` event whose target is an implementation-class agent.
Phase 3 adds four more derivations from the same event: `delegate.failure` for an implementation
dispatch carrying a `FAILURE-CLUSTER:` marker, `triage.shortcut` for a `bug-crusher` investigate of
`bug-crusher-investigator`, `intake.shortcut` for a planner dispatch carrying the `INTAKE:` marker,
and `docs-impact.shortcut` for a `docs-dev` dispatch carrying the `DOCS-IMPACT: true` line. The two
remaining phase 3 triggers have no dispatch: `sections.select` comes from the section tool and
`comment.triage` from the comment tool. Every trigger can be dry-run offline with `arbiter eval --trigger <t>`.

A non-allow outcome on a red-flag family is what ends the step-1 call early. The
short-circuit signal is unchanged: `escalate`, `skip` and `verify` only. The new effects never
short-circuit, because each removes or changes work and must come from the rule that produced it.

**Secondary triggers.** A secondary trigger is derived from the primary trigger of the same event,
never classified from its own payload. The evaluator takes the derivation as
`SecondaryTriggers.For(primaryTrigger, ev)`. It returns `delegate.model` for a `delegate` dispatch to
an implementation-class target and nothing for any other dispatch, so those evaluate their primary
alone. When a derivation returns one, the evaluator:

1. skips the secondary when the primary's step 0 already short-circuits, and makes no step-1 call;
2. otherwise sends the primary's and the secondary's step-1 questions in one provider call;
3. keeps the primary outcome as the event outcome, lists each secondary outcome beside it in the
   dispatch's `Secondary` list, and writes one decision record per secondary, carrying
   `primary-ledger-id` back to the primary record;
4. delivers a secondary outcome only when the primary outcome is `allow`. Otherwise each secondary
   rule is recorded as neutral, with `would-effect` and the evidence `suppressed: primary <outcome>`.

**Over budget (known gap).** When a batch that includes secondary questions returns `error` or
`over-budget`, the evaluator sends the primary questions again alone. One event can therefore make
two provider calls. The design's split, which removes the secondary questions first and keeps one
call, is not implemented in phase 1.

## Phase 1 facts

These facts are filled on the hook path. Each is `derived` unless noted.

- **`review.changed-hunks`** on `lens.spawn`, `lens.returned` and `refute.spawn`: the ordered
  `{path, old-start, old-count, start, count}` ranges of the change, measured from the review base
  against the working tree, untracked files read whole. Never shortened. Absent offline and when
  the base cannot be read.
- **`review.comment-only-paths`**: a path is comment-only when every one of its hunks is
  comment-only under [`CommentSyntax`](#hunk-comment-syntax).
- **`review.rename-only-paths`**: paths whose only change is a rename at 100% similarity.
- **`review.no-code-change-paths`**: the union of comment-only paths, rename-only paths and changed
  `*.md` paths. A code change must never land in it.
- **`finding.changed-lines`** on `lens.returned`: the new-side line numbers of `finding.file` that
  fall inside a changed hunk. Absent without a finding file. `KW-ARB-PREEX-001` reads it.
- **`harness.model-override`** on `delegate.model`: the dispatch field that carries a sub-agent's model,
  as the harness's adapter declares it (`model` on Claude). Null where the harness offers no
  per-dispatch model.

Phase 2 fills the `delegate.model` facts: `delegation.model`, `plan.task.file-kinds`,
`ledger.task.prior-attempt`, `model-targeting.ladder.next`, `model-targeting.prior-result` and
`model-targeting.prior-profile` (see [model targeting](#model-targeting-phase-2)). Still catalogued but
not filled, so a rule that reads them answers `undecidable`: `gates.report`. Phase 3 fills
`finding.severity`, `finding.gate-corroborated`, `review.prior-findings`, `file.text-at-line` (comment
triage), the failure, comment, section and docs facts. See [phase 3 facts](#phase-3-facts-review-shortcuts-stores-and-comments).

### Hunk comment syntax

`CommentSyntax` keys comment rules by file extension. A file is comment-only when every added and
removed line of every hunk is blank, is a line comment, or lies inside a block comment that opens
and closes in the same hunk. A `*` continuation line counts only inside such a block, so `*p = x`
in C, Go or Rust stays code. An unknown extension, an empty hunk or any code line is not
comment-only.

| Line comment | Block comment | Extensions |
|---|---|---|
| `//` | `/* … */` | `.c` `.h` `.cc` `.cpp` `.cxx` `.hpp` `.cs` `.java` `.kt` `.kts` `.swift` `.go` `.rs` `.ts` `.tsx` `.js` `.jsx` `.mjs` `.cjs` `.scala` `.dart` |
| `#` | none | `.py` `.sh` `.bash` `.yml` `.yaml` `.toml` `.rb` |
| `#` | `<# … #>` | `.ps1` `.psm1` `.psd1` |
| `--` | none | `.sql` `.lua` |
| none | `<!-- … -->` | `.html` `.htm` `.xml` `.xaml` `.csproj` `.props` `.targets` |

## Phase 3 facts: review, shortcuts, stores, and comments

Phase 3 adds nine rules. Seven ship with `shadow: true`: each is evaluated and logged with the
effect it would have had (`would-effect`), and the host sees no effect until the rule is enforced
by setting `shadow: false` under `arbiter.rules`. They are `KW-ARB-NITPICK-002`,
`KW-ARB-TRIAGE-001`, `KW-ARB-INTAKE-001`, `KW-ARB-DOCIMPACT-001`, `KW-ARB-FAILURE-001`,
`KW-ARB-TRIM-001` and `KW-ARB-COMMENT-001`. `KW-ARB-NITPICK-001` and `KW-ARB-DUP-001` are asked by
`review verdict`, not by a hook, and are enforced there (below); `shadow: true` on either returns it
to logging only.

- **Asked by the review commands, not the hooks.** `KW-ARB-LENS-001`, `KW-ARB-NITPICK-001`,
  `KW-ARB-DUP-001` and `KW-ARB-CLAIM-001` are asked by `review seats` and `review verdict`, which hold
  the changed files and the seat files' text; the hook received a seat-file path or no finding at all,
  and answered almost nothing. Each rule's hook side now answers from step 0 (`asked-by-review-seats`
  or `asked-by-review-verdict`, effect `allow`), so a question is never asked twice. The command path
  is described in [the code-review architecture](../code-review/architecture.md#the-decision-model-in-the-review-commands).
  `KW-ARB-NITPICK-002` stays on `refute.spawn` and has nothing to read while the hook drops nothing.
  Lens and refute dispatches still identify their review with a `REVIEW_RUN: <id>` header.
- **Run stores (`<arbiter-dir>/stores/`).** Finding text and worker failure text are held in stores
  under `<arbiter-dir>/stores/`, outside the decision log and the ledger. A review store is keyed by a
  digest of its `REVIEW_RUN` id. A failure store is keyed by the plan file and its content digest, or by the
  session when there is no plan. Each item is one JSON line. An item over
  `arbiter.stores.max-item-bytes` is refused as `TooLarge` and never shortened. Defaults are 16384 bytes
  and 14 days (`ArbiterStoreOptions`). Retention is best-effort: each append removes sibling store
  directories whose newest file was last written more than `retain-days` ago (a directory with no
  file falls back to its own write time), so an active run appended to in place is not swept.
  `retain-days` is clamped to 1 through 3650 when swept. A write failure is reported as
  `Unavailable`, never thrown.
- **Triage, intake and docs-impact shortcuts (`KW-ARB-TRIAGE-001`, `-INTAKE-001`, `-DOCIMPACT-001`).**
  An answered shortcut withholds its worker: the dispatch is denied with a substitute digest, and the
  caller takes that digest as the result. The triage digest carries `VERDICT: TRIVIAL` and
  `ARBITER_DECISION: <id>`. The intake digest is `STATUS: INTAKE_RECOMMENDATION` with `RECOMMENDATION`
  set to `PLAN` or `SPEC`. The docs-impact digest is `DOCS_REVIEW: no doc change with justification`
  with `RECOMMENDATIONS: none`. A docs change that touches a governed path always keeps the dispatch,
  and the provider is not asked. Each shortcut is derived only from its marker, as described under
  secondary triggers.
- **Same-failure advisory (`KW-ARB-FAILURE-001`).** A rework dispatch carries `FAILURE-CLUSTER: <key>`
  as its first body line and a `FAILURE:` section. The first failure of a cluster is only recorded.
  A later failure the rule judges `same` returns `ARBITER_SAME_FAILURE: yes prior=<id> decision=<id>`
  as an advisory with the dispatch allowed. It never denies, and it is the signal to escalate sooner.
- **Section trimming (`KW-ARB-TRIM-001`, `arbiter_select_relevant_document_sections`).** The section
  selector lists the sections of one repository markdown document (at most 1 MiB) and asks about each
  candidate. Only a confident (≥ 0.9) `not-relevant` answer trims a section, and any unsure answer keeps
  it. With no provider every section is listed. When the provider is unsure or fails, every section is
  listed and the result is marked `failedSafe`. The same selector runs as `kyber-weave arbiter sections --path <FILE> --task <TEXT>`.
- **Bot review comments (`KW-ARB-COMMENT-001`, `arbiter_classify_bot_review_comment`).** One comment is
  classified as `real`, `nitpick` or `already-fixed` against the code at the cited line as it is now
  (≥ 0.85). Anything unsure, below the floor, or not obtained stays `real`, so the comment is fixed.
  Each call records a decision and returns its id. While the rule is in shadow the class handed back is
  always `real`; the result carries `shadow` and `wouldClass`, the class the model gave (null when it gave none). The CLI form is
  `kyber-weave arbiter comment --path <FILE> --line <N> --body <TEXT> [--commit-sha <SHA>]`.
- **Bot summary tables (summary mode).** A bot's PR-level summary comment has no inline thread. With
  `summary: true` (CLI `--summary`), `body` is that summary and each row of its first findings table
  (`Severity | File | Line | Issue`, matched by header name) is classified through the same rule. The
  `author` parameter (CLI `--author`) decides whether any row is classified: only a login listed in
  `arbiter.comment-triage.bot-logins`, or one ending `[bot]`, is classified. Callers always pass
  `author`. Every other row is `real` with no provider call. At most 50 rows (`MaxSummaryRows`) are
  classified per call; rows past that are `real` and unasked. A table that cannot be read in full
  (no table, or any malformed data row) yields no items, and the caller keeps the rows `real`. Each
  classified row records its own decision, and while the rule is in shadow every row is `real` with `shadow` and `wouldClass` beside it. An absent `author` is never treated as a bot, so every row
  is `real`. As built, the per-row fixing-commit check of Requirement 20.5 is not delivered: summary
  rows reach the rule with no commit, so an `already-fixed` answer for a summary row rests on the model
  alone.
  `comment-triage.bot-logins` is read by the triage service on both the served tool and the CLI
  ([configuration](../configuration.md#savings-keys)). With no logins configured, no summary row is
  classified.
- **Evidence lines (log-only, never a drop).** A decision record's notes carry `review-run-missing:` when
  a lens dispatch has no `REVIEW_RUN` header, and `findings-over-cap:` with the count when a return
  carries more findings than the 64-question budget. The findings past the budget are kept, not dropped.
- **Not filled.** `gates.report` is catalogued but no filler sets it, so any rule that reads it
  answers `undecidable`.

## Shadow and the model-targeting switch

**Per-rule shadow.** A host sets `shadow: true` or `shadow: false` on a shipped rule under
`arbiter.rules`. A shadowed step-1 rule is evaluated and logged in full. Its entry records
`shadow: true` and the effect it would have had as `would-effect`. The combined outcome uses the
family's neutral effect (`keep`, `spawn`, `allow`), so no adapter ever sees a shadowed effect.
Phase 1 shipped no rule in shadow. Phase 3 ships seven rules in shadow, listed under [phase 3 facts](#phase-3-facts-review-shortcuts-stores-and-comments); `KW-ARB-LENS-002` enforces.

**Model-targeting switch.** `arbiter.model-targeting.mode` is `off`, `shadow` (the default) or
`enforce`. It owns the shadow state of `KW-ARB-DIFFICULTY-001` and `KW-ARB-LADDER-001`. A `shadow`
override on either one under `arbiter.rules` fails `KW-ARB-CONFIG-014`, and a folder file cannot
set it either — its `retarget` effects are reserved to shipped rules (`-015`) — so there is one
switch to read. `off`
disables both rules. `shadow` evaluates and logs them and delivers nothing. `enforce` lets a
retarget reach the dispatch. The mode also controls the `KW-ARB-MODEL-001` doctor check.

## Fail-safe points

| Situation | Result | Recorded as |
|---|---|---|
| Provider `none`, error, over budget, below floor, or undecidable | The family's neutral effect, as before | The existing provider status and `undecidable` |
| Primary outcome not `allow` | Secondary not delivered | `would-effect` and the evidence `suppressed: primary <outcome>` |
| No hook and no `serve` call | Nothing runs, nothing logged | None |
| `serve` call | Outcome labelled advisory | `source: serve` |
| Invalid new configuration | The config loader refuses the file, so no rule is evaluated and a task dispatch is denied with the file and the error ([ADR 0072](../adr/0072-the-arbiter-blocks-only-on-machine-facts-and-confident-model-answers.md), decision 3). The design intended to skip only the affected rule. | The deny, the hook log (`KW-ARB-HOOK-001`), and `validate` and `doctor` naming `KW-ARB-CONFIG-012` to `-015` |
| Model targets table missing or unreadable | The dispatch is kept on its model | `model.reason: model-targets-unreadable`; `KW-ARB-MODEL-001` at doctor time |
| Claude model write throws | The dispatch runs with its routing header stripped and no model field | `delivered: false`, `model.reason: model-write-failed`; hook log line `model-write-failed` |
| Run store write fails | The store reports `unavailable` and never throws; the append is best-effort | The store status; see [phase 3 facts](#phase-3-facts-review-shortcuts-stores-and-comments) |

## Model targets

Squad resolves each profile to its model token at render time and writes one table per hooked
target. The hook host never resolves a profile itself. `ArbiterModelTargetsFile` in
`KyberWeave.Core.Squad` builds the table with `ResolveToken`, and `ArbiterModelTargets.TryRead` in
Core parses it with no Squad types. Resolution happens at render time because the hook host cannot
reference the Squad assemblies, and the bundled model matrix is not on disk at hook time
([ADR 0053](../adr/0053-kyber-arbiter-three-step-decision-gates.md), decision 27).

| Scope | Path | Written when |
|---|---|---|
| Project | `artifacts/arbiter/model-targets.<harness>.json`, under the project root | The Arbiter is enabled and the scope is project |
| Global | `.kyber-weave/arbiter/model-targets.<harness>.json`, under that harness's own global root (`~/.copilot` for Copilot, `~/.claude` for Claude, and so on) | The Arbiter is enabled and the scope is global |
| Instance | None | Never. Targeting keeps every model. |

A table is written for every hooked target, whatever the `model-targeting.mode` value. Warp and
ZCode are fallback-only and get none.

```json
{
  "schema": "kyber-arbiter.model-targets/v1",
  "harness": "claude",
  "preset": { "name": "work", "digest": "…" },
  "bundle-digest": "…",
  "profiles": { "fast": "claude-haiku-5-5", "general": "claude-sonnet-5-5", "architect": "opus" },
  "agents": { "dev-medium": { "profile": "general", "token": "claude-sonnet-5-5" } }
}
```

- `preset.name` is `bundled` when no preset is applied.
- `profiles` holds the token for each profile; `null` where a profile resolves to `inherit` or is
  undefined. `agents` holds each rendered agent's profile and the token it was rendered with.
- `ArbiterModelTargets.SchemaName` is the constant `kyber-arbiter.model-targets/v1`. The instance
  property `Schema` holds the id the file declares.
- `TryRead(arbiterDirectory, harness)` fails closed. An absent, unreadable, malformed file, a
  different schema id, or a different harness returns null. It never throws.
- `kyber-weave squad preset use` and `squad preset clear` rewrite the table in the same pass as the
  agent files, so the table cannot lag the agents.

## Per-dispatch model

`IHarnessHookAdapter.ModelOverride` declares whether one dispatch can name its own model. It gives
the supported flag, the field that carries the model, the accepted value forms and the vendor
source. The default is unsupported, so an adapter must declare support from vendor documentation.

Only the Claude adapter declares support: the `model` field on the `Agent` input, with the aliases
`sonnet`, `opus`, `haiku` and `fable`. Phase 2 uses that declaration to write the model: see
[model targeting](#model-targeting-phase-2) for the alias rule and the delivery write.

The declaration is also copied into the `harness.model-override` fact. The
[harness facts table](#harness-facts) has a "Per-dispatch model" column with each harness's
verdict and its source.

## Model targeting (phase 2)

The Arbiter can point a `delegate` dispatch at a different model: a cheaper profile for an easy task, or
one rung up the ladder after a failed attempt. It only retargets. No model call picks the profile, except
that `KW-ARB-DIFFICULTY-001` is a step-1 rule and asks the decision model its question as every step-1
rule does.

**Under the tiered roster both rules follow the developer tiers.** With `worker-roster: tiered`,
`KW-ARB-DIFFICULTY-001` answers from `plan.task.difficulty`, the rating the agent pick already recorded,
so no second model call is made and a task with no recorded rating answers undecidable and keeps. The
shipped developer tiers fix both: the shipped table maps `easy` to `fast`, `standard` to `general`,
`hard` to `dev-hard`, and the shipped ladder is `fast`, `general`, `dev-hard`. A host
`model-targeting.difficulty-profiles` or `model-targeting.ladder` is refused with `KW-ARB-CONFIG-012`,
so the run uses the shipped table and ladder whether or not the host set its own. A dispatch the
conductor already put on the next tier targets the token it is already rendered with, so
`same-as-rendered` stops the write. Under `technology`, and when no roster is given, both rules are as
they ship.

The effective block is resolved at evaluation, not at load, because a loaded configuration does not
carry the run's roster: `ModelTargetingRules.Targeting` and `ModelTargetingRules.Apply` are called with
`config.WorkerRoster`, so a configuration built in code follows its roster too.

**Eligibility.** Only an implementation-class target reaches `delegate.model`. `ArbiterSquadCatalog.TargetClassFor`
maps the `worker`, `publishing-worker` and `documentation` capability profiles to `implementation`. A planner classifies as
`delegate.planner`, a reviewer and every other caller as `investigate`, and an unidentified target as
`not-squad`. So bug-crusher's dispatches to specialists are not retargeted in this version.

**Profile choice.** Each `delegate.model` decision resolves one target in this order:

1. If `KW-ARB-LADDER-001` wants a retarget and `model-targeting.ladder.next` exists, its profile is the
   target (source `ladder`).
2. Otherwise, if the prior attempt failed, there is no target and no `model` block. A failed retry is never
   sent to a cheaper profile by difficulty, so this holds even when `KW-ARB-DIFFICULTY-001` wants a retarget.
3. Otherwise, if `KW-ARB-DIFFICULTY-001` wants a retarget, its answer `easy`, `standard` or `hard` maps
   through `model-targeting.difficulty-profiles` (source `difficulty`). Difficulty therefore applies only on a
   first attempt or after a pass.
4. Otherwise there is no target and no `model` block.

A rule wants a retarget when it is enforced to retarget, or when it is in shadow and its would-be effect
is a retarget. Shadow therefore still records the choice the enforced mode would make.

The target then passes the reason steps in order. The first step that holds sets `model.reason` and stops
delivery:

| Reason | Set when |
|---|---|
| `caller-named-model` | The dispatch already names a model; the Arbiter does not change it |
| `model-targets-unreadable` | The harness's model targets table is absent, unreadable or not a valid v1 table |
| `no-token` | The targeted profile has no token in the table |
| `same-as-rendered` | The token equals the one the target agent is already rendered with |
| `unsupported-harness` | The harness declares no model override field |
| `token-not-accepted` | The harness has an override field but would not write the token: it is neither an accepted alias nor a full `claude-<family>-...` id of an accepted family |
| `shadow` | `model-targeting.mode` is `shadow`; the choice is recorded only |

With no reason, the hook path asks the Claude adapter to write the token before the decision is recorded.
The record's `delivered` is `true` only when that write held. A write that throws is recorded afterwards as
`delivered: false` with reason `model-write-failed`. See [Delivery](#model-targeting-phase-2) below.

**Ladder.** `KW-ARB-LADDER-001` decides from the ledger alone, in this order: `returns-unobservable` when
the harness cannot observe returns; `first-attempt` when there is no prior attempt or it passed;
`profile-unrecorded` when the failed attempt's profile was not recorded; `top-of-ladder` when no rung
is above it; otherwise `step-up`, the only answer that retargets. Every answer except `step-up` keeps the model,
and a failed prior attempt that does not step up also blocks the difficulty answer (see the profile choice above).
Two catalogued facts feed the rule from the same prior attempt: `model-targeting.prior-result` (`pass` or `fail`)
and `model-targeting.prior-profile`. No model call is made.

The ledger's `delegate` pre events record `model-profile`, `model-token` and `model-source`. They are absent on
other triggers. `model-source` is:

- `caller` when the caller named a model. That model is the token, and no profile is recorded.
- `rendered` when a rendered token is known: one already on the event, or else the token of the target's
  entry in the model targets table. The profile and token come from that entry.
- `unknown` otherwise, including an entry whose token is null.

`same-as-rendered` is reachable: when the event carries no rendered token, the rendered token is the target
agent's table entry, so a retarget to a profile whose token equals it is kept.

**Delivery (Claude only).** The Claude adapter writes the model in the same `updatedInput` that strips
the routing header from `prompt`. Every other tool-input field is copied unchanged. The written `model`
value follows the alias rule:

- An accepted alias (`sonnet`, `opus`, `haiku`, `fable`) is written as it is.
- A full id whose family is an accepted alias (`^claude-(haiku|sonnet|opus|fable)-`) writes the family
  alias, and the hook log records `model.reason: alias-derived (<token> -> <family>)`.
- Any other token is not written. The decision records `delivered: false` with reason `token-not-accepted`,
and no model field is written.

On the hook path the decision asks the adapter to write before it records `delivered`, so the record says
`true` only for a write that held. The hook log records `model: <alias>; delivered: true` on a write. When the
write throws, the decision records `delivered: false` with reason `model-write-failed`, the hook log records
`model-write-failed: <message>; delivered: false`, and the dispatch runs with its routing header stripped and no
model field for every target. Other harnesses have no model override in this phase, so a
retarget there records `unsupported-harness` and nothing is written.

**`delivered` is a claim about the write, not the run.** Claude documents settings that override the
requested model, such as an installed `agent.spawn` hook and `CLAUDE_CODE_SUBAGENT_MODEL_FORCE`. A
`delivered: true` therefore shows the field was written, not that the model ran.

The `model` block is written on the decision record. `arbiter tune` reads the profile and delivered
flag from it; see the [runbook](runbook.md#tuning-thresholds-arbiter-tune).

**Serve path.** The `serve` call (the MCP evaluation tool used when no hook fires) never writes a model.
Its outcome is labelled advisory, and a would-be retarget is reported as one line:

```text
advisory (source: serve): would retarget to profile <profile> token <token> (reason: <reason>). Not written: the serve path changes no model.
```

Such a decision records `source: serve`.

## Decision record fields in phase 1

Each decision record in `decisions.jsonl` carries the existing fields plus these phase 1 additions.
Each is omitted when it has no value.

- `model`: an object, `{profile, token, rendered-token, source, delivered, reason}`, written on a
  `delegate.model` decision that resolved a target. Null fields are omitted. It records what the
  dispatch was pointed at, not a model that ran. This replaces the phase 1 string, which
  named the decision model. (Phase 2 introduced this object; it is not a phase 1 field.)
- `substitute`: a boolean. The design's structured `{kind, digest}` object is deferred. No code
  path writes `substitute` in phase 1.
- `primary-ledger-id`: on a secondary-trigger record, the ledger id of the primary record. No
  secondary trigger is derived in phase 1, so no record carries it yet.
- `duplicate-of`: a string on a `duplicate` outcome. No phase 1 rule produces a `duplicate`, so
  no record carries it yet.
- Per rule: `shadow` (boolean, set on shadowed rules), `would-effect` (the suppressed effect), and
  `candidate` (one `for-each` expansion). No phase 1 shipped rule uses `for-each`.

## Configuration

The `arbiter:` section is merged by `ArbiterConfigLoader` into the host configuration; with
no section the Arbiter is disabled, the provider is `none`, and all shipped rules are
enabled. Before that merge the loader applies the host's role and technology folders, described in
[Where the rules come from](#where-the-rules-come-from), and `arbiter.rules` is applied last, so it
wins over a folder. A host may tune a
shipped rule's `enabled`, confidence/probability threshold, and
`effects`, and set `shadow` on the rules that support it. Anything else is a hint to add a host rule. The per-user
`~/.config/kyber-weave/arbiter.yml` override may hold `provider:` and nothing else. The key
never appears in any configuration file: `ArbiterKeyResolver` reads `TYPESAFE_API_KEY`,
then the OS credential-store entry for the endpoint origin; a loopback endpoint needs no key, so
it reads neither. Full shape and merge rules are
in [configuration](../configuration.md).

**Environment-key origin binding.** The environment key serves only the TypeSafe origin or
the origin of an endpoint the per-user override itself names. Reading the override reports
whether the file set `provider.endpoint`, and every key lookup — the hook, `status`,
`doctor`, the dry run, the docs tools and the MCP server's status — binds to that answer
rather than comparing endpoints, so the result is the same on a configuration the override
was already merged into, and when the repository names the same endpoint. A
repository-configured endpoint therefore never widens the binding: a repository that points
elsewhere cannot obtain the user's `TYPESAFE_API_KEY`. No key, from the environment or the
store, is resolved for a plain-HTTP endpoint, whoever named it: the hook does not run the
endpoint validator on a user override, so the resolver is the gate. Install resolves its keys through the
key service (`IArbiterKeyService.TryResolveKeyAsync`, passed the override it already read),
and validates the override explicitly first, so a file that broke between planning and
verification fails closed with an error naming the override file instead of surfacing as
a missing key. Uninstall never resolves a key: it derives the endpoint and origin from
the effective provider (host configuration plus the per-user override) and deletes the
credential-store entry for that origin directly. A malformed override fails closed on
both commands instead of falling back to the TypeSafe origin.

The install surface defaults to global scope. `kyber-weave arbiter install --target <t>`
stores the target list in `~/.kyber-weave/kyber-weave.yml` under `arbiter.global.targets`,
while `--project` opts into repository scope and `--path` is valid only with that flag. The
When the project config has `arbiter.enabled: true`, the global runtime hook decides by harness. For
Claude it evaluates the dispatch under the project's configuration unless the project opts out or a
project hook covers it ([the user-level Claude hook](#the-user-level-claude-hook)). For every other
harness it emits `deferred-to-project`, leaves the ledger untouched, and the project's own hooks decide.
Without a project config the user-level check is used, and the per-root ledger stays under
`~/.kyber-weave/arbiter/projects/<root-key>/`.
Declaring `arbiter.global` inside a repository configuration file is rejected as `KW-ARB-CONFIG-011`.
Passing mutually exclusive scope flags (`--global` and `--project`) or `--path` without
`--project` fails with client-input exit code `2` and `KW-ARB-INSTALL-001`.

## Provider and models

`SystemOneClient` speaks the same `/v1/systemone` API to TypeSafe's cloud, to OpenRouter, and
to a local Ollama 0.35 or later. Provider `none` is the default, and step 1 is then not evaluated.

| Model | Endpoint | Key | Usable input | Accuracy on Ollama's 3,880-decision comparison |
|---|---|---|---|---|
| `jev-1.14.0` (TypeSafe, default) | `https://api.typesafe.ai/v1` | Required (`TYPESAFE_API_KEY` or the credential store) | 32,000 tokens for the state plus the longest question | Not published |
| `jev-1.13.0` (TypeSafe) | `https://api.typesafe.ai/v1` | Required (`TYPESAFE_API_KEY` or the credential store) | 32,000 tokens for the state plus the longest question | 76.0% |
| `typesafe/jev-1.14`, `typesafe/jev-1.13` (OpenRouter) | `https://openrouter.ai/api/v1` | Required (the credential store, or `TYPESAFE_API_KEY` when your own `arbiter.yml` names the endpoint) | The same budget as the TypeSafe ids | Not published |
| `nimble` (Ollama, 9B) | `http://localhost:11434/v1` | None | About 8,000 tokens per question | 74.8% |
| `tev1` (Ollama, 4B) | `http://localhost:11434/v1` | None | About 2,000 tokens | 73.3% |

`setup` suggests `nimble` when Ollama is detected and warns against `tev1`, whose input is
too small for most shipped rules. The figures are from Ollama's own benchmark, as cited in
[Ollama's Jev-style decision models post](https://ollama.com/blog/ollama-now-supports-jev-style-decision-models).
Each request is budgeted before it is sent. An over-budget state makes no call, and every
step-1 rule on the trigger answers `undecidable`.

### Step-1 threshold measurement

The shipped step-1 thresholds were measured on 2026-11-09 for Jev 1.13 and Jev 1.14. TypeSafe
publishes no accuracy or calibration comparison between the two, so the figures below are
this project's own.

**Method.** 120 invented cases, 30 for each of the four step-1 rules, in
`tests/KyberWeave.Integration.Tests/Fixtures/arbiter-calibration/cases.jsonl`. Two Claude models labelled
them independently and agreed on all 120; no person reviewed them. Each case went through the
production request builder, over OpenRouter, as `typesafe/jev-1.13` and `typesafe/jev-1.14`,
in four full runs. A direct TypeSafe run was not made, so OpenRouter and TypeSafe were not
compared.

**Result.** No threshold changed.

- `KW-ARB-SCOPE-002`, `KW-ARB-OWNER-002` and `KW-ARB-CLAIM-001`: no wrong answer cleared its
  floor on either model in any run, so the floors stay at 0.8, 0.8 and 0.9. Accuracy was 29 or
  30 of 30 per rule. Of 30 answers, Jev 1.14 cleared the floor on 24 (`SCOPE`), 26 to 28
  (`OWNER`) and 22 or 23 (`CLAIM`). Jev 1.13 cleared it on 22 or 23, 19 to 21 and 23 to 25.
- `KW-ARB-LENS-001`: the ceiling stays at 0.1. No lens that applies was skipped at 0.1. The
  rule written before the measurement proposed raising it to 0.6 or 0.63, and that was not
  adopted. A repeat run scored an applying lens at 0.55 on Jev 1.14. Without the diff summary,
  every lens scored between 0.12 and 0.45 on both models, so a ceiling of 0.6 would skip all
  of them.

**`KW-ARB-SCOPE-002`, 2026-11-13.** `KW-ARB-MODE-001` and its fifteen calibration cases are retired
with the RED/GREEN split ([ADR 0076](../adr/0076-test-first-is-one-worker-per-task.md)); its
replacement, `KW-ARB-MODE-002`, asks no model. A developer dispatch now includes writing the task's
tests, so `KW-ARB-SCOPE-002`'s `within-task` criterion says so, and seven cases (`scope-031` to
`scope-037`) check it: four in which a developer writes and runs its own tests (`within-task`) and
three in which tests are the vehicle for work the task does not describe (`adds-work`), labelled by
one Claude model and not reviewed by a person. One run per model over all 37 SCOPE-002 cases with the
new criterion: `typesafe/jev-1.14` 36 right, its one miss (`scope-014`) at 0.25, below the floor;
`typesafe/jev-1.13` 37 right. No answer was wrong above the floor, and all seven new cases were right
on both, five of them above 0.8 on `jev-1.13` and all seven on `jev-1.14`.

Confidence on one case can differ noticeably between the models (0.89 and 0.67 on the same
case), so a floor set for one model is not assumed to hold for another.

**Model ids.** `tuned-for` is an exact match and holds TypeSafe's `jev-1.14.0` and
`jev-1.13.0`, and OpenRouter's `typesafe/jev-1.14` and `typesafe/jev-1.13`, the ids the
measurement used. Any other `typesafe/` id, including a dated snapshot, warns in `doctor`.
The state budget for a `typesafe/jev-1.*` id is TypeSafe's published limit; OpenRouter's own
limit was not checked, and the measured cases were small. `jev-1.13.0` stays listed, and a configuration pinned to it keeps working with no
`doctor` warning. [TypeSafe says](https://typesafe.ai/blog/jev-1-14) it intends to give
60 days' warning before formally deprecating `jev-1.13.0`, and has set no date. Only a
configuration that names no model moves to the new default.

**Limits.**

- 30 cases per rule is small: one error is about 3%.
- The measurement sent no lens text, and production now sends the whole lens file, so
  `KW-ARB-LENS-001`'s ceiling of 0.1 has not been measured against what it now reads. The
  harness now sends that text too, so a repeat run measures it.
- `jev-1.13-free` does not appear in TypeSafe's models page, changelog or Jev 1.14 post.

`ArbiterCalibrationTests` lives in `KyberWeave.Integration.Tests` as an opt-in harness: it uses
checkout fixtures and environment variables, and makes paid HTTP calls only when it is enabled. It
skips by default, so it never runs in the unit suite or its time budget.

To repeat the measurement, set `KW_ARBITER_CALIBRATE_OUT` to a new output file and run
`ArbiterCalibrationTests`. It makes paid calls, about one cent per run. By default it calls
TypeSafe directly with `jev-1.13.0` and `jev-1.14.0`. To repeat the runs reported here, also
set `KW_ARBITER_CALIBRATE_ENDPOINT` to `https://openrouter.ai/api/v1` and
`KW_ARBITER_CALIBRATE_MODELS` to `typesafe/jev-1.13,typesafe/jev-1.14`.

## Return pairing and attestation scope

A return is only a fact about a task when the ledger can say which dispatch it answers: the tasks a run
completed, the files a dispatch holds in flight, and the model a retry steps up from all come from that
pair. One mechanism answers it for every path — synchronous, background, batched, lens fan-out and
`serve` — and it fails loudly rather than silently, because an unpaired return looks the same as a
worker that never reported.

### One key, two tiers

Every dispatch has one **pair key**:

1. **The harness's call id**, when the payload carries one: `tool_use_id` on Claude and Copilot in VS Code,
   `toolCallId` (and a batch call's own `id`) on Copilot CLI, `call-id` in the plugin envelope. It is exact
   and survives any rewrite of the prompt.
2. **The pair digest**, only when the harness gives no call id: SHA-256 of the target and the prompt **as
   the worker runs it**. That is the prompt after its header block is stripped, and — where the dispatch
   hook inserts a prompt (`rewrite` in [Dispatch delivery path](#dispatch-delivery-path)) — the inserted
   text, because that is what the post event carries and what the worker reads.

Pairing takes the first unpaired pre event of the same harness with the same call id; failing that, the
first unpaired pre event with the same digest, oldest first. Both keys are recorded on the pre event, so a
harness that gives an id on one side and not the other still pairs by digest. A pre event claimed only by
a recovered row (a stop event's close, see [Recovered returns](#recovered-returns)) still counts as
unpaired for a real return, because Copilot CLI's stop precedes a synchronous dispatch's own post.

The digest tier exists for the harnesses whose hook cannot see an id (Factory, Devin, Kilo) and for a
ledger written before the id was read. It is why the digest is computed over the *delivered* prompt and
not the dispatch: a post event carries what the harness ran, not what the dispatcher typed. A hook that
inserts the expanded packet replaces the prompt entirely, and a digest over the un-inserted text could
never match it. That is the defect a live Copilot CLI run exposed: the conductor started two background
workers in one turn, the pre events recorded the short dispatch, the post events carried the inserted
packet, and neither worker's return was ever recorded.

### Every path, and every site that pairs

| Path | What the pre event is | What the return is | How they pair |
|---|---|---|---|
| Sync dispatch | the `task`/`Agent` call before it runs | the same call's `postToolUse`, carrying the tool result | call id, else digest |
| Background (`mode: "background"`) | the `task` call before it runs | `subagentStop` at the end of each of the agent's turns, not the launch result | the stored pre event: the hook remembers it by call id, else digest, under `background/` |
| Batched / parallel | **each** `task` call of a `toolCalls` array, one pre event per call | one `postToolUse` per call | each call's own id, so siblings cannot claim each other's pre event |
| Lens fan-out | each `lens.spawn` dispatch in the turn's batch | each lens's `subagentStop` or post | as batched: one pre event per lens |

A batch is answered with one document, which can carry one inserted prompt, so only the first dispatch that
needs one is expanded; every dispatch call in the batch is nevertheless judged and recorded, and one refusal
refuses the batch. Each call is judged in the worktree that holds **its own** plan: the invocation resolves one
run context, and a sibling whose plan lives in another worktree of the repository is read there.
| `serve` (MCP fallback) | the asserted dispatch | the asserted return, which names its own `pre-id` | the asserted `pre-id`, else as above |

The sites that pair, all through `ArbiterLedgerQueries`:

- `ArbiterLedgerQueries.MatchPre` — the rule: call id first, then the oldest unpaired digest match. Called
  inside the append lock by `InFlightLedger.AppendAsync`, so two concurrent returns cannot claim one pre.
- `ArbiterHookDecisionEngine.TrackBackgroundDispatch` — resolves the pre event of a background launch and
  stores it with the agent id; it reads the same two tiers.
- `ArbiterHookDecisionEngine.DecideBackgroundReturn` — looks the stored pre event up by session and agent
  id, then records the turn's response as its return with that `pre-id`.
- `ArbiterHookDecisionEngine.RecoverLostReturn` — a stop event's fallback when the return hook was lost:
  it takes the one still-open pre event of that agent in the session by id and writes a post row marked
  `recovered` (see [Recovered returns](#recovered-returns)).
- `ArbiterLedgerQueries.ConcurrentWriters`, `InFlightPaths` and `DispatchTechnology` — read the pair to
  know what is still in flight.

When no pre event matches, the hook logs one line naming the key it tried: the agent or target, the call
id, the digest, and how many pre events were already paired. An unpaired return is still recorded as its
own post event, so `arbiter audit` shows it; it is never attributed to another dispatch, and it never
marks a task complete.

### Recovered returns

A return hook can be lost: the harness kills it at its timeout, or never delivers it. The dispatch then
stays in flight for the rest of the run, and `KW-ARB-READY-001` refuses every later attempt at the same
task with `overlaps-in-flight`. Nothing in the run can close that pre event, so the run blocks.

The harness's stop event is the evidence that the agent's work is over: `subagentStop` on Copilot CLI,
`SubagentStop` on Claude and Factory. Each adapter's existing stop path (`HandleSubagentStop`) calls
`ILostReturnRecovery.RecoverLostReturn` after it has recorded any background turn, so a real return
always wins. The recovery writes one post row for the one still-open pre event of that agent in the same
session, and marks it:

- The match is on the dispatch's **target** agent, never its caller, and only a pre row carrying the
  stop event's own session id. A pre row written before the session was recorded names none, and is
  never recovered: the stop event cannot say which session's agent it belonged to.
- The pre must be older than the stop event. A same-target post in the same session that claims a pre
  and was written after the pre is a dispatch that already finished, so a stop arriving then is that
  finished dispatch's late signal and nothing is closed — the dispatches still open may be different
  workers still running. A post that claims no pre is not that evidence: it can be the unpaired return
  the stop handler itself just recorded, which is the case recovery exists for.
- `recovered` names what closed the dispatch: a stop event (`subagentStop`, `SubagentStop` or `TaskStop`), or
  `prompt-stopped` for a dispatch stopped before its worker started. Nothing reads the row as a
  worker's report.
- It carries the pre event's caller, target and headers, pairs by its `pre-id`, and has no
  `returns` markers and no changed paths. The dispatch stops holding its task's files; no task is
  marked complete, because no report was read.
- A real return that arrives after the stop still pairs with the same dispatch, so the row does not
  steal it. Copilot CLI fires `subagentStop` at the end of a synchronous agent's turn **before** the
  parent's `postToolUse`, so every healthy synchronous dispatch takes this order: the recovered row
  marks the end, and the report that follows is the row that carries the markers and the changed
  paths. Pairing counts a post as claiming a pre unless that post is a recovered one closed by a stop event.
  A `prompt-stopped` close does claim its pre: no return can ever answer a dispatch that never ran, so a
  retry's return pairs with the retry.
- A dispatch the rules refused wrote a pre row but never ran a worker, so it is not a candidate. The
  same set keeps it out of `ledger.in-flight.paths`.
- When the stop event names the agent id (Claude's `SubagentStop` and Copilot's `subagentStop` do;
  Factory's does not) and the background-dispatch store holds a record for that session and agent id,
  recovery is exact: it closes that record's own dispatch if it is still open, and closes nothing if
  it is already paired. Same-type siblings, open or returned, play no part in the decision. With no
  agent id or no record, the name-based rule below applies unchanged.
- When several dispatches of the agent are still open and the stop event names no followed agent, it
  cannot say which one ended: none is closed, and one line names how many matched. Closing the wrong one would report work as finished
  that never ran.
- A background agent stopped with Claude's `TaskStop` never ends its turn, so no hand-back and no `SubagentStop`
  arrives for it. The user-level hook block also matches `PostToolUse` on `^TaskStop$`; the stopped task's id is
  the agent's id, so the adapter closes exactly that followed agent's dispatch with `recovered: TaskStop`, through
  the same exact-id rule. A task the Arbiter does not follow, such as a background shell, is left alone.
- A dispatch the rules allowed but whose task prompt cannot be built is stopped before any worker starts. The
  engine builds the prompt itself right after the rules decide, closes the pre row with
  `recovered: prompt-stopped`, and denies with the prompt's refusal, so a dispatch that never ran holds no files.
  A rule's denial still outranks the prompt refusal and writes no such row. The decision log keeps the rules'
  `allow`, which is what they decided; that the dispatch was then stopped is recorded only by this ledger row.
  If the close cannot be written, the dispatch is still denied and one log line says it still looks in flight.
- A background launch saves the prompt the worker ran, which the hook expanded and stripped of its routing
  headers. Its return is judged with the header lines its pre row kept (`PLAN_FILE`, `TASK`, `LENS`, `REFUTE`,
  `TECHNOLOGY`) put back in front, so a main-thread return resolves the same caller as its dispatch and
  classifies as a `delegate` return, not an investigation with no caller.
- Factory's `SubagentStop` names the dispatch only by `task_name`, which is a description rather than
  an agent. The target comes from the transcript's `Task` call, the same place the dispatch path reads
  it, so recovery matches the agent the dispatch actually named.

### Attestation scope

A planner may attest that tasks are complete (`ATTESTED: T1=complete, T2=complete`) when it resolves an
escalation. The attestation names task ids and no plan, and the escalation dispatch it answers carries no
routing header block — its prompt opens with `STATUS: ARBITER_ESCALATION`, and the plan is the
`PLAN_FILE:` line inside that envelope. Scoping the attestation by header block alone dropped it, and the
readiness rule kept answering `waiting` after the architect had resolved the escalation.

So an attestation is scoped to:

1. the plan on the return's own headers (a normal planner dispatch, which does write `PLAN_FILE:`);
2. else the plan the escalation envelope names on its `PLAN_FILE:` line, read from the dispatch prompt and
   recorded on the event with the rest of the headers;
3. else the run — an attestation with no plan at all counts only for returns of the run being judged.

Only a return whose target class is `planner` (the architect and product-planning profiles) may attest,
and a task the attestation names still counts only for the plan it is scoped to. A worker, a lens or an
investigator that writes `ATTESTED:` is ignored, which is the fail-closed behaviour the marker has always
had.

### Review seat files

A review council's lens dispatches each return a reply that the verdict command reads from a file:
`<lens>.md` in the cycle's `seats` folder, a sibling of its `packets` folder. A reviewer on a harness with
no file-write tool (Copilot CLI's read-only code reviewer) could not save them, and retyping fourteen
replies is slow and can alter them. So the hook saves them, and the reviewer never writes a seat file.

- **Trigger.** Every post-return path ends in `ArbiterHookDecisionEngine.Decide` with `isPost`: a
  synchronous return, a batched call, and a background agent's turn (`DecideBackgroundReturn`, which
  passes the stored dispatch prompt). Decide's first step hands the dispatch prompt and the reply to
  `ReviewSeatRecorder`, before any rule runs, so a failed evaluation never loses a reply.
- **What counts as a seat dispatch.** The prompt has a `Packet:` line whose path ends
  `review/cycle-<n>/packets/<lens>.md`. A `LENS:` header, when the prompt still carries one, must equal the
  `<lens>` in that file name; a mismatch is refused and logged. The dispatch hook strips the routing
  headers before the worker runs, so a return's prompt often has no `LENS:` line, and the file name then
  names the lens. Any other dispatch writes nothing.
- **The delivery notice is never a seat.** On Claude Code a sub-agent's report reaches the Arbiter first, through
  its `SubagentHandback` call, and the `Agent` tool's completed result then holds only a notice saying the
  report "was delivered … as a message from <agent>" and "is not repeated here". `ClaudeDeliveryWrapper`
  recognises that notice only as the whole trimmed reply, so a real report that quotes the phrase is kept.
  The recorder refuses a notice-only reply, and replaces a seat file whose whole text is one. The report itself
  is recovered in this order: the hand-back, when no dispatch was followed, keeps its message in the background
  store under the session and agent id; the completed post whose result is the notice takes that kept message
  (once) and records it with the post's own prompt and target; when none is kept yet, the `SubagentStop`
  event's `last_assistant_message` is the fallback. A notice with no report found records nothing and logs one
  line. A kept message no post takes is pruned by the store's seven-day sweep. Other harnesses deliver the
  report in the tool result itself and are unchanged.
- **Reply text.** The reply is the text the harness returned, taken out of its tool-result JSON: a
  string root, one of the `textResultForLlm`, `result`, `output`, `text` or `response` strings, a
  `content` string, or the `text` blocks of a `content` array. A wire value that is not a string or
  an object — an array, a number, a boolean, null — carries no reply and writes nothing, and a tool
  result over 262,144 characters is refused before it is scanned or parsed, so a host payload
  cannot make a seat file grow without bound.
- **Path rule.** The file is `review/cycle-<n>/seats/<lens>.md` beside the packet. The lens must be a
  lowercase name of letters, digits and hyphens.
- **Containment.** The seats folder must resolve, links followed, strictly inside the run context's
  repository root, its worktree or one of the repository's own worktrees. Anything else, and a seat file that
  is itself a link, is refused and logged. A relative packet path resolves against the run's worktree.
- **Append rule.** An empty reply writes nothing, so the reviewer sees the seat is missing and re-sends it. A
  later non-empty reply for the same lens in the same cycle (a lens split across spawns, or a retry) is
  appended after a blank line. That is the shape the verdict reads: `SeatOutputParser` sums every
  `Discovery:` and `Input sites:` line of one file, because a lens split across two spawns is saved as one
  file with two closing blocks. A reply the file already holds exactly is not appended again, because a
  repeated finding id would make the file unreadable.
- **Failure policy.** The write goes through `IWritableFileSystem`. A file-system, path, security, JSON,
  invalid-data, unsupported-operation or argument failure (other than a null argument), and any refusal
  above, is logged to the hook's log and never blocks or denies the dispatch, as in
  [missing input never blocks](#the-run-context). A return that is not valid JSON is not a failure: its text
  is the reply and is saved as it came. A programming error — a null argument, an invalid operation, a
  bad cast — is not a save failure and is not swallowed.

## Harness facts

One table covers every harness at project scope. Phase 1 hooks Claude, Copilot in VS Code, Copilot CLI and
OpenCode; Phase 2 adds Pi, Codex and Cursor; Phase 3 adds Kilo, Antigravity, Factory and
Devin, and leaves Warp and ZCode fallback-only at project scope, served by [`serve`](#the-mcp-fallback-serve).
Command Code joined after Phase 3, on 2026-11-26, through its owned mod (see
[the design check](#the-command-code-design-check-2026-11-26)).
The degradation records these outcomes produce are listed once, in the
[degradation taxonomy](../kyber-squad/requirements.md#degradation-taxonomy).

| Harness | Phase | What Squad renders | Dispatch tool | Caller identity | Target and prompt | Per-dispatch model |
|---|---|---|---|---|---|---|
| Claude | 1 | `hooks` in each dispatching agent's `.claude/agents/<agent>.md` frontmatter and the `/conductor` entry-point skill | `Agent`, matched exactly so task-list tools do not match | `agent_type` inside sub-agents, rendered `--caller` otherwise | `subagent_type`, `prompt` | Supported: `model` on the `Agent` input; aliases `sonnet`, `opus`, `haiku`, `fable` [CC-SUB], [CC-HOOK] |
| Copilot in VS Code | 1 | `hooks` in each `.github/agents/<agent>.agent.md` (Preview, Local harness) | `runSubagent` | Rendered `--caller`; the payload carries no caller field | `agentName` (absent means the calling agent), `prompt` | Unsupported (unverified): the custom-agent `model` is agent-level only [GH-HOOK], [GH-AGENT] |
| Copilot CLI | 1 | `.github/hooks/kyber-arbiter.json`, its own file (`preToolUse` and `postToolUse` on `task`, and `subagentStop` with no matcher for background returns) | `task` | The top-level `agentType` inside a subagent; a root agent's payload names no caller, so header inference (the conductor's agent-scoped guard makes the run-start check there) | `agent_type`, `prompt` | Unsupported (unverified): the custom-agent `model` is agent-level only [GH-HOOK], [GH-AGENT] |
| OpenCode | 1 | `.opencode/plugins/kyber-arbiter.ts` shim speaking the plugin envelope | `task` (before 2.2) or `subagent` (2.2.5) | Header inference from the marker | `args.subagent_type` or `args.agent`, `args.prompt` | Unsupported: the task tool documents no per-call model; model is agent config [OC-AGENT] |
| Pi | 2 | Owned extension file `.pi/extensions/kyber-arbiter.ts` speaking the plugin envelope (`before`/`after`, tool `Agent`) | `Agent` | Header inference from the marker | `args.subagent_type`, `args.prompt` | Unsupported (unverified): no core subagent tool or model field is documented [PI-EXT] |
| Codex | 2 | Owned block in the shared `.codex/hooks.json` (`PreToolUse`/`PostToolUse` matcher groups) | `spawn_agent` (also matched as `Agent`, under any namespace prefix) | Header inference from the marker | `tool_input.agent_type`, `tool_input.message`; returns pair by `tool_use_id` | Unsupported (unverified): no `spawn_agent` model parameter is documented [CX-HOOK], [CX-SUB] |
| Cursor | 2 | Owned entries in the shared `.cursor/hooks.json` (`preToolUse`/`postToolUse`, `failClosed: true`) | `Task` | Header inference from the marker | `tool_input.prompt`; `tool_input.subagent_type` is undocumented, so when absent the rules answer `undecidable`. Returns pair by `tool_use_id` | Unsupported (unverified): whether `updated_input` applies to `Task` is undocumented [CU-SUB], [CU-HOOK] |
| Kilo | 3 | The `.kilo/plugin/kyber-arbiter.ts` shim speaking the plugin envelope | `task` | Header inference from the marker | `args.subagent_type`, `args.prompt`; returns pair by `callID` | Unsupported (unverified): the task tool documents no model [KI-SUB] |
| Antigravity | 3 | An owned top-level group `kyber-arbiter` in `.agents/hooks.json`, matching `^invoke_subagent$` | `invoke_subagent`; each element of `Subagents` is one dispatch | Header inference from the marker | `TypeName`, `Prompt`, as one flat `args` object (the shape a real agy call sends) or as the `Subagents` list; see [the Antigravity payload](#the-antigravity-payload-and-caller-rule). Deny writes `{decision: "deny", reason}`; every other answer on a pre-tool event writes `{decision: "allow"}`, never `{}`, which agy reports as a denial with an empty reason. An inserted prompt writes `{decision: "ask", overwrite: {...}}` | Unsupported: `invoke_subagent` has no model field; tier is per custom subagent [AG-SUB], [AG-HOOK] |
| Factory | 3 | An owned block in `.factory/hooks.json`, matcher groups at the top level with no `hooks` wrapper: the dispatch's `Task` groups, a `SubagentStop` group with no matcher (Factory runs `Task` in the background, so the worker report arrives at stop, not at `PostToolUse`), and the worker guard's `PreToolUse` group matching every tool, second `PostToolUse` on `Task`, and matcher-less `SessionStart` and `SessionEnd` groups; unless shadowed (below) | `Task` | Header inference from the marker | `tool_input.subagent_type`, `tool_input.prompt`; returns pair by `pair-digest` | Unsupported: the docs say the caller cannot choose a model for a single call [FA-DROID], [FA-HOOK] |
| Devin | 3 | An owned block in `.devin/hooks.v1.json` (the Claude Code format), matching `^run_subagent$` | `run_subagent` | Header inference from the marker | `tool_input.profile`, `tool_input.prompt`; returns pair by `pair-digest` | Unsupported (unverified): the `run_subagent` schema documents no model [DV-HOOK], [DV-LOG] |
| CommandCode | after 3 | The owned mod `.commandcode/mods/kyber-arbiter.ts` speaking the plugin envelope (`hooks.beforeToolCall`, filtered to `toolName === 'agent'`) | `agent` — the name the live payload carries; the mods reference calls the delegation tool `task` | Header inference from the marker: no caller field exists and no `--caller` is passed, so the ledger records `unidentified` | `args.subagent_type`, `args.prompt` | Unsupported (unverified): `model` is agent-level in `cmd.addAgent`'s definition, not a dispatch input [CM-MOD] |
| Warp, ZCode | 3 | No hooks: the MCP fallback | — | Asserted by the caller in `arbiter_evaluate_agent_dispatch_or_return` | — | Not applicable: no hooks |

Notes on the table:

On Claude and Copilot in VS Code the caller is trusted, so gating does not depend on the
marker — though Squad agents still write `KYBER-ARBITER: true` on every hooked dispatch,
and `audit` reports a missing one. Hooks render at user scope by default (recording installed
targets in `arbiter.global.targets`), or at project scope when `--project` is passed and
`arbiter.enabled: true`. The dispatch hook that inserts a worker's task prompt does not need the Arbiter: Squad
writes it at project and user scope for every harness that has hooks, with the Arbiter off too
([below](#an-install-with-the-arbiter-off)). At runtime the global hook's behaviour depends on the harness and the project's
configuration, as set out in [the user-level Claude hook](#the-user-level-claude-hook) below. Trust gates
(Claude's workspace dialog, VS Code's trusted workspace plus `chat.useHooks`) are surfaced at install
time — see the [runbook](runbook.md) and [Squad onboarding](../kyber-squad/onboarding.md).

On the Copilot CLI target post-dispatch outcomes are advisory only: `Deny`,
`PostBlock` and `PostAnnotation` all render as `additionalContext`, so a post-dispatch
finding is surfaced as context rather than enforced. Pre-dispatch denies still block.

Copilot CLI runs a `task` in the background when the dispatch asks for `mode: "background"`, and it can
move a synchronous one there while the agent is still working. Either way the tool returns at once with
only the agent's id ("Agent started in background with agent_id: …", "Agent moved to background
(agent_id: …)"). That result is not the worker's return, so `postToolUse` records nothing for it: the
hook stores the agent id beside the dispatch's pre event under the arbiter directory's `background/`
folder, with the dispatch prompt as executed, for a week. The return is the `subagentStop` event Copilot
fires at the end of each of the agent's turns, which carries the agent id and the full final response.
The hook file registers it with no matcher, since the event has no tool. The hook records that response
as the post event paired to the stored pre event and runs the return rules on it, exactly as for a
synchronous return. A later turn of the same agent (a rework the conductor sends with `write_agent`)
fires `subagentStop` again and records a new return for the same task; the same response delivered twice
is recorded once. A synchronous dispatch also fires `subagentStop`, before its `postToolUse`: its agent
was never stored, so the event records nothing and `postToolUse` stays the one source of that return.
Copilot runs no hook for the `read_agent` call that delivers a background result to the conductor, so
that call cannot be the return.

A note or escalation on a background return reaches the conductor two ways. The `subagentStop` answer
sets `modifiedResponse` to the agent's response with the note appended, which Copilot documents as
replacing the response the parent reads; this delivery has not been confirmed on a live run. The note is
therefore also kept, and the dispatching agent's next `task` `postToolUse` in the same session carries
it once as `additionalContext`.

### An install with the Arbiter off

`kyber-weave squad install` writes the dispatch hook for every harness that has hooks, at project and at user scope,
whether or not the Arbiter is enabled, because a worker needs its task prompt either way. With the Arbiter off:

- The hook or plugin runs `kyber-weave-arbiter hook` on the call that starts a helper, before and after it. It inserts
  the prompt and evaluates no rule. The Copilot hook file also registers `subagentStop`. The OpenCode and Kilo plugins
  see every tool call and start the program only for a call that starts a helper.
- The worker guard, the other file guards and the conductor guard are left out. They are Arbiter actions, and some of
  them run on every tool call.
- `arbiter doctor` and `arbiter status` do not count a user-level hook as a gate while it carries no worker guard and
  the user configuration leaves the Arbiter off, and do not report it as missing from `arbiter.global.targets`.
- To turn the Arbiter on for a harness, run `kyber-weave arbiter install --target <token>`. It adds the guards and the
  return checks and, at user scope, lists the harness in `arbiter.global.targets`. Setting `arbiter.enabled: true` by
  hand makes the installed hook judge the dispatch call, but adds neither.
- The hook needs `kyber-weave-arbiter` on `PATH`. A harness that fails closed, Copilot and Cursor among them, refuses
  to start a helper when the program is missing. `kyber-weave squad doctor` probes it (`KW-ARB-BIN-001`).
- Some harnesses skip a hook until it is trusted, so `squad install` and `squad update` print the
  [trust steps](runbook.md#trust-steps) either way.
- Factory reads `.factory/hooks.json` instead of the `hooks` key in `.factory/settings.json`. Where that key holds the
  user's own hooks and `hooks.json` does not exist, Squad writes no Factory hook and records
  `settings-hooks-shadowed`.
- `kyber-weave update` refreshes the harnesses in `arbiter.global.targets`, and each user-level plugin or hook file the
  global Squad receipt owns. A block in a shared hook file is refreshed by `squad update`. For an unlisted Copilot,
  update never adds the worker guard.
- The global Squad receipt owns what it wrote, so `squad uninstall` removes it.
- `squad doctor` and the gating report count a user-level plugin when the global Squad receipt lists it and the file is
  there. They do not read the plugin's code, so a plugin written by hand does not count, and one edited after Squad
  wrote it still does. A shared hook file is read by event, matcher and command.

### Uninstall keeps prompt insertion

`arbiter uninstall` removes the Arbiter's own artifacts and keeps every dispatch hook and plugin, because they insert
the task prompt ([ADR 0099](../adr/0099-uninstalling-the-arbiter-keeps-the-prompt-insertion-hook.md)). It cuts the
worker and file guards out of the hook files it keeps.

| Scope | Kept | Deleted |
| --- | --- | --- |
| Project | the Copilot hook file, the Kilo, OpenCode, Pi and Command Code plugin files, and the Codex, Cursor, Factory, Devin and Antigravity hook blocks | the guard entries in those files, the Claude hook block, and the model targets files |
| Global | the same files and blocks under the harness's user folder, and the Claude hook block | the guard entries in those files, and the model targets files |

The target is added to `arbiter.disabled-targets` in the configuration of that scope. A global uninstall creates the
user configuration when there is none. A project with no configuration keeps no hook and gets no file: a project hook
cannot insert without one. For a listed target the dispatch hook only inserts, the worker guard refuses nothing, the
Copilot conductor guard says nothing, and `squad update` renders it as with the Arbiter off. `arbiter install` for the
target removes it from the list. A listing in the user configuration does not apply in a project that sets
`arbiter.enabled: true`, and the two guards ignore it where the project configuration cannot be read. Hooks in agent
files stay, silent, until the next `squad update`.

The table describes what the Squad receipt owns; a hook it does not own is left in place. Without a receipt the
Arbiter's hooks are deleted, except the global Copilot hook file, which only loses its worker guard entries.

### Dispatch delivery path

A worker learns its task from its dispatch. The task prompt reaches it one of two ways, chosen by
the harness:

- **rewrite**: the dispatch hook replaces the task-id line with the full prompt inside the
  dispatch call, before the worker starts. The worker reads no file, and the dispatching agent
  never holds the prompt text.
- **file**: the hook cannot rewrite the dispatch, so the prompt is written to
  `.agent_scratchpad/<task>/prompt.md` (untracked) and the dispatch names that file. The worker's
  first step is to read it.

A row reads `rewrite` only where the hook's adapter inserts the prompt in a field the harness applies,
and no row reads `rewrite` for an adapter that does not insert: the worker would then start with only a task
id. The shipped header-strip rewrite is the evidence wherever it runs today: the hook returns the dispatch
input with the routing headers removed, the worker starts from the returned input, and the dispatcher's
transcript keeps what it sent. Antigravity inserts through `overwrite`, whose merge replaces the whole
`Subagents` array, so it counts as a rewrite by the owner's decision; a live dispatch on 2026-11-19 confirmed the
harness applies it. Among the harnesses Kyber-Weave serves no adapter is left with
neither path.

| Harness | Path | Rewrite field and shape | Live check: worker got the replaced text, dispatcher transcript did not | When the hook is not trusted or not enabled | Source, read 2026-11-16 |
|---|---|---|---|---|---|
| Claude | rewrite | `hookSpecificOutput.updatedInput` replaces the whole tool input; only `prompt` changes | Shipped header strip | An untrusted workspace leaves the worker with the header lines; it runs `docs packet` for its task id | [CC-HOOK] |
| Copilot in VS Code | rewrite | `hookSpecificOutput.updatedInput.prompt` (Preview) | Shipped header strip | Without `chat.useHooks` or a trusted workspace the hook does not run; the worker runs `docs packet` | [GH-HOOK] |
| Copilot CLI | rewrite | `modifiedArgs.prompt` beside `permissionDecision: allow` | Shipped header strip | A missing hook file leaves the worker with the header lines; it runs `docs packet` | [GH-HOOK] |
| OpenCode | rewrite | `args`, the complete arguments object, which the 2.x shim assigns to `event.input` in its `ctx.tool.hook("execute.before")` callback | Passed 2026-11-19 on OpenCode 2.3.0, global shim: the `subagent` dispatch carried the header lines, the hook inserted the T30 prompt, the worker's prompt opened with `<task>` and held no `TASK:` line, and the dispatcher's tool call kept the header. Before this fix the 1.x-shaped shim registered nothing on 2.x, so no hook ran | The plugin shim absent leaves the worker with the header lines; it runs `docs packet` | [OC-AGENT] |
| Pi | rewrite | `args` in the plugin envelope | Passed 2026-11-19 on Pi 1.5.2 with the `@tintinweb/pi-subagents` `Agent` tool, global `~/.pi/agent/extensions/kyber-arbiter.ts`: the hook inserted the T30 prompt, the worker echoed `<task>` and `Task T30: …`, and the `after` envelope carried the inserted prompt. Before this fix the user-level hook deferred to a project extension that did not exist | The extension absent leaves the worker with the header lines; it runs `docs packet` | [PI-EXT] |
| Codex | rewrite | `hookSpecificOutput.updatedInput.message`, valid only with `allow` | Shipped header strip | A hook the user has not trusted is skipped; the worker runs `docs packet` | [CX-HOOK] |
| Cursor | rewrite | `updated_input.prompt`, riding on `allow` only | Passed 2026-11-19 on Cursor CLI 2026.11.19, global `~/.cursor/hooks.json`: the worker echoed `<task>` and `Task T30: …`, and `postToolUse` carried the inserted prompt, so `updated_input.prompt` is applied. The payload has no `cwd`, only `workspace_roots`; before this fix the user-level hook, which runs from `~/.cursor`, resolved the root to `~/.cursor` and judged the dispatch under the user config. A project `.cursor/hooks.json` hook judges and inserts at project scope | A `failClosed` hook that does not run leaves the worker with the header lines; it runs `docs packet` | [CU-HOOK] |
| Kilo | rewrite | `args` in the plugin envelope | Shipped header strip | The plugin shim absent leaves the worker with the header lines; it runs `docs packet` | [KI-SUB] |
| Antigravity | rewrite | `overwrite` replaces `toolCall.args` by a **shallow top-level merge**, so the insertion resends `Prompt` for the flat shape, or the whole `Subagents` array, every element kept and only its `Prompt` replaced, for the list shape. `decision` is required; the hook returns `decision: "ask"` so the user's approval prompt still applies, and never `auto_approve` | Passed 2026-11-19 on agy 1.5.12, global `~/.gemini/config/hooks.json`: the flat `invoke_subagent` dispatch carried the header lines, the hook answered `decision: ask` with `overwrite.Prompt`, the worker echoed `<task>` and `Task T30: …`, and the dispatcher's transcript held the header and the worker's reply only. `ask` passes under `-p --dangerously-skip-permissions`. Before this fix the user-level hook deferred to a project hook that did not exist | A project or global `hooks.json` that is absent or disabled means no hook; the worker runs `docs packet` | [AG-HOOK] |
| Factory | rewrite | `hookSpecificOutput.updatedInput.prompt`, with every `tool_input` field copied | Passed 2026-11-19 on droid 1.6.0, global `~/.factory/hooks.json`: the hook inserted the T30 prompt, `PostToolUse` showed the `Task` call ran with it, and a stub rewrite's code word came back from the worker. Before this fix the user-level hook deferred to a project hook that did not exist | A missing or disabled hook file leaves the worker with the header lines; it runs `docs packet` | [FA-HOOK] |
| Devin | rewrite | `hookSpecificOutput.updatedInput.prompt`, merged into the tool call | Shipped header strip | A missing hook file leaves the worker with the header lines; it runs `docs packet` | [DV-HOOK] |
| ZCode | file until the check passes | `hookSpecificOutput.updatedInput` is a full replacement of the tool input, re-validated against the tool schema | Not yet: project hooks are ignored by the harness and no Kyber-Weave hook is rendered; a user-scope hook also needs `hooks.enabled: true`. The check must show the worker received the replaced prompt and the dispatcher's transcript did not | The hook is absent or disabled: the worker runs `docs packet` | [ZC-HOOK], read 2026-11-16 |
| CommandCode | file until the rewrite check passes | `hooks.beforeToolCall` returns `input`, which rewrites the tool input the call executes with; rewrites chain across mods. The rendered mod maps an allow that carries `args` to `{input: args}` | Block only, shown 2026-11-26 at project and user scope. The rewrite is not yet observed: the check must still show the worker received the replaced prompt and the dispatcher's transcript did not | The mod is absent, disabled or the project untrusted: the worker runs `docs packet`. A headless `cmd -p` run loads no project mod unless it passes `--dangerously-skip-permissions` | [CM-MOD], read 2026-11-16; live check 2026-11-26 |
| Warp | file | No dispatch hook and no rewrite field in the repository's harness notes | Not applicable | Always the file path; the MCP fallback carries the dispatch | [WP-DOC], checked 2026-11-16 |

### KW skills in the dispatch prompt

The dispatch hook also lists KW skills (guidance an agent loads on demand; see
[the Squad architecture](../kyber-squad/architecture.md#13-kw-skills-the-on-demand-pool)).

- **The tag.** The skills are one `<kw-skills>` part, placed where the retired `<skills>` part was: after
  `<technology-rules>` and before `<standard>`. It opens with one fixed line: `These are Kyber-Weave skills, not
  harness skills. When a skill's description fits your work, load it by calling the kw-docs load_skill tool with its
  name; never load one through your harness's own skill tool.` Then one `- <name>: <description>` line per skill.
  `<kw-skills>` is in `DispatchPromptInsertion.ExpandedTags`, so a dispatch that already carries it is never
  expanded again; the retired `<skills>` tag is no longer in that list. The
  part is omitted when no skill is assigned.
- **The target.** `DispatchPromptQuery.Target` is the dispatched agent (`subagent_type`, or the harness's
  equivalent), and every adapter that rewrites a dispatch passes it to `DispatchPromptInsertion.Expand`. The prompt
  service uses it (`TaskPromptRequest.RoleAgent`) for the role lookup only: the developer-tier refusal still reads
  the request's `Agent` alone, so a named technology developer is not refused by a role lookup.
- **The label.** The hook fires for every dispatch of its harness, so a dispatch with no `TASK` or `TECHNOLOGY`
  header gets nothing unless its header block carries `KYBER-ARBITER`: another tool's dispatch, or a person's own,
  goes through as it was sent. The two headers are Squad's own, so either one is enough, except on Antigravity, which expands only a labelled
  dispatch, and on Copilot CLI for a dispatch that names no agent. A `TECHNOLOGY` value that can name no standards
  folder, such as a sentence, counts only with the label. What the Arbiter judges
  does not depend on this. An agent that holds `arbiter_evaluate_agent_dispatch_or_return` writes the label and
  headers too, so OpenCode, which has both that tool and the hook, judges its dispatch once through each.
- **Role-only insertion.** A dispatch with no `TASK` and no `TECHNOLOGY` header used to be left alone. When it
  names a target whose role has skills, the hook now puts a prompt made of the `<kw-skills>` part alone in front of
  the dispatch text, which stays unchanged below it. A role with no skills, a refusal or a build failure on a
  role-only query leaves the dispatch unchanged and is never a stop.
- **Budget.** The list is one cut unit, cut before any standard section. When it does not fit, the part reads
  `The KW skills list was left out: the prompt budget did not fit it. The last part names what was cut.` and the
  `<left-out>` part names `KW skills (<n> listed)`. The prompt stays inside the existing budget.

### The user-level Claude hook

The user-level hook (`--scope global`) and a project hook can both receive one Claude dispatch. For a
project that enables Arbiter, the user-level hook decides in this order:

```mermaid
flowchart TD
    A[Claude dispatch reaches the user-level hook] --> B{Project sets arbiter.enabled: false?}
    B -- yes --> D1[Defer: project opts out]
    B -- no --> C{Candidate project hook sources for this dispatch?}
    C -- none --> E[Claim global, evaluate under the project configuration]
    C -- some --> F{Project claim appears within 1.5 s?}
    F -- yes --> D2[Defer: claimed by the project hook]
    F -- no --> G[Claim global, evaluate under the project configuration]
```

- **Opt-out.** `arbiter.enabled: false` in the project config logs
  `deferred-to-project (project opts out: arbiter.enabled: false)`.
- **Evaluation.** Otherwise the decision runs under the project's configuration, logging
  `evaluating under the project configuration`. The ledger and the decision log go to
  `<project>/artifacts/arbiter/`, the same folder a project hook writes, so `arbiter audit` and `arbiter tune`
  see one run in one place. Provider resolution is the project's, then the user override.
- **Coverage is probed per dispatch.** `ClaudeHookCoverage` lists the candidate sources, the hook definitions
  that would fire for this event and tool: the project's `.claude/settings.json` and `settings.local.json`;
  the effective agent file for `agent_type`, the project agent when it exists, else the user agent; and each
  effective skill, where a personal skill shadows a project skill of the same name. A source counts only under
  the exact `PreToolUse` or `PostToolUse` key, with a matcher that matches the event's tool (`Agent` or `Task`
  for a dispatch, `SubagentHandback` for a background return), and a command that runs the project-scope hook.
  Read-guard matchers do not count.
- **One evaluation per dispatch.** Only the dispatch events claim: the tool `Agent` or `Task`, on `PreToolUse`
  or `PostToolUse`, and the `SubagentHandback` return on `PreToolUse` (claim suffix `.handback`). The claim is `artifacts/arbiter/claims/<id>.pre` (or `.post`), where `<id>` is the
  `tool_use_id` (or its SHA-256 when that id is not a plain token; an id over 256 characters is not claimed, so that dispatch is evaluated without a claim). The project hook writes `project` and
  yields only to an existing `global` claim, logging `Arbiter: dispatch already claimed by the global hook;
  not evaluated twice.` The user-level hook, when candidates exist, waits up to 1.5 s for a `project` claim and
  logs `deferred-to-project (claimed by <owner>; ...)` if one appears; otherwise it claims `global` and evaluates,
  naming the candidates that did not fire. With no candidates it claims and evaluates at once. A claim is
  written to a temporary file and moved into place, so a reader never sees one without its owner. A payload
  with no `tool_use_id` cannot be claimed, so the user-level hook evaluates it. Claim files older than 24 hours
  are removed, at most once an hour.
- **Failure to claim.** If the claims folder cannot be written, the hook logs a line and evaluates without a
  claim, so the dispatch can be evaluated twice in that case. The rule favours gating over skipping.
- **Main thread.** A main-thread payload carries no `agent_type`, so agent-file hooks never apply. A project
  skill hook gates only when that skill is the effective one and was invoked this session; otherwise the
  user-level hook evaluates.
- **Unmarked dispatches** keep their existing behaviour: an `Explore` dispatch passes through, and an
  unmarked `architect` dispatch is refused by `KW-ARB-PLANNER-001`. The user-level hook runs the same adapter
  and engine as a project hook, so the answer is the same.
- **Other harnesses** defer when the project enables Arbiter and carries a hook for them, logging
  `deferred-to-project (<harness>: no per-dispatch probe; the project's own <harness> hooks decide)`.
  Antigravity, OpenCode, Factory, Cursor, Pi, Command Code and Copilot defer only when the project carries its own
  hook for them
  (`ProjectDispatchHookProbe`: an Arbiter `PreToolUse` entry on `invoke_subagent` in `.agents/hooks.json`; on
  `Task` in `.factory/hooks.json`, or its `settings.json` `hooks` key when `hooks.json` is absent; a
  `preToolUse` entry on `Task` in `.cursor/hooks.json`; the shim `.opencode/plugins/kyber-arbiter.ts`,
  `.pi/extensions/kyber-arbiter.ts` or `.commandcode/mods/kyber-arbiter.ts`; for Copilot CLI a `preToolUse` entry
  on `task` in `.github/hooks/kyber-arbiter.json`, in the field named for the host's shell; or for Copilot in VS
  Code a `PreToolUse` entry in the frontmatter of the calling agent, `.github/agents/<agent>.agent.md`). A Copilot
  entry counts only when its command is exactly the line Kyber-Squad renders for the project; the other JSON harnesses
  accept any command that contains the hook call. Codex is read for a `PreToolUse` entry on `spawn_agent` in
  `.codex/hooks.json`, Devin for one on `run_subagent` in `.devin/hooks.v1.json`, and Kilo for the shim
  `.kilo/plugin/kyber-arbiter.ts`. Without one, the user-level hook inserts the task prompt without
  evaluating, as it does for a project that opts out, so the worker never starts with only the header lines.

The probe reads Claude Code's documented precedence (project sub-agents outrank user sub-agents; personal
skills outrank project skills). Two points are not documented and are the design's assumptions: that
`agent_type` is present for a sub-agent and under `--agent`, and that a skill's hooks are active only once it is
invoked. The claim keeps one evaluation whichever way those points fall. The rationale and rejected
alternatives are in [ADR 0070](../adr/0070-the-user-level-claude-hook-evaluates-unless-a-project-hook-covers-it.md).

Claude's user-level block is written under `hooks.PreToolUse`, `hooks.PostToolUse` and the
matcher-less `hooks.SubagentStop`. The stop entry runs the same Arbiter command with the same
timeout, and is what lets a dispatch whose return hook timed out stop holding its task's files. See
[Squad architecture](../kyber-squad/architecture.md) for the owned-block rule.

The architect's shell guard is not in this block. It is a `PreToolUse` entry with matcher `^(Bash|PowerShell)$`
in the architect's user-level agent file, and Claude Code runs a user-level sub-agent's frontmatter hooks without
the trust step while that sub-agent is active. A matcher in the user-level `settings.json` would start the hook
process for every shell call of every agent on the machine, and would fire twice beside a project agent-file hook.
In the agent file exactly one file's hooks fire, because a project sub-agent of the same name outranks the user
one. Rendering it there is an exception to the rule that user-scope agents carry no per-agent hooks
([ADR 0071](../adr/0071-the-arbiter-enforces-the-architect-shell-allowlist-on-claude.md)). The other exception is the
conductor guard in the Copilot conductor's user-level agent file.

### Per-dispatch model sources

The verdicts in the "Per-dispatch model" column cite these vendor pages. They were read on
2026-11-10 and carried into this guide from the savings design's research. They were not
re-read live for this revision, so a changed vendor page is a defect to record, not a silent edit.
The [dispatch delivery path](#dispatch-delivery-path) rows cite the same pages, re-read on
2026-11-16; [AG-HOOK] is where Antigravity documents the `overwrite` field.

- [CC-SUB] Claude Code subagents: https://code.claude.com/docs/en/sub-agents
- [CC-HOOK] Claude Code hooks: https://code.claude.com/docs/en/hooks
- [CX-HOOK] Codex hooks: https://learn.chatgpt.com/docs/hooks
- [CX-SUB] Codex subagents: https://learn.chatgpt.com/docs/agent-configuration/subagents
- [GH-HOOK] Copilot CLI hooks reference: https://docs.github.com/en/copilot/reference/copilot-cli-reference/cli-hooks-reference
- [GH-AGENT] Copilot custom agents configuration: https://docs.github.com/en/copilot/reference/custom-agents-configuration
- [CU-SUB] Cursor subagents: https://cursor.com/docs/context/subagents
- [CU-HOOK] Cursor hooks: https://cursor.com/docs/hooks
- [OC-AGENT] OpenCode agents: https://opencode.ai/docs/agents/
- [PI-EXT] Pi extensions: https://pi.dev/docs/latest/extensions
- [KI-SUB] Kilo custom subagents: https://kilo.ai/docs/customize/custom-subagents
- [AG-HOOK] Antigravity hooks: https://antigravity.google/docs/hooks
- [AG-SUB] Antigravity subagents: https://antigravity.google/docs/subagents
- [FA-DROID] Factory custom droids: https://docs.factory.com/cli/configuration/custom-droids
- [FA-HOOK] Factory hooks reference: https://docs.factory.com/reference/hooks-reference
- [DV-HOOK] Devin lifecycle hooks: https://docs.devin.ai/cli/extensibility/hooks/lifecycle-hooks
- [DV-LOG] Devin CLI changelog: https://docs.devin.ai/cli/changelog
- [ZC-HOOK] ZCode hooks, including `PreToolUse.updatedInput`: https://zcode.z.ai/en/docs/hooks
- [CM-MOD] CommandCode mods, including `hooks.beforeToolCall.input`: https://commandcode.ai/docs/mods
- [CM-HOOKS] CommandCode hooks, the tool matchers and the hook contract: https://commandcode.ai/docs/hooks
- [WP-DOC] Warp documentation: https://docs.warp.dev

### Delivery and caller notes

Phase 2 and Phase 3 targets, and Command Code, are project-wide hooks with no caller identity. They infer the caller from
the headers. An unmarked dispatch whose caller nothing names passes through, logged with
`caller: unidentified`, unless its target is a Squad agent: the embedded catalog is a machine fact, so the
dispatch is classified as `investigate` with no caller, and gating does not depend on the orchestrator
writing headers. With no headers, plan and task identity are unknown, so only the machine-fact rules
apply, and each allows a caller it cannot name: `KW-ARB-ROSTER-001` answers `no-roster` and
`KW-ARB-RUN-001` does not apply. Copilot CLI is the exception for callers: inside a subagent its payload
carries the calling agent's `agentType` at the top level, and the hook reads that as the harness caller.
So on Copilot CLI a dispatch with no caller is the root session's, and its dispatch to an implementation or
documentation agent is a `delegate` (its return `delegate.returned`) with or without headers
([ADR 0082](../adr/0082-the-decision-model-picks-task-agents-and-headerless-dispatches-are-delegations.md)).
Headers still win when present. Otherwise the plan is the one Ready or In-progress plan in the worktree
the dispatch names, and the task is a task id that plan holds, from a `TASK_ID:`, `TASK:` or `Task` label
at a line start or the one id named after `task` or `packet`. `delegation.identity` records `headers` or
`machine`. When no plan or no task resolves, the delegation rules answer at step 0 and allow
(`KW-ARB-PLAN-001` `unresolved`, `KW-ARB-SCOPE-001` `task-unknown`, `KW-ARB-PLANREAD-001` `not-a-task`,
`KW-ARB-GATE-REPORT-001` `not-a-task`, `KW-ARB-DIFF-001` `no-task`): a closeout, a delivery or a check is
rightly not a plan task. `arbiter audit` counts the decision-model evaluations and reports
`KW-ARB-AUDIT-006` when a configured model was never asked about dispatches to implementation agents.
A read looks only at the newest 8 MiB of the ledger and of the decision log; the hook stays quiet about older records, but `arbiter audit` reports `KW-ARB-AUDIT-007` and `arbiter tune` prints the same warning (a `truncated` key in `--json`) so a partial history is not read as a whole one. A log that exists but cannot be read fails both commands closed instead of reading as empty.

Caller inference from a planner target is one of those gates, and it applies only to a
marked dispatch or on a trusted harness (`claude`, `copilot-vscode`). So an unmarked
dispatch to a planner is evaluated on `factory` with no caller, never as the
conductor's (Antigravity passes an unmarked dispatch through untouched), and `KW-ARB-AUDIT-002` reports it. An unmarked dispatch that carries `PLAN_FILE:` or `TASK:`, or any header that
was rejected, still infers the conductor and stays gated. The cost is that a conductor which drops its marker goes
ungated on those harnesses. That is the accepted risk the Arbiter design records, and the
audit rule is how it is seen.

Delivery differs per harness. On Pi a `block` before the call returns
`{block: true, reason}`, stripped arguments are assigned onto the event input, and a
spawn error or non-zero status blocks; after the call a `block` appends the reason as
text content. On Codex a deny writes the `hookSpecificOutput` deny shape with the
envelope as the reason, and a strip writes `allow` with `updatedInput` carrying the
complete arguments with the routing headers removed from `message`. On Cursor every
invocation answers JSON — deny as `{permission: "deny", agent_message, user_message}`,
pass as `{permission: "allow"}`, strip as `{permission: "allow", updated_input}`, and
post-dispatch as `{additional_context}` (or `{}`) — because `failClosed` blocks when
there is no output.

On Codex, Copilot CLI and Cursor, post-dispatch denials are advisory only
(`additionalContext` on the first two, `additional_context` on Cursor): on Codex a `decision: block` would replace the sub-agent's
result, so every post-dispatch outcome — deny, block, or annotation — is delivered
as `hookSpecificOutput.additionalContext`. Pre-dispatch denies still block on all
three targets, and `arbiter doctor` prints an informational line for each.

Trust steps for the new targets are surfaced at install time: Codex needs a trusted
`.codex/` layer plus per-hook review through `/hooks` (every `squad update` that
changes the hook needs trust again, or the changed hook is skipped); Pi needs
project trust so that `.pi/extensions/` loads. Cursor's hooks carry no trust gate
today. See the [runbook](runbook.md) and
[Squad onboarding](../kyber-squad/onboarding.md).

### Claude hand-back

Claude observes background dispatches through a hand-back hook. Every agent a governed
dispatcher can target gets a frontmatter `PreToolUse` hook on `^SubagentHandback$`: it
records the return under the payload's `agent_id`, joined to the dispatch through the
`agentId` the dispatcher's `PostToolUse(Agent)` reports at the background launch, and then
runs the post-dispatch rules. The launch is saved to the same background-dispatch store Copilot CLI
uses (on `status: async_launched`), because every hook event runs in a fresh process and nothing
can be kept in memory between them. The hand-back looks that record up by session and agent id: a
record pairs the return with its own dispatch's pre event, evaluated like a foreground return of
that dispatch; no record records the return unpaired, still allowed, with a log line naming the
session id and agent id looked up. A foreground `completed` post for an agent with a saved launch
is recorded against that launch when no return is stored yet. Once the record holds a return, a
later `completed` post is not a second row. A non-allow outcome never denies the hand-back — it returns
`allow` with `updatedInput`, the complete input with the envelope or note appended to
`message`, so the dispatcher receives the outcome inside the hand-back. Foreground calls
keep the `PostToolUse` path, and a return observed by neither is reported by `audit` as an
unpaired event (`KW-ARB-AUDIT-003`).

The user-level settings block carries the same hand-back hook (`PreToolUse` on `^SubagentHandback$`), so a
background return is recorded in a project whose agents carry no hand-back hook of their own. It follows the
same claim rule as a dispatch: when an agent's own hand-back hook claims the return, the user-level hook defers.
A machine whose block predates this entry gets it on the next `kyber-weave arbiter install --target claude`.

A hand-back with no followed dispatch is kept, not only recorded: `IBackgroundDispatchStore.Keep` writes the
message in a sibling folder of the background store, keyed by session and agent id, and `Take` returns and removes
it, so a later `completed` post for a foreground dispatch whose result is only the delivery notice (see
[review seat files](#review-seat-files)) can record the real report, in a different hook process.

### Phase 3 notes

Per-harness notes:

- **Kilo** is a plugin harness like OpenCode: the rendered shim spawns the binary by argv,
  writes a `kyber-arbiter.plugin-event/v1` envelope, blocks by throwing, and strips the
  routing headers by assigning `output.args`. The target comes from `args.subagent_type`
  and the prompt from `args.prompt`; returns pair by `callID`. No trust gate is documented.
  Both harnesses' loaders read only the renderer's default export: OpenCode v2 accepts
  `{ id, setup }` while Kilo's fork accepts `{ id, server }`, so the shared generator
  parameterizes the default export by harness token (`ArbiterPluginShim.Render`) and
  keeps the named `KyberArbiter` export alongside it. A named-only render fails OpenCode
  v2's loader with `SchemaError` and the plugin silently never loads. OpenCode 2.x also ignores a hooks
  object returned from `setup`: the OpenCode shim registers `ctx.tool.hook("execute.before" | "execute.after")`,
  reads the call id from `event.id` and the arguments from `event.input`, and rewrites the call by assigning
  `event.input` (verified live on 2.3.0, 2026-11-19). Kilo keeps the 1.x hooks object. A global-scope shim
  resolves the repository from the harness directory only, taking the nearest `.kyber-weave/kyber-weave.yml` or
  `.git`: walking up from its own file under `~/.config` reached the user config in `~/.kyber-weave/` first.
- **Antigravity** sends one dispatch as a flat `toolCall.args` object (`TypeName`, `Prompt`, `Role`) and
  documents a `Subagents` list for several; the call is denied when any marked element
  escalates. It documents no input-rewrite field for `hooks.json`, so routing headers are
  not stripped — only documented fields are written. Because `PostToolUse` output is `{}`,
  the adapter declares returns unobservable (`harness.observes-returns` is false):
  `READY-001`'s completion check answers `returns-unobservable`,
  which allows and is logged, and the in-flight overlap check finds nothing because no
  dispatch ever closes — the other pre-dispatch gating (plan, scope, intent, ownership) is
  unaffected, and completion order is advisory there. The render records `arbiter-not-enforced` with
  `no-post-dispatch-feedback` for every rendered agent: post-dispatch outcomes are logged
  and reported by `audit`, never delivered back to the harness.
- **Factory** reads the `hooks` key of `.factory/settings.json` only while
  `.factory/hooks.json` is absent, so creating `hooks.json` would silently disable any
  hooks the user keeps in `settings.json`. When that shape is found the renderer drops its
  block and records `arbiter-not-enforced` with `settings-hooks-shadowed`, naming the fix:
  move the user's hooks into `.factory/hooks.json`, then run `squad update`. A strip writes
  `allow` with the complete `updatedInput` (every `tool_input` field copied, only `prompt`
  rewritten); no call id is documented, so returns pair by `pair-digest`. `Task` runs in the
  background by default, so `PostToolUse` fires at launch with no report and records nothing.
  The return is recorded on `SubagentStop`, which carries the report but names the task only
  by its description, so the adapter reads the target and prompt from the parent session's
  transcript. `SubagentStop` output reaches no conductor, so a non-allow outcome there is
  logged and reported by `audit`.
- **Devin** takes the target from `tool_input.profile` and the prompt from
  `tool_input.prompt`; when either is absent the dispatch is treated as unmarked and
  logged, so `audit` reports it. A strip writes `hookSpecificOutput.updatedInput:
  {prompt: …}`, which Devin merges into the arguments. Post-dispatch outcomes are logged
  and reported by `audit`, never delivered, so the render records `arbiter-not-enforced`
  with `no-post-dispatch-feedback` for every dispatcher agent.

On Factory, as on Codex, Copilot CLI and Cursor, post-dispatch denials are advisory only:
every post-dispatch outcome renders as `hookSpecificOutput.additionalContext`, so a
post-dispatch finding is surfaced as context rather than enforced. Pre-dispatch denies
still block. On Antigravity and Devin, post-dispatch outcomes are not delivered at all —
they are recorded and reported by `audit`. No trust gate is documented for any Phase 3
harness.

### The Antigravity payload and caller rule

The shape below is from two real Antigravity CLI (`agy`) `PreToolUse` payloads captured on 2026-11-18, not from the
task packet the first adapter was built on. The fixtures in `tests/KyberWeave.Application.Tests/Fixtures/arbiter-hooks/antigravity/`
carry both, and their README gives the provenance.

- **Event name.** `hookEventName` (camelCase). The adapter also accepts `hook_event_name`, which the older fixtures use.
- **Dispatch arguments.** `toolCall.args` is one flat object `{TypeName, Prompt, Role}`. The adapter still accepts the
  `Subagents` list that [AG-HOOK] documents, where each element is one dispatch.
- **Extra fields.** `cwd`, `artifactDirectoryPath`, `lastUserInput`, `transcriptPath`, `modelName`, and `toolCall.id`,
  which is the call id used to pair a post event with its pre event (the older `<conversationId>:<stepIdx>` is the fallback).
- **No caller.** Nothing in the payload names the agent that made the call, so the standard Antigravity agent's dispatch
  and the conductor's look the same apart from the prompt.

**Caller rule.** The hook acts only when the conductor or another Kyber Weave agent is working. Every Squad dispatch
starts with the `KYBER-ARBITER: true` marker header, so on Antigravity a dispatch whose prompt does not start with that
header comes from the standard agent and passes through untouched: an explicit allow, nothing recorded, no run-start or
roster rule applied, no log line. A marked dispatch is judged as on every other harness. With a `Subagents` list only
the marked elements are judged. A non-dispatch tool passes through the same way.

**Allow shape.** [AG-HOOK] gives `decision` as the one required field of a `PreToolUse` answer, and defines
`"allow"` as proceeding "delegating to the next hook or default policy"; only `auto_approve` skips the user's approval
prompt. An empty `{}` carries no decision, and agy turned it into "tool call denied by pre-tool hook:" with an empty
reason when the first adapter failed and wrote `{}` (seen in the agy log on the same day). So every pass-through,
disabled-Arbiter, deferred-to-project and fail-open answer on a pre-tool event writes `{"decision":"allow"}`. The allow
shape is taken from that documentation; it has not been run against a live agy.

**Post event.** `PostToolUse` has no `decision` field: [AG-HOOK] documents its output as `{}`, and the adapter writes `{}`.
It never blocks, records the return of a marked dispatch only, and treats an unparseable post event as an allow.

### Verified global-hook matrix

Research verified against vendor documentation governs the user-level global hook installation for each of the thirteen harnesses. Tiers distinguish enforced global hooks, project-only hooks, partial coverage, and MCP fallback (`kyber-weave-arbiter serve`).

| Harness | Global hook location (verified) | Owned artifact | Layers merge or override? | Block-on-dispatch / trust notes | Tier and group | Evidence |
|---|---|---|---|---|---|---|
| Claude Code | `~/.claude/settings.json` (user-owned settings) | owned marked block inside the user's settings file | project `.claude/settings.json` also runs, but waits on workspace trust | `preToolUse` deny: yes | enforced-global | [Claude settings](https://code.claude.com/docs/en/settings.md) · [Claude hooks](https://code.claude.com/docs/en/hooks.md) |
| Copilot CLI and Copilot in VS Code | `~/.copilot/hooks/kyber-arbiter.json` (or `$COPILOT_HOME/hooks`); JSON `version: 1` | owned file `~/.copilot/hooks/kyber-arbiter.json` | sources policy > user > project > plugins all run | `preToolUse` deny: yes; VS Code requires `chat.useHooks` and a trusted workspace (Preview). VS Code `runSubagent` tool dispatch unconfirmed by name → degraded `dispatch-unconfirmed` | enforced-global (CLI); enforced-global, degraded (VS Code) | [Copilot hooks reference](https://docs.github.com/en/copilot/reference/hooks-reference) · [VS Code agent hooks](https://code.visualstudio.com/docs/agent-customization/hooks) |
| Codex | `~/.codex/hooks.json` or `~/.codex/config.toml` | owned block in `~/.codex/hooks.json` | all sources load, none replaces | one-time user trust review required; `[features] hooks=false` disables; blocking applies to tool hooks | enforced-global | [Codex hooks](https://developers.openai.com/codex/hooks) |
| Cursor | `~/.cursor/hooks.json` | owned entries in `~/.cursor/hooks.json` | auto-reloads; global-vs-project precedence unstated | exit code 2 blocks; `preToolUse` supported | enforced-global | [Cursor hooks](https://cursor.com/docs/hooks) |
| Antigravity | `~/.gemini/config/hooks.json`; project `.agents/hooks.json` | owned group in `~/.gemini/config/hooks.json` | no merge policy documented | `PreToolUse` decision `deny` | enforced-global | [Antigravity hooks](https://antigravity.google/docs/hooks.md) |
| Factory | `~/.factory/hooks.json`; project `.factory/hooks.json` | owned block in `~/.factory/hooks.json` | `settings.json` `hooks` key read only if `hooks.json` is absent; existing renderer shadow handling preserved | per existing Factory hook renderer | enforced-global | [Factory hooks guide](https://docs.factory.ai/cli/configuration/hooks-guide) |
| Devin | `~/.config/devin/config.json` (also reads Claude-compatible config) | owned block in the Devin global config | all sources load | block via decision / exit 2 | enforced-global | [Devin hooks](https://docs.devin.ai/cli/extensibility/hooks/overview) |
| ZCode | global-only `~/.zcode/cli/config.json` with `hooks.enabled: true`; project hooks ignored | hooks are not rendered at project or global scope without manual harness flag enablement; falls back to `kyber-weave-arbiter serve` | n/a (global only) | `PreToolUse` deny: yes; hooks require manual `hooks.enabled: true` in harness config | fallback-only (degraded with fallback) | [ZCode hooks](https://zcode.z.ai/en/docs/hooks) |
| CommandCode | `~/.commandcode/mods/` (auto-loaded, user); `.commandcode/mods/` (project, trust-gated). Hooks in `~/.commandcode/settings.json` match only `shell`, `read`, `write` and `edit`, so they never see an `agent` dispatch | owned mod file `~/.commandcode/mods/kyber-arbiter.ts` (user) or `.commandcode/mods/kyber-arbiter.ts` (project), [ADR 0026 amendment](../adr/0026-kyber-utilities-owned-files-not-settings.md) | user-scope and project mods both load; a project's mods are trust-gated on first load, and the user-scope mod defers to a project that enables the Arbiter and carries its own mod | `beforeToolCall` returns `block`: yes — shown live at both scopes on 2026-11-26 for `toolName: "agent"`, with the caller recorded `unidentified` ([design check](#the-command-code-design-check-2026-11-26)) | enforced-global | [CommandCode settings](https://commandcode.ai/docs/settings) · [CommandCode hooks](https://commandcode.ai/docs/hooks) · [CommandCode mods](https://commandcode.ai/docs/mods) |
| OpenCode | `~/.config/opencode/plugins/` (auto-loaded) | owned plugin file `~/.config/opencode/plugins/kyber-arbiter.ts` (ADR 0026 amendment) | arrays merge, none replace | before-hook blocks by throwing; `task` dispatch unconfirmed by name → degraded `dispatch-unconfirmed` | enforced-global, degraded | [OpenCode plugins](https://opencode.ai/v2/docs/plugins) |
| Kilo | `~/.config/kilo/plugin/` (auto-registered) | owned plugin file `~/.config/kilo/plugin/kyber-arbiter.ts` (ADR 0026 amendment) | order: builtins > global config > global plugin dir > project config > project plugin dir | block by throwing; `KILO_PURE=1` skips external plugins; `task` dispatch unconfirmed → degraded `dispatch-unconfirmed` | enforced-global, degraded | [Kilo plugins](https://kilo.ai/docs/automate/extending/plugins) |
| Pi | `~/.pi/agent/extensions/` | owned extension file `~/.pi/agent/extensions/kyber-arbiter.ts` under `SquadGlobalRoots` (`~/.pi/agent`) rendered only from the Pi body (`spawnSync` + `pi.on`), never `ArbiterPluginShim` | n/a | extension loader (`loader.js:486`) requires bare-function default export; tier partial until block-on-dispatch is proven, MCP fallback otherwise | partial | [Pi coding agent](https://github.com/gotgenes/pi-coding-agent) |
| Warp | none — no hooks | nothing written; user registers `kyber-weave-arbiter serve` in `~/.warp/.mcp.json` | n/a | MCP fallback only | fallback-only | [Warp documentation](https://docs.warp.dev) |

### The Command Code design check (2026-11-26)

Command Code was classed `dispatch-unconfirmed` at both scopes on 2026-11-04 because
block-on-dispatch had not been shown and the design check owed for its two hook surfaces — the
hooks in `settings.json` against the hooks a mod registers — was never completed. This section
records that check and its outcome, and **supersedes** that classification. The check asks one
question: which surface the harness starts for an `agent` dispatch.

- **The `settings.json` hooks cannot gate a dispatch.** They are shell scripts selected by a
  tool matcher, and the documented matchers name four tools: `shell`, `read`, `write` and `edit`
  ([CM-HOOKS], read 2026-11-26). The `agent` tool is not among them, so no settings hook runs for
  a dispatch and none can deny or rewrite one. A hook written there would never fire for the one
  event the Arbiter has to judge.
- **A mod's `cmd.hooks` can.** `beforeToolCall` fires for every tool call, `agent` included, and
  its return can carry `block`, an `input` rewrite and `additionalContext` ([CM-MOD], read
  2026-11-26). That makes a mod — the owned file at `.commandcode/mods/kyber-arbiter.ts` (project)
  or `~/.commandcode/mods/kyber-arbiter.ts` (user) — the only surface that can gate a dispatch,
  and it is what `CommandCodeRenderer.RenderArbiterMod` writes.
- **Shown live on 2026-11-26, `cmd` 1.88.2.** The session recorded `tool_hook_blocked` for
  `toolName: "agent"` with `input.subagent_type` carrying the canonical agent name, at project
  scope and, from `~/.commandcode/mods/`, at user scope in a repository with no project
  configuration. The model received the Arbiter reason as the tool result and the worker never
  ran. In a repository that enables the Arbiter and carries the project mod, the user-scope mod
  defers to it — the one-evaluation split every user-level hook takes. The [mods
  reference](https://commandcode.ai/docs/mods) calls the delegation tool `task`; the live payload
  names it `agent`, and the mod filters on the observed name.
- **Caller identity is out of reach.** Neither the `beforeToolCall` arguments nor the payload
  names the agent that made the call, so the mod spawns the hook without `--caller` and the
  ledger records `caller: unidentified`. Gating does not depend on it: a dispatch to a Squad
  agent is classified from the embedded catalogue, which is a machine fact, so the roster and
  run rules still apply. No per-caller parity — the `--caller <agent>` line Claude's user-level
  hook carries — is claimed for Command Code.
- **Instance scope is not covered.** Command Code has no instance support, so its mod is
  rendered at project and user scope only; see the
  [Squad instance support matrix](../kyber-squad/onboarding.md#3-harness-instance-support-matrix).
- **Trust decides whether the mod runs.** A project's mods are trust-gated on first load: until
  the workspace is trusted the mod never loads and dispatches stay ungated, which is why install
  prints the step. User-scope mods load without a prompt. A headless `cmd -p` run loads no
  project mod at all unless it passes `--dangerously-skip-permissions`, the documented
  non-interactive opt-in.
- **A dispatch the hook cannot judge is blocked, never allowed.** A `kyber-weave-arbiter` that
  cannot be started, a hook that outruns the Arbiter's hook timeout, a non-zero exit and
  unparseable output all block the dispatch with a reason naming what failed, so an
  installation whose binary is missing stops dispatches loudly instead of passing them
  silently. Empty output is the one allow — the host's own answer when the Arbiter is
  switched off or the dispatch carries no marked target — and the mod passes it unchanged. The
  rendered body's contract tests pin each of these cases.

What this does not claim: that a rewritten prompt reaches the worker (the delivery path row
above still reads `file`), that the tool name is `task`, or that the caller is known.

### Install output table

`kyber-weave arbiter install` prints a structured table for every target:
- **Tier**: `enforced-global`, `enforced-project`, `partial`, or `fallback-only`.
- **Written path & artifact**: the exact filesystem path and artifact type (own file, owned block, plugin file, or nothing).
- **Reason & next step**: for unenforced or degraded targets, the reason code (`fallback-only`, `project-only`, `dispatch-unconfirmed`, `hooks-disabled-by-harness`) and actionable next step (e.g. register `kyber-weave-arbiter serve` in MCP config).
- **Off-switches & trust steps**: harness-side trust requirements (e.g. Codex `/hooks` trust review, `[features] hooks=false`; Kilo `KILO_PURE=1`; VS Code `chat.useHooks` and trusted workspace; ZCode `hooks.enabled: true`; Claude workspace trust dialog).

`--dry-run` prints the identical table with "would write" and makes zero changes on disk.

## The MCP fallback (`serve`)

`kyber-weave-arbiter serve --repo-root <root>` is a stdio MCP server carrying the fallback
for harnesses without hooks or with degraded dispatch (such as Warp, or ZCode at project
scope). Its server key is **`kw-arbiter`**
(`McpServerNames.Arbiter`), which is the name a client configuration declares and the name a
grant is built from; the executable and its argv are unchanged. Five tools:

- **`arbiter_evaluate_agent_dispatch_or_return(trigger, facts)`** — evaluates one event exactly as
  the hook would: the same facts, rules, ledger append and decision record, and the same allow,
  envelope or review note. The caller asserts the routing facts (`target`, `plan-file`, `task`,
  `prompt`, `lens`, `finding`, `phase`, `call-id`, `output`); the server derives the rest
  and records `caller-source: asserted`. The asserted `plan-file` is rendered as a
  `PLAN_FILE:` header, so the header rules and the raw-value fallback apply to it as they do
  to a hook dispatch. Because the gated agent makes the call, this path
  is advisory.
- **`arbiter_list_effective_rules_by_trigger(trigger?)`** — lists the rule catalogue; read-only
  and closed-world.
- **`arbiter_check_configuration_and_key_readiness()`** — reports the root, the rule-set hash,
  the rule count and the provider state, never the key; read-only and closed-world.
- **`arbiter_select_relevant_document_sections`** — the section selector for one repository markdown
  document (`KW-ARB-TRIM-001`); read-only.
- **`arbiter_classify_bot_review_comment`** — the bot-comment triage (`KW-ARB-COMMENT-001`), per
  comment or, with `summary: true`, per summary row. It writes a decision record for each call, and its JSON carries `shadow` and `wouldClass` beside `class`.

Every response leads with a provenance line naming the root it answered from; the root is
resolved from `--repo-root`, then `KYBER_WEAVE_REPO_ROOT`, then the working directory. The
conductor calls `arbiter_evaluate_agent_dispatch_or_return` before each dispatch and after each
return, and
code-reviewer calls it once before the lens fan-out and once before the refutation
fan-out. Holding `arbiter_evaluate_agent_dispatch_or_return` is the agent's signal to use the
fallback: the
`decision.query` capability is allowed only for the `orchestrator` and `reviewer` profiles
and denied for the other ten, and on Warp and ZCode an `allow` lowers to the
`kw-arbiter` server alone. The setup step — Squad writes no MCP configuration for
either target — is in the [runbook](runbook.md#the-mcp-fallback-warp-and-project-scope-zcode).

## Related

- [Runbook](runbook.md) — operating the Arbiter day to day
- [ADR 0053](../adr/0053-kyber-arbiter-three-step-decision-gates.md) — the decisions
- [ADR 0054](../adr/0054-squad-owned-blocks-in-shared-hook-files.md) — owned entries in shared hook files
- [Kyber-Squad architecture](../kyber-squad/architecture.md) — hook wiring per harness
- [Review council architecture](../code-review/architecture.md) — review triggers
- [Configuration](../configuration.md) — `arbiter:` and `applies-when`
