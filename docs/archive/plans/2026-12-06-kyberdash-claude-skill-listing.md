---
id: plans/2026-12-06-kyberdash-claude-skill-listing
title: KyberDash shows the skills a Claude Code session listed and invoked, per session and per turn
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

# KyberDash shows the skills a Claude Code session listed and invoked, per session and per turn

**Status:** Archived, 2026-12-06
**Date:** 2026-12-06
**Goal:** Serve and show the skills a session listed and invoked, for the session and for each turn, so issue #692 is done end to end with fixture tests.

## Request

GitHub issue #692, "KyberDash: Claude Code: read transcript skill listing and Skill-tool invocations". It is done when
skills listed and invoked are read from transcripts and shown per turn, with fixture tests.

**Already on main (PR #722), do not redo:** `ClaudeTranscriptMapper` reads skill listings from `skill_listing`
attachments and invocations from `Skill` tool calls and slash commands. Both are stored per record, in
`record_skill_listing` and `record_skill_invocation`. The skills section already shows listed skills beside invoked ones.

**Missing:** the rest of the path from the store to the screen.

- **R1.** The session summary serves the listed skill names. Today it never does, so the web "Skills listed" tile always
  reads "not measurable".
- **R2.** The skills section serves how many skills were listed and how many of those were never invoked, and the web
  headline states them. Today the route does not serve the counts, and the web parser and section component would drop them.
- **R3.** The turn content route serves the skills listed and invoked on that turn. The web type and the session
  drawer that reads it already exist, but the C# route does not serve the entry and the web parser drops it.
- **R4.** The turn page shows that entry.
- **R5.** A Claude Code transcript fixture proves it from mapper to served JSON.
- **R6.** KyberDash never estimates. An unmeasured value is absent or `{availability:'not_measurable', reason}`, never
  `0` or `[]`.

Out of scope: listing descriptions (not stored), skill token figures, invocation coverage, how mappers read transcripts,
and how the projection merges twin turns.

### Contracts

| Route | Served | Meaning |
|---|---|---|
| `GET /api/kyber/session/{id}/summary` | `summary.skills_listed`: array of names | Distinct names in listing order. Absent when the session stored no listing. |
| `GET /api/kyber/session/{id}/skills` | `listed_count`, `listed_uninvoked_count`: integers | Figures for the whole list, not the page. Both absent when the session stored no listing. |
| `GET /api/kyber/session/{id}/turn/{index}/content` | `skills: { listed: [{ name }], invoked: [name] }` | Either side, or the whole entry, can be `{availability:'not_measurable', reason}`. `[]` means measured, none on this turn. |

## Decisions

| ID | Question | Answer / decision | Mitigating and supporting information | Status / approval provenance |
|---|---|---|---|---|
| D1 | Where are a turn's skills served? | In the turn content route's `skills` entry, not as new turn-row fields. | The web type `KyberTurnSkillsEntry` and the session drawer already expect it, so one served field fixes the drawer and feeds the turn page. | autonomous: planner |
| D2 | What does a turn's `listed` mean? | The listing that arrived on that turn. It is not carried forward to later turns, and the UI wording must not imply "skills available". | The mapper stores a listing only on the turn it precedes. Carrying it forward would invent a per-turn fact. | autonomous: planner |
| D3 | How is the data read? | The summary's names join the existing summary read. A turn's skills get their own named, turn-scoped store read. The section counts come from rows the section already reads. | ADR 0091: a read whose result the caller filters or half-discards is a defect; a new need gets a new named read. | autonomous: ADR 0091 |
| D4 | When is a turn's side not measurable? | The whole entry: the session stored no listing and no invocation, or the read failed. `listed`: the session stored no listing, or some listing sits on a record that is not a projected turn. `invoked`: some invocation sits on a record that is not a projected turn, and that record is either a model call or names a skill that no projected turn of the session carries. | Reading only the turn's own record would serve a false `[]` when its transcript twin was merged away. In David's local store, 4 of the 5 Claude sessions with invocations also repeat skill names on non-turn telemetry records; every repeated name is also on a projected turn. Blocking on any such record would blank `invoked` for those 4 sessions. | Accepted: David, 2026-12-06 |
| D5 | Is `invoked` measured when a session has listings but no invocations? | Yes, `[]`. | The skills section already serves `0` invocations for the same session. | autonomous: low-confidence |
| D6 | What happens when the turn's skill read fails? | `skills` is not measurable with a reason, the failure is recorded as other failed session reads are, and the rest of the turn content is still served. | The turn's content was readable. | autonomous: planner |

## Design harvest

| ID | Target component | Target doc type | Section | Content to harvest |
|---|---|---|---|---|
| H1 | KyberDash | architecture | Skills view contract; session section routes | The three contracts above, including absent versus `[]`. |
| H2 | KyberDash | architecture | Skills view contract | The per-turn rules: D2, D4, D5 and D6. |
| H3 | KyberDash | architecture | Store reads | The new turn-scoped skill read and what it returns. |
| H4 | KyberDash | architecture | Web dashboard | The turn page shows the turn's listed and invoked skills. |

## Tasks

### T1: Serve the session's listed skills and listed counts

- Technology: csharp
- Capabilities: .NET application services, SQLite reads, xUnit tests
- Files: `dash/server/KyberDash.Application/KyberBridgeEngine.cs`, `dash/server/KyberDash.Contracts/Repositories/IRelationalStoreReader.cs`, `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.Reader.cs`, `dash/server.tests/KyberDash.Application.Tests/Fakes/InMemoryRelationalStore.cs`, `dash/server.tests/KyberDash.Application.Tests/Sessions/SessionSectionEndpointsTests.cs`, `dash/server.tests/KyberDash.Data.Tests/Repositories/SqliteRelationalStoreReadTests.cs`
- Covers: R1, R2 on the server, R6.
- Done when: a session with listings serves its distinct names in order and both counts; the counts stay the same when the page size is smaller than the list; a session with invocations but no listing serves none of the three keys; and the SQLite and in-memory stores agree.
- Trap: existing tests assert exactly which store reads the skills section makes. The counts need no new read.

### T2: Serve each turn's listed and invoked skills

- Technology: csharp
- Capabilities: .NET application services, SQLite reads, xUnit tests
- Depends on: T1
- Files: `dash/server/KyberDash.Application/KyberBridgeEngine.cs`, `dash/server/KyberDash.Contracts/Repositories/IRelationalStoreReader.cs`, `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.Reader.cs`, `dash/server.tests/KyberDash.Application.Tests/Fakes/InMemoryRelationalStore.cs`, `dash/server.tests/KyberDash.Application.Tests/Fakes/DelegatingRelationalStoreReader.cs`, `dash/server.tests/KyberDash.Application.Tests/Analytics/AnalyticsOperationsDetailTests.cs`, `dash/server.tests/KyberDash.Application.Tests/Analytics/AnalyticsReadPathTests.cs`, `dash/server.tests/KyberDash.Application.Tests/Sessions/SessionSectionEndpointsTests.cs`, `dash/server.tests/KyberDash.Data.Tests/Repositories/SqliteRelationalStoreReadTests.cs`
- Covers: R3 on the server, R6, D2 to D6.
- Done when: each turn serves only its own skills; a turn with none serves `[]`; and every not-measurable case in D4 and D6 serves its own plain reason. For D4, tests show that an unprojected model call blocks `invoked`, a non-turn record naming a skill no turn carries blocks it, and a non-turn record repeating a turn's skill does not. Both stores agree.
- Trap: a turn is a row in `session_turn`, not every record in the session.
- Trap: the two analytics test files hold private store readers that must also implement the new read.

### T3: Prove it from a Claude Code transcript fixture

- Technology: csharp
- Capabilities: .NET application services, xUnit tests
- Depends on: T2
- Files: `dash/server.tests/KyberDash.Application.Tests/Projection/ClaudeSkillListingAnalysisTests.cs`
- Covers: R5.
- Done when: a transcript with a listing and a `Skill` call, run through the real mapper and projection, serves the right skills from all three routes; and when the telemetry twin replaces the transcript turn, the turn's two sides read not measurable while the summary still serves the listed names.
- Start from: the transcript and twin fixtures already in this test class.
- Trap: the twin case proves nothing unless the served turn really is the telemetry record, so check that too.

### T4: Show the listed counts and the turn's skills in the web dashboard

- Technology: typescript
- Capabilities: TypeScript web client, React components, Vitest tests
- Depends on: T1, T2
- Files: `dash/web/src/lib/kyberApi.ts`, `dash/web/src/lib/kyberApi.sections.test.ts`, `dash/web/src/lib/kyberApi.turn-route.test.ts`, `dash/web/src/components/session/SessionSkillsSection.tsx`, `dash/web/src/components/session/SessionSkillsSection.test.tsx`, `dash/web/src/components/TurnSkillsPanel.tsx`, `dash/web/src/components/TurnSkillsPanel.test.tsx`, `dash/web/src/pages/TurnDetail.tsx`, `dash/web/src/pages/TurnDetail.test.tsx`
- Covers: R2 and R3 on the web, R4, R6.
- Done when: the skills headline states the served counts, and still says so honestly when they are absent; the parser keeps a valid `skills` entry, leaves an absent one absent and rejects a malformed one; and the turn page shows the names, a clear "none on this turn" for `[]`, or the served reason, and shows nothing when the route served no entry.
- Trap: the web is display only. It does not count, sort or infer skills.
- Start from: `SkillsPanel.tsx`, which already has the headline and the helpers for not-measurable values. `TurnSkillsPanel` is a suggested new component.

## Test plan

Write each task's failing tests first, in the test files it lists. T1 and T2 cover the store reads (SQLite and in-memory
agreeing) and the routes, T3 the path from transcript to JSON, and T4 the parsers and each display state. Run only the
touched test classes and files while working, plus the dash typecheck, lint and reachability checks after T4. CI runs
the full suites. A live dashboard check is left to David.

