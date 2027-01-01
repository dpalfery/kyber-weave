---
id: plans/2027-01-01-context-size-from-tools
title: Store the Context Size Each Tool Reports for New Runs
doc-type: plan
status: archived
component: KyberDash
owner: dpalfery
last-reviewed: 2027-01-01
documentation-impact: extends-component
impact-components: [KyberDash]
task-file: none
---

# Store the Context Size Each Tool Reports for New Runs

Status: Completed

Date: 2027-01-01

Goal: a new run keeps the context size its own tool reported, turn by turn, with the name of the field it came from.

## Request

- **R1.** New runs receive the context size the tool itself reports. Old runs are not repaired.
- **R2.** One shared stored value, "context size plus where it came from", filled from a short list of known field
  names per tool. Nothing is built per model provider.
- **R3.** The size can change inside a session, so it is kept per turn and fullness uses the size of the same turn.
- **R4.** One test per tool, on a small synthetic sample, fails when a field is renamed.
- **R5.** Proof in an isolated home: per tool, how many recent runs get a size and from which field.

This is the first of three changes. The second reads the loaded size of a local model from LM Studio while a run is
live. The third adds the labelled lookup and makes the "Refresh model windows" button work. Neither is in this plan.

## Findings

Measured read-only on real files and a real store on 2027-01-01; only field names and numbers were read.

| Tool | Where the size is | In this change |
| --- | --- | --- |
| VS Code Copilot, telemetry | `copilot_chat.request.max_prompt_tokens` on chat spans | yes |
| VS Code Copilot, files | `modelConfiguration.contextSize` on the request, else `maxInputTokens` of the selected model | yes |
| Copilot CLI, files | `data.usage.maxPromptTokens` on `session.usage_record` (50 of 50 recent sessions with a reply) | yes |
| Copilot CLI, telemetry | no size attribute found in the installed package | no source |
| Codex, files | `model_context_window` in `token_count` and `task_started` (9 of 9 files) | yes |
| Cursor, files | `contextWindow`, parsed and then dropped | yes |
| Antigravity, status line | `context_window.context_window_size`, parsed and then dropped | yes, as declared |
| OpenCode, telemetry | `opencode.model.context_limit` is named in the plugin, and never filled | server side only |
| Pi | `contextWindow` in `models-store.json`, not in the session files | no, see Risks |
| Claude Code, Droid | nothing in transcripts or telemetry | no source |

On the machine measured, runs arrive by telemetry; the scheduled file import is off by default. A size that exists
only in a tool's files reaches a run only after those files are imported.

## Decisions

| ID | Decision | Options considered | Why |
| --- | --- | --- | --- |
| D1 | Store one row per turn in a new table `record_reported_context_window` (size, source). `source` is the native field name as text. | Reuse `record_declared_context_window`; an enum of sources | A reported size and a declared one rank differently (ADR 0030). A text source lets a later change add one without altering a table. |
| D2 | Add the table with `CREATE TABLE IF NOT EXISTS` and keep the schema version at 30. | Raise the schema version | The written rule says to raise it, but that deletes the store, including telemetry history that exists nowhere else. `record_source_claim` and `record_text_deletion` set the precedent. |
| D3 | Import checkpoints are not invalidated. | Re-read every file once | Old runs do not need repairing (R1). |
| D4 | A stored size reaches the analysis as `reported`. The existing public labels do not change. | A new label per tool | Pages and reports already treat `reported` as measured. |
| D5 | Fullness uses the size of the same turn. The session shows the size of its fullest turn. | First size in the session (today) | A session that moves from a 200K model to a 983K one would otherwise show a percentage no turn had. |
| D6 | A turn with no size of its own takes one reported in the same session for the same model. | Leave it on the session size | The same model in the same session is the same setting; 80 of 80 model-session pairs had one size. |
| D7 | A Copilot CLI reply takes the latest usage record of the same agent, and only when the model matches. | Join on the API call ids; latest in the session | The two ids never match (0 of 3,626). The agent rule matched the model in 3,626 of 3,626. A session-wide value leaks a subagent's size. |
| D8 | VS Code files: the size chosen for the request wins over the model's maximum. The maximum counts only when the selected model is the request's own, and never for the automatic choice. | The model's maximum | No recorded prompt exceeded the chosen size in 108 sessions that carry one. The automatic choice is a router: its maximum is not the size of the model that answered. |
| D9 | Antigravity's status line size is stored as declared. | Reported | ADR 0030 decision 1 names it as declared. |
| D10 | The size travels when a file copy of a turn merges into its telemetry copy. | Keep only the keeper's | A merge should not lose a size only one copy has. It works only for a tool stored under one name from both sources, see Risks. |

