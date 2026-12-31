---
id: plans/2026-12-30-store-query-objects-writes
title: "Query objects: record writes"
doc-type: plan
status: archived
component: KyberDash
owner: dpalfery
last-reviewed: 2026-12-30
task-file: none
development-mode: test-first
documentation-impact: extends-component
impact-components:
  - KyberDash
---

# Query objects: record writes

Status: Completed
Date: 2026-12-30
Goal: Move every record write of the KyberDash store to query objects.

## Request

The owner, on 2026-12-30: "can we fix the security / sql injection", and then "All of it, six PRs". This is slice 3 of
the six in [Give every store query its own object](../../todo/store-query-objects.md).

- R1: `RecordWriter`, `RecordContentSql`, `RequestContentStore` and `StoreWriteMarker` build no SQL text.
- R2: Every write stores the same rows, in one transaction, and marks the same sessions stale.
- R3: Every value that was refused is still refused, with the same error code and message.
- R4: The writer contracts, stored data and database schema do not change.

## Decisions

| ID | Question | Answer / decision | Mitigating and supporting information | Status / approval provenance |
|---|---|---|---|---|
| D1 | One type per child table, or one type that takes a table name? | One type per table. | A table name cannot be a parameter, so a shared type would build SQL text. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |
| D2 | Where do the checks of a stored text go? | Into the property of the column, through `StoreValue`. The message names the table and column. | A caller cannot skip a check that the property makes. `SqlText` calls the same code for the stores that slices 4 and 5 move. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |
| D3 | What type does a property have for a value of a closed set, or a time? | The enum, or `DateTimeOffset`. `Bind` writes the stored form. | A misspelled word or a time in the wrong format does not build. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |
| D4 | Where are the statements of one write put together? | In static helpers per area: `RecordContentSql`, `RecordToolSql`, `IngestProblemSql` and `StoreWriteMarker`. | A class may use at most 95 types (CA1506), and the writes together have more than 80. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |

## Design harvest

| ID | Fact | Target component | Target doc type |
|---|---|---|---|
| H1 | Which `StoreValue` check a written column uses, and how to type a closed set and a time | KyberDash | coding-standard (`sqlite.standards.md`) |
| H2 | A write is one list of statements, put together by helpers and run in one transaction | KyberDash | architecture |

## Tasks

Paths are under `dash/server/KyberDash.Data/Repositories/`.

- [x] **T1: checks.** `StoreValue` gets the checks for text, non-empty text and finite numbers.
- [x] **T2: statement types.** One file per area in `Statements/`: sources, sessions, records, tool calls, content, problems, the
  write marker and request content.
- [x] **T3: the four files.** They add statements to a list instead of text to a batch.
- [x] **T4: tests.** Remove the four files from the list in `StoreStatementContractTests`, and give it a value for each enum and time.
- [x] **T5: documentation.** The sqlite standard, the architecture page and the todo.

## Test plan

| Test class | What it shows |
|---|---|
| `StoreStatementContractTests` | Each new statement prepares against the schema and binds each property's own value, in its stored form; the four files use no SQL text |
| `SqliteRelationalStoreWriteTests` | Each write stores the rows it did before and refuses what it did before |

## Risks

- **A row in the wrong column.** 94 statement types are new. The contract test gives each property its own value, and the
  old and new code were compared table by table.

## Out of scope

Projections, settings and the harness database reader: slices 4 to 6.

## Completion summary

The four files use statement types only. Three store files still use SQL text and are listed in `StoreStatementContractTests`.

Changes from the design:

- Three helpers are new: `RecordToolSql` and `IngestProblemSql`, for the limit in D4, and `ModelCallSql`, which holds the SQL that
  the reads of a model call share.
- The time of a problem stays text, although D3 asks for `DateTimeOffset`: its mapper already made the text, and it is stored
  unchanged.
- Reading the target of a request body binds its content buckets as one list, and one statement deletes them.

Checked:

- Old and new code ran the same 1,320 random steps into two empty stores: writes, replaced and deleted sources, problems, request
  bodies, and 153 writes with a value that must be refused. All table contents and all messages were equal after every 100 steps, and
  the marker and stale sessions after each of the first 120. The total time was the same.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
| --- | --- | --- | --- | --- | --- | --- |
| D1 | [Writing a store statement](../../standards/sqlite/sqlite.standards.md#writing-a-store-statement) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D2 | [Writing a store statement](../../standards/sqlite/sqlite.standards.md#writing-a-store-statement) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D3 | [Writing a store statement](../../standards/sqlite/sqlite.standards.md#writing-a-store-statement) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D4 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| H1 | [Writing a store statement](../../standards/sqlite/sqlite.standards.md#writing-a-store-statement) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| H2 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
