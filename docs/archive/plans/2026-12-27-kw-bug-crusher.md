---
id: plans/2026-12-27-kw-bug-crusher
title: A short bug-hunting skill for a lead agent
doc-type: plan
status: archived
component: KyberSquad
owner: dpalfery
last-reviewed: 2026-12-27
task-file: none
documentation-impact: extends-component
impact-components:
  - KyberSquad
---

# A short bug-hunting skill for a lead agent

Status: Completed
Date: 2026-12-27
Goal: Let one lead agent fix a small bug cheaply, with a skill that teaches bug hunting and starts no other agent by default.

## Request

The `bug-crusher` workflow always starts a top-tier investigator and calls the architect when a fix touches a
second file. A one-line fix with a new test file pays for both.

- R1: One short skill, at most 750 words, with no plan file and no mandatory agent.
- R2: It moves up to planning only for an unknown cause, two failed fixes, or a security, data migration or public API change.
- R3: It keeps the rules that protect quality: no fix without a reproduction, no weakened test, no result without output, no full test suite.
- R4: The existing agents and the `bug-crusher` skill keep working unchanged.
- R5: It is compared with `bug-crusher` on past bugs before anything is retired.

## Decisions

| ID | Decision | Options considered | Why |
|---|---|---|---|
| D1 | The lead agent investigates and fixes by default; other agents are optional | Always an investigator first; always a developer agent | A hand-off makes another agent read the same code again |
| D2 | File count, a new file and a private signature change do not move a bug up | Keep the `bug-crusher` tripwires | They measure size, not risk |
| D3 | A test may change only when a written requirement proves it wrong; otherwise the result is `BLOCKED` | Always move up; let the agent decide | Protects tests without a planning round trip |
| D4 | A stored file that would stop reading or change meaning counts as a data migration | Only database schemas | Old installs break when that goes wrong |
| D5 | The skill ends in `FIXED`, `BLOCKED` or `TOO_LARGE` with one evidence block | A free-form report | The lead agent can plan from the block without investigating again |
| D6 | `bug-crusher` stays until the new skill has proved itself in regular use | Replace it in this change | A failed comparison must not leave users without a bug workflow |

## Design harvest

| ID | Fact | Target component | Target doc type |
|---|---|---|---|
| H1 | The result contract, the move-up triggers and what the loading agent owns | KyberSquad | architecture |

## Tasks

- [x] T1: the skill and its bundle entry. Tests: `SquadCanonicalContentTests`, `DeveloperAgentContentTests`, `SquadPackAndReleaseTests`.
- [x] T2: the full-suite ban in the prose rule catalog. Test: `ProseRuleCatalogTests`.
- [x] T3: the documentation below.
- [x] T4: the comparison with `bug-crusher`. Results are in the completion summary.

## Test plan

The classes named above, the renderer contract tests, and `skill validate`, `skill lint` and `skill scan` on the new folder.

## Documentation to update

- `docs/kyber-squad/architecture.md`, `docs/kyber-squad/README.md`, `docs/kyber-squad/worker-rule-map.md`
- `products/kyber-squad/README.md`

## Risks

A lead agent on a cheap model may judge a bug simpler than it is. The two-failed-fixes limit and the evidence block bound that cost.

## Completion summary

The skill is 720 words in one file, with no mandatory agent. It was compared with `bug-crusher` in GitHub Copilot CLI
on four past bugs and on one bug that was already fixed: 5 cases, 2 runs each per version, the same lead model
(`mai-code-2`). A fix passes only when the real fix's regression tests pass on it. For #533
only the two receipt tests could run, because the others call names that only the real fix has; reading the four diffs
showed the same identity rule as the real fix. Cost is in Copilot AI
units, measured up to the commit that holds the fix, so the documentation and closeout `bug-crusher` does afterwards is excluded.

