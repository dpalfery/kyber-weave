---
id: plans/2026-12-30-store-query-objects-operational
title: "Query objects: settings and store state"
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

# Query objects: settings and store state

Status: Completed
Date: 2026-12-30
Goal: Move the settings, checkpoints, quarantine, caches and metrics of the KyberDash store to query objects.

## Request

The owner, on 2026-12-30: "can we fix the security / sql injection", and then "All of it, six PRs". This is slice 5 of
the six in [Give every store query its own object](../../todo/store-query-objects.md).

- R1: `OperationalStore` builds no SQL text, so no store class does.
- R2: Every read returns the rows it returned before, in the same order.
- R3: Every write stores the same rows in one transaction, and refuses what it refused before with the same message.
- R4: Every store class reads a column by its name, as KW-STD-SQL-006 requires.
- R5: Stored data and the database schema do not change, and neither does `IOperationalStore`, except that
  `ListIngestLog` becomes `ListIngestSourceTotals`.

## Decisions

| ID | Question | Answer / decision | Mitigating and supporting information | Status / approval provenance |
|---|---|---|---|---|
| D1 | How is an optional limit written? | `PageWindow.Of(limit, offset)` binds a limit of -1 when there is none. | SQLite reads a negative limit as no limit, so one statement serves a page and the whole list. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |
| D2 | Where is the range of an integer checked? | In the statement's property, with `StoreValue.PositiveInteger`, `NonNegativeInteger` or `IntegerInRange`. | The checks stood in the calling methods, where another caller could leave them out. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |
| D3 | Which class puts the writes together? | One static helper, `OperationalWriteSql`. | `OperationalStore` stays under the limit of 95 types (CA1506). | APPROVED by the owner with the six-slice delivery, 2026-12-30 |

## Design harvest

| ID | Fact | Target component | Target doc type |
|---|---|---|---|
| H1 | No store class uses SQL text; the text types remain only until slice 6 deletes them | KyberDash | architecture |

## Tasks

Paths are under `dash/server/KyberDash.Data/Repositories/`.

- [x] **T1: statement types.** Twelve files in `Statements/`, one per area.
- [x] **T2: `StoreValue` and `PageWindow`.** Checks for integers, and a window with an optional limit.
- [x] **T3: `OperationalWriteSql` and `OperationalStore`.** Build the writes in the helper and use the new statements.
- [x] **T4: `SqlText`.** Remove `SqlBatch` and the helpers that nothing calls.
- [x] **T5: column names.** The readers of sessions, records, tools and projections, and the two header columns both named
  `reason`.
- [x] **T6: tests.** No store file may read a column by a position written as a number or a sum. Only the listed product files may name the types that carry SQL text; a window without a limit; a setting out of range.
- [x] **T7: documentation.** The sqlite standard and rules, the architecture page and the todo.

## Test plan

| Test class | What it shows |
|---|---|
| `StoreStatementContractTests` | Each new statement prepares against the schema and binds each property's own value; only the listed product files name the types that carry SQL text; no store file reads a column by a position written as a number or a sum |
| `OperationalStoreTests` | Reads and writes agree with the in-memory store, and refused values are refused |

## Risks

- **A row in the wrong column.** 101 statement types are new. The contract test gives each property its own value, and the
  old and new code were compared table by table.

## Out of scope

The harness database reader and the deletion of the text types: slice 6.

## Completion summary

`OperationalStore` was the last store class with SQL text.

Checked:

- Old and new code ran the same 2,000 random writes into two empty stores, 547 of them with a value that must be refused. All
  messages, table contents and 3,700 reads were equal, and every table held rows during the run.
- Old and new code ran 1,333 reads on two copies of a real 2.7 GB store. All results and the total time were equal.
- One wording differs: the error for a negative limit or offset now names the argument itself.
- An empty text as an optional filter is now refused. It matched no row before. No product caller passes one.
- The coverage page needed one total per ingest source, and read the whole `ingest_log` for it. `ListIngestLog` is replaced by
  `ListIngestSourceTotals`, which lets SQLite add them up.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
| --- | --- | --- | --- | --- | --- | --- |
| D1 | [Writing a store statement](../../standards/sqlite/sqlite.standards.md#writing-a-store-statement) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D2 | [Writing a store statement](../../standards/sqlite/sqlite.standards.md#writing-a-store-statement) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D3 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0098](../../adr/0098-kyberdash-store-is-composed-from-single-owner-components.md) |
| H1 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
