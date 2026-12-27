---
id: plans/2026-12-27-kw-bug-crusher
title: A short bug-hunting skill for a lead agent
doc-type: plan
status: draft
component: KyberSquad
owner: dpalfery
last-reviewed: 2026-12-27
task-file: none
documentation-impact: extends-component
impact-components:
  - KyberSquad
---

# A short bug-hunting skill for a lead agent

Status: In progress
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
- [ ] T4: the comparison with `bug-crusher`.

## Test plan

The classes named above, the renderer contract tests, and `skill validate`, `skill lint` and `skill scan` on the new folder.

## Documentation to update

- `docs/kyber-squad/architecture.md`, `docs/kyber-squad/README.md`, `docs/kyber-squad/worker-rule-map.md`
- `products/kyber-squad/README.md`

## Risks

A lead agent on a cheap model may judge a bug simpler than it is. The two-failed-fixes limit and the evidence block bound that cost.
