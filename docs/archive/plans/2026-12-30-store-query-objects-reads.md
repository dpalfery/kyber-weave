---
id: plans/2026-12-30-store-query-objects-reads
title: "Query objects: session and record reads"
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

# Query objects: session and record reads

Status: Completed
Date: 2026-12-30
Goal: Move every session and record read of the KyberDash store to query objects.

## Request

The owner, on 2026-12-30: "can we fix the security / sql injection", and then "All of it, six PRs". This is slice 2 of
the six in [Give every store query its own object](../../todo/store-query-objects.md).

- R1: `SessionRecordReader`, `RecordDetailReader`, `SessionSectionReader`, `SessionToolReader` and `SessionSpans` build no SQL text.
- R2: Every read returns the same rows in the same order, and no read starts to go through a whole table.
- R3: The reader contracts, stored data and database schema do not change.

## Decisions

| ID | Question | Answer / decision | Mitigating and supporting information | Status / approval provenance |
|---|---|---|---|---|
| D1 | Record reads take an optional span and an optional session. One type per combination? | No. `RecordScope` holds the combination, and one subquery yields the span ids for all of them. | One type per combination is four per table and 11 tables. Each branch of the subquery starts from an index, checked with 24 combinations on the owner's store. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |
| D2 | May any other statement hold an optional filter? | Yes, on rows a scope already narrows, unless the index alone answers it without the filter. | The filter then looks only at rows the statement reads anyway. Counting content parts is the exception and has two types. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |
| D3 | Keep reading keys in chunks of 240? | Not in these readers. | A key list is one parameter, so the size of the list no longer changes the statement. The projection store still chunks until slice 4. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |

## Design harvest

| ID | Fact | Target component | Target doc type |
|---|---|---|---|
| H1 | How to write a scoped read, an optional filter on scoped rows, and a page | KyberDash | coding-standard (`sqlite.standards.md`) |
| H2 | One statement serves every scope and any number of sessions | KyberDash | architecture |

## Tasks

Paths are under `dash/server/KyberDash.Data/Repositories/`.

- [x] **T1: shared pieces.** `RecordScope` and `PageWindow` in `Statements/`; the shared column lists and joins in `RecordColumnSql`
  become constants.
- [x] **T2: record reads.** `RecordStatements`, used by `SessionRecordReader`, `RecordDetailReader` and `SessionToolReader`.
- [x] **T3: the other reads.** Session, section, tool, span and detail statements, and the five readers on top of them.
- [x] **T4: tests.** Remove the five files from the list in `StoreStatementContractTests`.
- [x] **T5: documentation.** The sqlite standard, the architecture page and the todo.

## Test plan

| Test class | What it shows |
|---|---|
| `StoreStatementContractTests` | Each new statement prepares against the schema and binds exactly the parameters it names; a scope or page that is not valid is refused; the five files use no SQL text |
| `SqliteRelationalStoreReadTests` | Every read equals the in-memory store; `RecordReads_AnswerEveryScopeWithoutReadingAWholeTable` covers each scope and its plan |
| `SqliteRelationalStoreListAggregatesTests` | The sessions list runs the same number of statements for 5, 240 and 722 sessions |
| `ProjectionQueryBudgetTests` | Reading one session starts from that session's spans |

## Risks

- **A slower plan.** A scope that SQLite plans badly would read a whole table. The plan tests bind the parameters the way the store
  does, because SQLite plans a literal differently.

## Out of scope

Record writes, projections, settings and the harness database reader: slices 3 to 6.

## Completion summary

The five readers use statement types only. Seven store files still use SQL text and are listed in
`StoreStatementContractTests`.

Changes from the design:

- The query plan helper of the test database explained a copy of the statement with literal values. It now explains the statement
  with its parameters bound.
- `SectionSortOrder` answers whether an order is ascending. It no longer returns SQL text.

Checked:

- Old and new code gave the same answer to 1,023 reads on copies of the owner's store: ten sessions, every scope, both sort
  orders, several pages, and all sessions at once. The total time was the same.
- That comparison showed one slower read, the count of content parts, which is why it has two types (D2).

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
| --- | --- | --- | --- | --- | --- | --- |
| D1 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D2 | [Writing a store statement](../../standards/sqlite/sqlite.standards.md#writing-a-store-statement) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D3 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| H1 | [Writing a store statement](../../standards/sqlite/sqlite.standards.md#writing-a-store-statement) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| H2 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
