---
id: plans/2026-12-06-kyberdash-claude-subagent-lineage
title: KyberDash Claude Code subagent lineage — record the subagent instance on every subagent turn
doc-type: plan
status: archived
component: KyberDash
owner: dpalfery
last-reviewed: 2026-12-06
development-mode: test-first
documentation-impact: extends-component
impact-components:
  - KyberDash
---

# KyberDash Claude Code subagent lineage

Status: Completed
Date: 2026-12-06
Goal: Make Claude Code subagent transcripts link to their parent session end to end, including the subagent instance on each record.

## Request

- R1: Subagent transcripts (sidechain lines and `subagents/agent-*.jsonl` files) appear as children of their parent session in the API and UI.
- R2: `ClaudeTranscriptMapper` reports the subagent instance on subagent turns instead of `AgentInstanceId: null`.
- R3: Tests prove both; a value not reported stays not measured (no estimation).

## Decisions

| ID | Decision | Options considered | Why |
|----|----------|--------------------|-----|
| D1 | Parent link stays carried by the session key `<parent>#agent-<id>`; the projector derives `ParentSessionId` and `IsSubagent` from it. | Add a parent field to `CollectedSession`. | Already shipped and covered by `ClaudeContextCompositionTests` (sidechain and nested file); a second carrier would duplicate it. |
| D2 | Subagent turns set `AgentInstanceId = agent-<bareId>`; main-thread turns keep null; compact-boundary marker keeps precedence. | Leave null; use the full session key. | Matches the `agent-<id>` identity the transcript reports; no value is invented (agent-less sidechains use the existing `sidechain-<uuid>` id). |

## Design harvest

| ID | Fact |
|----|------|
| H1 | Claude subagent turn records carry `AgentInstanceId = agent-<bareId>` (from `agentId`, the `agent-*.jsonl` stem, or the agent-less sidechain run id); main-thread records carry none. |
| H2 | Parent linkage is the `#agent-` session key convention, resolved by `CanonSessionProjectorEngine.BuildStoredSessionProjection`. |

## Tasks

- T1: `ClaudeTranscriptMapper.ParseTurnGroup` sets the instance id via `ResolveSubagentInstanceId`. Test: `ClaudeTranscriptMapperTests.Map_IsolatesSidechainAndSubagentTranscriptsUnderParentSessionAndAgentId`.

## Test plan

`ClaudeTranscriptMapperTests` (touched); existing `ClaudeContextCompositionTests` already proves the projection parent link.

## Documentation to update

- `docs/dash/architecture.md` (Claude subagent identity paragraph).

## Risks

Compaction inside a subagent overrides the instance id with the compact-boundary marker (existing behaviour).

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
|----|-------------|----------------------|-------------------|---------------|--------|-----------------|
| D1 | [dash/architecture.md](../../dash/architecture.md#subagent-session-hierarchy-and-read-time-spend-rollups-adr-0038) (identity format bullet) | extends-component | KyberDash | 2026-12-06 | archived | no ADR — ADR waiver: applies the session-key convention already decided in ADR 0038; no new constraint |
| D2 | [dash/architecture.md](../../dash/architecture.md) (Claude v2 contract, `#agent-` isolation bullet) | extends-component | KyberDash | 2026-12-06 | archived | no ADR — ADR waiver: implementation detail of the Claude transcript mapper; reversible and no alternative architecture rejected |
| H1 | [dash/architecture.md](../../dash/architecture.md) (Claude v2 contract, `#agent-` isolation bullet) | extends-component | KyberDash | 2026-12-06 | archived | no ADR — ADR waiver: behavioural fact of an existing mapper |
| H2 | [dash/architecture.md](../../dash/architecture.md) (identity format bullet; cumulative Claude context projection bullet) | extends-component | KyberDash | 2026-12-06 | archived | no ADR — ADR waiver: restates ADR 0038 convention and existing projector behaviour |

## Completion summary

- T1 done: `ClaudeTranscriptMapper.ParseTurnGroup` sets `AgentInstanceId` through `ResolveSubagentInstanceId`.
- Tests: `ClaudeTranscriptMapperTests` 37 passed. Gates dash-format, dash-build and dash-unit all passed.
- The parent link (R1) needed no code change: the `#agent-` session key and `CanonSessionProjectorEngine.BuildStoredSessionProjection` already carried it, covered by `ClaudeContextCompositionTests`.
- Documentation: `docs/dash/architecture.md` now states the subagent instance id contract.