## Design harvest

| ID | Fact |
| --- | --- |
| H1 | `CollectedContextWindow(Tokens, Source)` on `CollectedRecordSignals.ReportedContextWindow`; positive size, non-empty source. |
| H2 | Table `record_reported_context_window(span_id, context_window, window_source)`, one optional row per record. |
| H3 | Telemetry field list `OtlpSpanNative.ReportedContextWindowKeys`; the first usable key wins and its name is the source. `ReadReportedContextWindow` is the one reader, used by live ingest (`CanonIngestPipeline`) and by the span mappers. |
| H4 | `CanonPricing.ContextLimitOf` picks the size of the fullest turn among those reported, then declared, then default. |
| H5 | `ContextTurn.ContextLimit` carries a turn's own size; `Headroom` and `Pressure` of the turn use it. |
| H6 | The compaction warning picks the turn with the highest fullness, not the most tokens. |
| H7 | The field list per tool, in the findings table above. |

## Tasks

1. **Store and hydrate the size.** `CollectedTypes`, `RelationalSchemaCatalog`, `LegacyTableReplacementMap`,
   `DefinedFieldList`, write and read statements, readers, `CanonRecordHydration`, the in-memory test store.
   Tests: round trip in `KyberDash.Data.Tests`, an existing store gains the table without losing rows, hydration.
2. **Fullness per turn.** `CanonPricing`, `CanonContextAnalysis`, `CanonFindings`, `CanonSessionProjectorEngine`,
   the latest-turn section of `KyberBridgeEngine`. Tests: a session with two sizes.
3. **Carry the size across the merge.** `TwinDeduplicator.DonorKeys`. Test: a file copy gives its size to a telemetry copy.
4. **Telemetry fields.** `OtlpSpanNative`, `OtlpSpanMapperCore`. Tests: Copilot and OpenCode spans.
5. **File fields.** Copilot CLI, Codex, Cursor, Antigravity, VS Code Copilot. One synthetic sample test each.
6. **Proof.** Import copies of real files into an isolated home; report counts per tool and source.

## Test plan

- New tests listed per task, in the existing test classes of each reader.
- `RelationalSchemaCatalogTests` and `SchemaVersionTests` after the schema change.
- The declared gates for every touched file.

## Documentation to update

- `docs/dash/architecture.md`, `docs/dash/field-register.md`, `docs/dash/telemetry-inventory.md`
- `docs/dash/runbook.md`: only if an operator step changes
- `docs/adr/`: a record for D1, D2 and D5, extending ADR 0030

## Risks

