---
id: adr/0096-one-lead-agent-picks-the-flow-and-plans-in-the-session
title: One lead agent picks the flow, plans in the session and delegates by judgement
doc-type: adr
status: current
owner: dpalfery
last-reviewed: 2026-12-27
component: KyberSquad
decided-by: []
code-refs:
  - TaskPromptService
  - PacketHostFacts
---

# ADR 0096: One lead agent picks the flow, plans in the session and delegates by judgement

## Status

Accepted, 2026-12-27. Ships as the experimental agent `kw-conductor-v4`. It changes nothing for `conductor` or
`kw-conductor`, which keep their own plan rules.

## Context

On the benchmark feature the team `conductor` cost 435 and 610 billing units in the two saved full runs. The
single-agent `kw-conductor` averaged about 165 (108 to 216) on the same model, GPT-6.2 Sol, over six runs. The
figures are the `aiUnits` in the `metrics.json` of runs `kyber`, `kyber-r3` and `kwconductor-r10` to `r15` of the
`conductor-hill-climb` comparison; those run folders stay on the owner's machine. Most of the difference is
handoffs: each one makes another agent read the same code again. `kw-conductor` still saves a full plan,
harvests it into the documentation and archives it, whatever the size of the request, and it handles only
features. A person also has to know which agent or skill fits a bug, a review comment or a spec.

## Decision

1. **One agent is both conductor and planner, on the session's model.** It has no planner to dispatch.
2. **It picks the flow from the request alone,** by an ordered list where the first match wins, before it
   reads code, loads a skill or starts a helper. It may fetch one named ticket. A flow the user names
   wins, except that a bug sent to planning goes to the bug skill.
3. **The plan is about one page and is not saved.** It holds the goal, constraints, acceptance criteria and a
   short checklist, with no code. It lives in the session and in the pull request description.
4. **It decides itself whether to code or delegate, and to how many helpers.** There is no fixed rule.
5. **A handoff names a technology on its first line and carries its own `<task>`.** The dispatch hook adds the
   gates, host rules and coding standard ([ADR 0085](0085-tasks-carry-a-difficulty-and-one-technology-and-a-hook-inserts-the-task-prompt.md)).
   The lead agent reads a standard only for code it writes itself.
6. **With a person present it shows the plan and waits; unattended it never stops for approval.**
7. **A formal spec stays a person's choice.** `kw-spec` writes one and `kw-plan-and-execute` runs it without
   planning it again.
8. **There is no code review.** The code is checked by the declared gates, the tests it runs and a reread of the
   request against evidence; it reads a helper's diff before accepting it, and starts no review
   agent, even where a repository's rules ask for one by change size, unless the user asks. In the benchmark
   the review council ran in both `kw-conductor-v4` runs on MAI Code 2; the one that finished used 167 units.
   This stands until the replacement code reviewer is ready.

## Alternatives rejected

- **Save the plan under the plan folder, as `kw-conductor` does.** A saved plan brings an index row, a
  harvest and an archive step, which cost more than the plan on a small change.
- **Let a decision model or a helper pick the flow.** An earlier attempt took about a minute and 100 units
  before any work began.
- **A fixed delegation rule, such as one helper per task.** It is wrong for small work, where the brief costs
  more than the edit, and for wide work, where helpers can run side by side.

- **Review a change by its size, as the repository's rules say.** The owner's finding is that a code review
  after the task has not been worth its cost; fast deterministic checks are.

## Consequences

- A defect the gates and tests cannot see reaches the draft pull request, where a person or a pull request
  reviewer has to find it.
- A plan is not searchable in the repository afterwards. Decisions that outlive the change belong in the
  canonical documents or a decision record, which the flow updates in the same pull request.
- The agent depends on the technology-only handoff carrying gates and host rules.
- VS Code gives a helper a built-in tool only when the lead agent lists it too
  ([ADR 0066](0066-the-copilot-conductor-holds-tools-a-hook-denies-it.md)), so the agent's Copilot-only profile,
  `root-fixer-copilot`, adds web reads for its research helpers. No other harness changes.
- It stays experimental until the benchmark compares its cost and quality with `kw-conductor`.
