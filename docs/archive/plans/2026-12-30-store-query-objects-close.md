---
id: plans/2026-12-30-store-query-objects-close
title: "Query objects: harness databases, and no more SQL text"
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

# Query objects: harness databases, and no more SQL text

Status: Completed
Date: 2026-12-30
Goal: Give each query of a harness's own database its own type, and delete every type and method that takes SQL text.

## Request

The owner, on 2026-12-30: "can we fix the security / sql injection", and then "All of it, six PRs". This is slice 6 of
the six in [Give every store query its own object](../todo/store-query-objects.md).

- R1: No method of KyberDash takes SQL text.
- R2: The Kilo, Warp, Cursor and Devin readers run the same queries and return the same rows.
- R3: Query names, limits, timeouts and problem codes do not change.
- R4: No `nosemgrep` comment is left in the KyberDash engine.

## Decisions

| ID | Question | Answer / decision | Mitigating and supporting information | Status / approval provenance |
|---|---|---|---|---|
| D1 | Do harness queries use `IStoreStatement`? | No. They implement `IHarnessQuery`, which also has a name. | Problem messages and the test fakes use the name. A store statement cannot run on a harness database by mistake. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |
| D2 | Does a harness query refuse an empty id? | No. It binds what the harness stored. | The ids come from a file that KyberDash does not own. Refusing one would end the read of the whole database. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |

## Design harvest

| ID | Fact | Target component | Target doc type |
|---|---|---|---|
| H1 | Each harness query is a type with fixed SQL, run on a database with the declared columns in a test | KyberDash | architecture |
| H2 | No method takes SQL text, and a test lists the files that set a command's text | KyberDash | rule |

## Tasks

Paths are under `dash/server/`.

- [x] **T1: harness query types.** `IHarnessQuery`, `HarnessSqlAttribute` and `HarnessQueryText` in `KyberDash.Data/Collector/`,
  and one `<harness>Queries.cs` file for each of the four harnesses.
- [x] **T2: `MicrosoftDataSqliteHarnessSource`.** One method makes every command. The code that numbered `?` markers is gone.
- [x] **T3: the text path.** Delete `SqlStatement`, `TextSqlQueries`, `HarnessSqliteQuery` and the list of allowed files.
- [x] **T4: tests.** The fakes and recorders match on the name of a query instead of its text.
- [x] **T5: documentation.** ADR 0100, the sqlite rules, the architecture page, and the todo to the archive.

## Test plan

| Test class | What it shows |
|---|---|
| `HarnessQueryContractTests` | Each query runs on a database with the declared columns, binds each property to the parameter of its name, and binds an empty value as it is |
| `MicrosoftDataSqliteHarnessSourceSqliteTests` | Limits, timeouts, fallbacks and a missing value behave as before |
| `StoreStatementContractTests` | Only the listed files set a command's text |

## Risks

- **A query changed while it moved.** The old and new readers were compared on copies of real databases, and the contract test runs every query.

## Out of scope

SQL outside KyberDash, such as the documentation analysis cache of the command line tool.

## Completion summary

No KyberDash method takes SQL text. Three lines set a command's text: one for the store, one for harness databases, and
one literal that checks at startup that SQLite reads JSON.

Checked:

- Old and new readers ran on copies of real Kilo, Cursor and Devin databases and on a generated Warp database. The column
  lists, conversation lists, problems and 433 exports were equal, and so was the time.
- Every real Devin session on that machine was skipped while listing, because Devin stores its dates as whole Unix
  seconds and the reader expected text. Its exports were compared by asking for each session directly. The reader now
  reads those numbers. Four of the five sessions imported at that time. The fifth, about 70 MB, was over the export
  limit, which was 64 MiB then. The limit is 128 MiB now, and all five fit.
- A query whose SQL names a value that it does not bind is still refused. The error is now the one of the SQLite library.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
| --- | --- | --- | --- | --- | --- | --- |
| D1 | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D2 | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| H1 | [The SQLite source reader](../../dash/architecture.md#the-sqlite-source-reader) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| H2 | [sqlite rules](../../standards/sqlite/sqlite.rules.md) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