- **The OpenCode plugin cannot send its value yet.** Its source was deleted in
  [#612](https://github.com/dpalfery/kyber-weave/pull/612) and the install command writes nothing
  ([#696](https://github.com/dpalfery/kyber-weave/issues/696)). OpenCode 2 gives a plugin its model list, limits
  included, so the value is reachable once the plugin is restored. That is its own change.
- **Claude Code and Droid gain nothing here.** They stay unknown until the labelled lookup.
- **Pi is left out.** Its size is in a separate settings file, so it needs a second file per import and ranks as declared.
- **A tool can rename a field.** The per-tool tests pin our reading, not the tool's next release.
- **A Copilot CLI file alone gives a size but no fullness.** The importer does not read the prompt tokens the same
  usage record holds, so fullness appears only where a telemetry copy of the turn supplies them.
- **A session seen by telemetry and by a file under two names stops updating.** Copilot CLI (`copilot` and
  `copilot-cli`), VS Code Copilot (`copilot` and `copilot-vscode`), Codex (`codex` and `codex-cli`) and Antigravity (`antigravity` and `antigravity-cli`) are stored under
  a different name per source. Such a session gets one id per name, and no session row exists under either, so its last
  calculated version stays. Importing Copilot CLI files therefore gives a telemetry session no size: 0 of 59 in a copy
  of a real store. This was so before this change. Joining the two needs its own design.
- **VS Code Insiders files are not found.** The importer looks only in the stable edition's folder. Insiders
  telemetry is unaffected.
- **D2 departs from a written rule.** The pull request says so, for the reviewer to confirm.

## Completion summary

Every new turn keeps the context size its own tool reported, with the name of the field, and fullness compares a turn
with its own size. The live telemetry path, the session file readers and the analysis all use it.

Proof on copies of recent real files in an isolated home, 2027-01-01:

| Source | Turns | With a size | Sessions with fullness from it |
| --- | --- | --- | --- |
| Copilot CLI files | 1,040 | 1,040 | 0 of 40: the file's prompt tokens are not read |
| Codex files | 218 | 218 | 1 of 1 |
| VS Code Copilot files | 132 | 101 | 36 of 47 |
| Claude Code, Droid files | 2,881 | 0 | none: these tools report no size |

- Live telemetry is proven by a test that sends a Copilot and an OpenCode span through ingest, store and projection.
  Stored telemetry cannot be replayed, because the store keeps no raw attributes.
- Cursor and the Antigravity status line are proven by samples only: Cursor's live database could not be read, and the
  one status line snapshot is in no session with other data.
- Copilot CLI files over a copy of the real store: 6,811 of 6,811 file turns have a size, and 0 of 59 telemetry sessions
  gained one (Risks).
- Gates for the 34 changed code files pass, with 796 application and 79 domain tests. The storage, collector and importer
  groups of the data tests pass.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
|---|---|---|---|---|---|---|
| D1 | [ADR 0101 decision 1](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md#decision) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0101](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md) |
| D2 | [ADR 0101 decision 2](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md#decision) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0101](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md) |
| D3 | [ADR 0101 decision 2](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md#decision) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0101](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md) |
| D4 | [ADR 0101 decision 4](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md#decision), [architecture](../../dash/architecture.md#context-size-per-turn) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0101](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md) |
| D5 | [ADR 0101 decision 3](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md#decision), [architecture](../../dash/architecture.md#context-size-per-turn) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0101](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md) |
| D6 | [ADR 0101 decision 3](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md#decision), [architecture](../../dash/architecture.md#context-size-per-turn) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0101](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md) |
| D7 | [ADR 0101 decision 5](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md#decision), [telemetry inventory](../../dash/telemetry-inventory.md#where-each-tool-gets-its-context-size) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0101](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md) |
| D8 | [ADR 0101 decision 5](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md#decision), [telemetry inventory](../../dash/telemetry-inventory.md#where-each-tool-gets-its-context-size) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0101](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md) |
| D9 | [ADR 0101 decision 6](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md#decision), [telemetry inventory](../../dash/telemetry-inventory.md#where-each-tool-gets-its-context-size) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0101](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md) |
| D10 | [ADR 0101 decision 7](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md#decision), [architecture](../../dash/architecture.md#context-size-per-turn) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0101](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md) |
| H1 | [architecture](../../dash/architecture.md#context-size-per-turn) | extends-component | KyberDash | 2027-01-01 | archived | no ADR — ADR waiver: the type is the shape of decision 1 of ADR 0101, an implementation detail. |
| H2 | [ADR 0101 decision 1](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md#decision), [architecture](../../dash/architecture.md#context-size-per-turn) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0101](../../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md) |
| H3 | [architecture](../../dash/architecture.md#context-size-per-turn) | extends-component | KyberDash | 2027-01-01 | archived | no ADR — ADR waiver: a field list applies the source rule of ADR 0030 and changes with each tool release. |
| H4 | [architecture](../../dash/architecture.md#context-size-per-turn) | extends-component | KyberDash | 2027-01-01 | archived | no ADR — ADR waiver: applies decision 3 of ADR 0101, whose precedence is ADR 0030. |
| H5 | [architecture](../../dash/architecture.md#context-size-per-turn) | extends-component | KyberDash | 2027-01-01 | archived | no ADR — ADR waiver: applies decision 3 of ADR 0101. |
| H6 | [architecture](../../dash/architecture.md#context-size-per-turn) | extends-component | KyberDash | 2027-01-01 | archived | no ADR — ADR waiver: applies decision 3 of ADR 0101 to one finding. |
| H7 | [telemetry inventory](../../dash/telemetry-inventory.md#where-each-tool-gets-its-context-size), [field register](../../dash/field-register.md) | extends-component | KyberDash | 2027-01-01 | archived | no ADR — ADR waiver: a per-tool field list is reference data, not an architectural choice. |