| Bug | `kw-bug-crusher` | `bug-crusher` |
|---|---|---|
| Session content (#621) | 2 of 2 pass; 10 and 11 units; 3 and 5 min | 2 of 2 pass; 117 and 127 units; 10 and 13 min |
| Symbolic link size (#730) | 2 of 2 pass; 14 and 22 units; 6 and 6 min | 1 of 2 pass; 185 and 67 units; 27 and 12 min |
| Uninstall deletes too much (#754) | 0 of 2 pass; 21 and 55 units; 9 and 10 min | 0 of 2 pass; 107 and 110 units; 30 and 41 min |
| Second install fails (#533) | 2 of 2 pass; 12 and 31 units; 6 and 9 min | 2 of 2 pass; 213 and 101 units; 24 and 10 min |
| Already fixed | 0 of 2, then 2 of 2 with the final wording | 2 of 2 stopped correctly |

- **Cost.** On the first three bugs the median cost to the fix commit fell from 113 to 18 units (84% lower) and the
  median time from 20 to 6 minutes. Those medians include runs that failed the real tests; over
  passing runs only the cost fell from 127 to 12 units. The target was 50% lower cost.
- **Wording changed once.** The first wording edited a passing test's input until it failed and then fixed that. The
  final wording counts only the reported symptom, and both re-runs stopped with `BLOCKED` and changed nothing. The two
  re-runs of #754 did not improve. The other three bugs were not repeated on `mai-code-2` with the final wording.
- **Known weakness.** Every #754 run of both versions stopped the reported deletion but missed part of the real fix.
  All six miss the same wrong assumption in a sibling method, and five of the six also leave the Arbiter's own model
  file behind.
- **Cheap lead model.** With `mai-code-2-flash` and the final wording, 3 of 4 runs pass (#621 and #730, twice each) at
  1 to 3 units. The fourth fixes the reported symptom but omits a token count that the neighbouring branch returns.
- **Delegation.** One run told to hand the fix to `dev-medium` passed, and that agent loaded the C# and test standards.
- **No run moved up to planning**, so the `TOO_LARGE` path is untested in practice.
- **Limits of the measurement.** Two runs per case is a small sample. Runs shared one machine, and the shared .NET compiler
  server caused spurious build errors in five of the 20 main runs (four of `bug-crusher`, one of `kw-bug-crusher`). The
  first-round `bug-crusher` runs had none and still cost 5 to 18 times as much as the first-round `kw-bug-crusher`
  runs, so this does not explain the gap.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
| --- | --- | --- | --- | --- | --- | --- |
| D1 | [The `kw-bug-crusher` skill](../../kyber-squad/architecture.md#kw-bug-crusher-one-bug-in-the-lead-agents-own-session) | extends-component | KyberSquad | 2026-12-27 | Documented | no ADR — ADR waiver: a skill's default, changed by editing the skill. |
| D2 | [The `kw-bug-crusher` skill](../../kyber-squad/architecture.md#kw-bug-crusher-one-bug-in-the-lead-agents-own-session) | extends-component | KyberSquad | 2026-12-27 | Documented | no ADR — ADR waiver: a skill's trigger list, changed by editing the skill. |
| D3 | [The `kw-bug-crusher` skill](../../kyber-squad/architecture.md#kw-bug-crusher-one-bug-in-the-lead-agents-own-session) | extends-component | KyberSquad | 2026-12-27 | Documented | no ADR — ADR waiver: applies the existing rule against weakened tests. |
| D4 | [The `kw-bug-crusher` skill](../../kyber-squad/architecture.md#kw-bug-crusher-one-bug-in-the-lead-agents-own-session) | extends-component | KyberSquad | 2026-12-27 | Documented | no ADR — ADR waiver: clarifies one trigger. |
| D5 | [The `kw-bug-crusher` skill](../../kyber-squad/architecture.md#kw-bug-crusher-one-bug-in-the-lead-agents-own-session) | extends-component | KyberSquad | 2026-12-27 | Documented | no ADR — ADR waiver: the result contract is documented with the skill. |
| D6 | [The `kw-bug-crusher` skill](../../kyber-squad/architecture.md#kw-bug-crusher-one-bug-in-the-lead-agents-own-session) | extends-component | KyberSquad | 2026-12-27 | Documented | no ADR — ADR waiver: a rollout choice with no lasting constraint. |
| H1 | [The `kw-bug-crusher` skill](../../kyber-squad/architecture.md#kw-bug-crusher-one-bug-in-the-lead-agents-own-session) | extends-component | KyberSquad | 2026-12-27 | Documented | no ADR — ADR waiver: extends the existing architecture page. |
