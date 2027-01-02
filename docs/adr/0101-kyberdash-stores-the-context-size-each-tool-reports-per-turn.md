---
id: adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn
title: KyberDash stores the context size each tool reports, per turn, and compares each turn with its own
doc-type: adr
status: current
owner: dpalfery
last-reviewed: 2027-01-01
component: KyberDash
decided-by: []
supersedes: []
code-refs:
  - ReportedContextWindows
  - CollectedContextWindow
  - ContextTurn
---

# ADR 0101: KyberDash stores the context size each tool reports, per turn, and compares each turn with its own

## Status

Accepted, 2027-01-01. It extends [ADR 0030](0030-kyberdash-declared-context-window-provenance.md)
and replaces no part of it: a size is reported, then declared, then looked up ([ADR 0103](0103-kyberdash-looks-up-a-context-size-last-in-a-public-model-list.md) added that step), then unknown, and neither the report nor the
compaction warning works out a fullness from a default. Decision 4 of ADR 0030, no model catalog, was in force when
this record was written; ADR 0103 replaces it with a labelled lookup that ranks below a reported size.

## Context

ADR 0030 ranks a reported size first, but until now no importer stored a size that a tool wrote to its own files:
some read it and dropped it, others did not read it. A session whose tool did report its size still showed an unknown
window. The size can also change inside one session: a session that moves from a 200K model to a 983K one has no
single size, and one size for the whole session gives a percentage that no turn had.

## Decision

1. **A size a tool reports is one row per turn.** The table `record_reported_context_window` holds the size and
   `window_source`, the tool's own name for the field, as text. Copilot CLI's has its event in front
   (`session.usage_record:maxPromptTokens`). It is not the declared table, because a reported size and a declared one
   rank differently under ADR 0030. Text lets a later source be added without altering a table.
2. **The table is added with `CREATE TABLE IF NOT EXISTS`, and the schema version stays the same.** This departs from
   the written rule that a catalog change raises `RelationalStoreVersions.SchemaVersion`
   ([SQLite rules](../standards/sqlite/sqlite.rules.md#schema-changes)). A raise deletes `canon.db`, and with it the
   telemetry history that exists nowhere else. `record_source_claim` and `record_text_deletion` ([ADR 0018](0018-kyberdash-content-retention-purge.md))
   were added the same way. Only new runs gain a size. Import checkpoints are not invalidated, because old runs are
   not repaired.
3. **Fullness uses the size of its own turn, and the session shows the size of its fullest turn.** A turn that
   names no size takes the one size its model reported elsewhere in the same session, because the same model in the
   same session is the same setting. The compaction warning picks the turn with the highest fullness, not the most
   tokens.
4. **A stored size reaches the analysis as `reported`.** The public labels do not change.
5. **Where the size comes from is the tool's own field.** The field names are in the
   [field register](../dash/field-register.md) and the [telemetry inventory](../dash/telemetry-inventory.md).
   Two readings are rules, not lookups:
   - A Copilot CLI reply takes the latest usage record of the same agent, and only when the model matches, because
     the ids of the two never match and a session-wide value would leak a subagent's size.
   - For VS Code files, the size chosen for the request wins over the maximum of the model. The maximum counts only
     when the selected model is the request's own, and never for the automatic choice, which is a router. The file
     keeps only the last selection, so an earlier request of that model gets the maximum in force when the file was
     read. Decision 3 would give it the same one.
6. **Antigravity's status line size is stored as declared.** ADR 0030 decision 1 names it as declared.
7. **The size travels when a file copy of a turn merges into its telemetry copy.** Otherwise a size read from a
   file is lost for the runs that arrive by telemetry. The merge happens only for a tool stored under one name from
   both sources. No tool that writes its size to a file is stored that way today, so the rule helps none of them until the
   [known limit](../dash/architecture.md#sessions-seen-under-two-names) is removed.

## Alternatives rejected

- **Raise the schema version.** It follows the written rule, and it deletes the store.
- **Store the size in the declared table.** The two rank differently, and the reader could no longer tell them apart.
- **An enum of sources.** Each new source would alter a table.
- **Keep the size of the first turn for the session.** It is wrong for any session whose size changes.
- **Re-read every file once to repair old runs.** Old runs are not repaired.

## Consequences

- A tool that reports a size in its files gains fullness and the compaction warning for new runs.
- A tool that reports none stays unknown in the report and gets no compaction warning. The charts answer still
  carries figures worked out from the default, marked `default`.
- A Copilot CLI session known only from its file has sizes but no fullness, because the importer does not read the
  prompt tokens of the same record. Importing its files gives a telemetry session no size: see the
  [known limit](../dash/architecture.md#sessions-seen-under-two-names).
- Decision 2 is a departure from a written rule, for the reviewer to confirm. It fits only a new table: a change
  to a table that already exists still raises the version.

## Related

- [ADR 0030](0030-kyberdash-declared-context-window-provenance.md): the precedence this record keeps
- [ADR 0090](0090-kyberdash-relational-store.md): the catalog that holds the table
- [KyberDash architecture](../dash/architecture.md#context-size-per-turn): how the analysis uses the stored size
