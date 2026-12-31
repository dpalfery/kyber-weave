---
id: plans/2026-12-30-store-query-objects-projections
title: "Query objects: projections"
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

# Query objects: projections

Status: Completed
Date: 2026-12-30
Goal: Move every read and write of precomputed rows in the KyberDash store to query objects.

## Request

The owner, on 2026-12-30: "can we fix the security / sql injection", and then "All of it, six PRs". This is slice 4 of
the six in [Give every store query its own object](../../todo/store-query-objects.md).

- R1: `ProjectionStore` and `ProjectionWriteSql` build no SQL text.
- R2: Every read returns the rows it returned before, in the order its contract promises.
- R3: Every write stores the same rows in one transaction, and refuses what it refused before with the same message.
- R4: `IProjectionStore`, stored data and the database schema do not change.

## Decisions

| ID | Question | Answer / decision | Mitigating and supporting information | Status / approval provenance |
|---|---|---|---|---|
| D1 | How are the detail tables of a list of sessions read? | Read the headers first, then run one fixed statement per detail table by key list. | One set of detail statements serves one session, one harness and all sessions. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |
| D2 | Who reads whole precomputed sessions? | `SessionProjectionReader`, a new class behind the existing `ISessionProjectionReads`. `ProjectionStore` receives it. | `ProjectionStore` alone would use 117 types, and the limit is 95 (CA1506). | APPROVED by the owner with the six-slice delivery, 2026-12-30 |
| D3 | Are long key lists still split into groups of 240? | No. A key list is one JSON parameter, so one statement reads any number of keys. | The limit on bound variables no longer applies. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |
| D4 | What does a blank run or session filter of the command line report mean? | No filter, as in the rest of the report. | A statement refuses an empty id. Before, the findings part listed nothing while the totals covered everything. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |

## Design harvest

| ID | Fact | Target component | Target doc type |
|---|---|---|---|
| H1 | `SessionProjectionReader` reads whole precomputed sessions, headers first and then each detail table by key list | KyberDash | architecture |
| H2 | How to type a time that the caller already holds as stored text | KyberDash | coding-standard (`sqlite.standards.md`) |

## Tasks

Paths are under `dash/server/KyberDash.Data/Repositories/`.

- [x] **T1: statement types.** In `Statements/`: session headers, details and tree, runs, rollups, findings and predictions.
- [x] **T2: `ProjectionWriteSql`.** It adds statements to a list instead of text to a batch.
- [x] **T3: `ProjectionStore` and `SessionProjectionReader`.** Split the class and use the new statements.
- [x] **T4: `SqlText`.** Remove the helpers that nothing calls.
- [x] **T5: tests.** Remove the two files from the list in `StoreStatementContractTests`; a long key list is one read.
- [x] **T6: documentation.** The sqlite standard, the architecture page and the todo.

## Test plan

| Test class | What it shows |
|---|---|
| `StoreStatementContractTests` | Each new statement prepares against the schema and binds each property's own value; the two files use no SQL text |
| `SqliteRelationalStoreReadTests`, `SqliteRelationalStoreWriteTests` | Reads and writes behave as before |
| `SessionKeyedProjectionReadTests` | 700 keys are read in one statement |
| `ProjectionQueryBudgetTests` | The number of reads and their query plans stay within bounds |
| `ReportServiceTests` | A blank filter is ignored |

## Risks

- **A row in the wrong column.** 114 statement types are new. The contract test gives each property its own value, and the
  old and new code were compared table by table.

## Out of scope

Settings and the harness database reader: slices 5 and 6.

## Completion summary

Both files use statement types only. `OperationalStore` is the last store file that uses SQL text.

Checked:

- Old and new code ran the same 900 random writes into two empty stores, 381 of them with a value that must be refused. All
  messages, table contents and 2,400 reads were equal, and every projection table held rows.
- Old and new code ran 469 reads on two copies of a real 2.7 GB store. All results were equal except the order of one: the executions
  of more than 240 sessions now come in storage order instead of group by group. The contract promises no order, and its one
  caller puts them in a set. The total time was the same (5.1 and 5.2 seconds).

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
| --- | --- | --- | --- | --- | --- | --- |
| D1 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D2 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0098](../../adr/0098-kyberdash-store-is-composed-from-single-owner-components.md) |
| D3 | [Writing a store statement](../../standards/sqlite/sqlite.standards.md#writing-a-store-statement) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D4 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-30 | Documented | no ADR — ADR waiver: it makes one command agree with the rest of its report |
| H1 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| H2 | [Writing a store statement](../../standards/sqlite/sqlite.standards.md#writing-a-store-statement) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