## Documentation to update

- `docs/dash/architecture.md`: the route tables, the Skills view contract (including the known limit that says the
  listed counts and the turn entry are not served) and the web dashboard section.
- `docs/dash/telemetry-inventory.md`: the Claude Code row.
- `docs/todo/kyberdash-skills-view-follow-ups.md`: the item on the turn content `skills` entry.
- `docs/adr/0091-store-reads-are-shaped-by-their-consumer.md`: only if its list of named reads is meant to be complete.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
|---|---|---|---|---|---|---|
| D1 | [Skills view contract · Turn content](../../dash/architecture.md#skills-view-contract) | extends-component | KyberDash | 2026-12-06 | Harvested | no ADR — ADR waiver: the turn `skills` entry follows ADR 0091's new-named-read rule, already cited by the architecture read-model register |
| D2 | [Skills view contract · Turn content](../../dash/architecture.md#skills-view-contract) | extends-component | KyberDash | 2026-12-06 | Harvested | no ADR — ADR waiver: a per-turn contract detail, recorded where the route is documented |
| D3 | [The read-model register](../../dash/architecture.md#the-read-model-register) | extends-component | KyberDash | 2026-12-06 | Harvested | [ADR 0091](../../adr/0091-store-reads-are-shaped-by-their-consumer.md) |
| D4 | [Skills view contract · Turn content](../../dash/architecture.md#skills-view-contract) | extends-component | KyberDash | 2026-12-06 | Harvested | no ADR — ADR waiver: the measurability rule is recorded at the route and accepted by the owner |
| D5 | [Skills view contract · Turn content](../../dash/architecture.md#skills-view-contract) | extends-component | KyberDash | 2026-12-06 | Harvested | no ADR — ADR waiver: a measurability detail recorded at the route |
| D6 | [Skills view contract · Turn content](../../dash/architecture.md#skills-view-contract) | extends-component | KyberDash | 2026-12-06 | Harvested | no ADR — ADR waiver: the fault-isolation convention is shared with every other section route and already documented |
| H1 | [Skills view contract · Turn content](../../dash/architecture.md#skills-view-contract) | extends-component | KyberDash | 2026-12-06 | Harvested | no ADR — ADR waiver: route contracts are recorded in the architecture document |
| H2 | [Skills view contract · Turn content](../../dash/architecture.md#skills-view-contract) | extends-component | KyberDash | 2026-12-06 | Harvested | no ADR — ADR waiver: per-turn measurability rules recorded at the route |
| H3 | [The read-model register](../../dash/architecture.md#the-read-model-register) | extends-component | KyberDash | 2026-12-06 | Harvested | [ADR 0091](../../adr/0091-store-reads-are-shaped-by-their-consumer.md) |
| H4 | [Skills view contract · Web](../../dash/architecture.md#skills-view-contract) | extends-component | KyberDash | 2026-12-06 | Harvested | no ADR — ADR waiver: the display-layer rule already governs the web; this records the panel's states |

## Risks

- **D4 was confirmed by David on 2026-12-06.** It assumes a non-turn record that repeats a turn's skill name is a second sighting
  of the same invocation. If it was a separate invocation, the turn it belongs to would miss it.
- **Merged twin turns.** When telemetry replaces a transcript turn that carried skills, the affected side reads not
  measurable for every turn in that session. Fixing that means storing which turn replaced which record, which is a
  projection change outside #692. Recommended as a follow-up issue.
- **D5.** For a harness that cannot record invocations, `[]` reads as "none" when the truth is "unknown". The skills
  section has the same limit today.
