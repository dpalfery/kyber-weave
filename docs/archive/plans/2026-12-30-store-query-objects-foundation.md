---
id: plans/2026-12-30-store-query-objects-foundation
title: "Query objects: foundation"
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

# Query objects: foundation

Status: Completed
Date: 2026-12-30
Goal: Let the KyberDash store run a query from a typed object with fixed SQL, and prove it on three small classes.

## Request

The owner, on code scanning alert 329: a method that takes a SQL string is insecure by nature, because a later change
can put an injection path into it. Each query should have an object holding its defined set of validated values, and use the
parameter classes ADO.NET provides. The owner chose this over Entity Framework on 2026-12-30: "Plan the move to fixed SQL
plus built-in SQLite parameters; no new library".

This is slice 1 of six. The whole design is in [Give every store query its own object](../../todo/store-query-objects.md).

- R1: A query is an object whose SQL is fixed at compile time.
- R2: Its values are typed properties that validate on assignment and bind through `SqliteParameterCollection`.
- R3: No new package.
- R4: Results, stored data and the database schema do not change.

## Decisions

| ID | Question | Answer / decision | Mitigating and supporting information | Status / approval provenance |
|---|---|---|---|---|
| D1 | Where does the SQL live? | In a `[StoreSql]` attribute on the query object. | The compiler rejects runtime text there (`CS0182`, confirmed in a throwaway build). A `Sql` property would accept it. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |
| D2 | Shared base class or interface? | An interface, `IStoreStatement`, on sealed records. | `StoreCompositionTests` fails any store class that inherits from another product class ([ADR 0098](../../adr/0098-kyberdash-store-is-composed-from-single-owner-components.md)). | APPROVED by the owner with the six-slice delivery, 2026-12-30 |
| D3 | Remove quotes from values? | No. Validate and reject; never rewrite. | Differs from the owner's first description. A bound quote cannot change the SQL, and removing it alters searches and stored text. | APPROVED by the owner, 2026-12-30 |
| D4 | One pull request or six? | Six, one plan each. | About 350 statements across 14 store files and the harness reader. One pull request would be too large to review. | APPROVED by the owner, 2026-12-30 |
| D5 | How do old and new statements coexist? | `SqlStatement` implements `IStoreStatement` until slice 6 deletes it. | One transaction can hold both, so each slice ships alone. A test lists the files still allowed to build SQL text; a new one fails. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |
| D6 | How is a key list bound? | One JSON array parameter read with `json_each`. | The statement text stays fixed and the index is still used. The 240-key chunking is no longer needed for the converted reads. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |
| D7 | What about SQL that needs a table name? | Two sealed types that take catalog table definitions, never text, and build their own SQL. | They cannot use the attribute, so the SQL lookup names them. It throws for any other type without the attribute. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |
| D8 | What happens to alert 329? | It should close when this slice merges. That does not mean the move is finished. | The scanner rule flags today's code and not the new shape, checked with a local scan. The test in D5 tracks the rest. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |
| D9 | Change the SQLite rule? | Yes. KW-STD-SQL-005 would require one object per query, in place of one catalogue of constants per store, and drop its allowance for generated `IN` lists. | The owner approved the current wording. Without the change, the rule and the code disagree. | APPROVED by the owner, 2026-12-30 |
| D10 | How do tests run their own SQL? | They declare query objects in the test project. | Seven test calls pass raw text today. A raw-text type in product code would reopen the hole. | APPROVED by the owner with the six-slice delivery, 2026-12-30 |

## Design harvest

| ID | Fact | Target component | Target doc type |
|---|---|---|---|
| H1 | A store statement is an object with compile-time SQL and typed, validated values; why not a string or Entity Framework | KyberDash | adr |
| H2 | How to write a query object, and the two dedicated statement types | KyberDash | coding-standard (`sqlite.rules.md`, KW-STD-SQL-005) |
| H3 | The statement types in the store's component description | KyberDash | architecture |

## Tasks

Paths are under `dash/server/`. Write the named test first and see it fail.

- [x] **T1: the statement types.** Add `StoreSqlAttribute` and `IStoreStatement` to `KyberDash.Core/Repositories`, and make
  `SqlStatement` implement the interface. Add to `KyberDash.Data/Repositories`: `StoreStatementText` (returns a statement's
  SQL: from the attribute, cached per type, or from a sealed type named in D5 or D7; throws for any other) and `StoreValue` (the existing `SqlText` guards in a
  form a property can call).
  Test: new `StoreStatementContractTests`. Fails first because `IStoreStatement` does not exist.
- [x] **T2: the database takes statements.** `IStoreDatabase` gains `QueryRows<T>(IStoreStatement, Func<SqliteDataReader, T>)`,
  and its two execute methods and `IStoreTransactions.Execute` take `IReadOnlyList<IStoreStatement>`. `SqliteStoreDatabase`
  binds through `IStoreStatement.Bind`. Replace the suppression text that still says SQL is "literal-escaped", and
  remove the scanner suppression. Update `RecordingStoreDatabase` and `ScriptedStoreDatabase` to record the same text as today,
  and turn the tests' raw SQL into query objects.
  Tests: `StoreDatabaseParameterTests`, with its hostile-text case also run through a query object; `StoreCompositionTests`;
  `SharedSpanWriteParityTests`. The new case fails first because the database takes only strings.
- [x] **T3: `SessionFigureReader`.** Three keyed reads become query objects using one JSON key list. Read columns by name
  (KW-STD-SQL-006); they are read by position today.
  Tests: `SqliteRelationalStoreListAggregatesTests`, plus a new case with keys holding a quote, a backslash and non-ASCII text.
  The contract test's file list, without this file, fails first.
- [x] **T4: `StoredFieldsReader`.** Add the catalog table statement. It takes a catalog table definition and refuses one
  the catalog does not hold.
  Tests: `SqliteRelationalStoreReadTests`, plus a new case that an unlisted table throws, which fails first
  because the type does not exist.
- [x] **T5: `StoreLifecycle` and connection settings.** Fixed statements for the version probes, vacuum, checkpoint and
  settings; the generated-DDL statement for table creation. The journal size becomes literal text, and a test ties it to
  `WalSizeLimitBytes`.
  Tests: `StoreRebuildTests`, `SchemaVersionTests`, `SqliteRelationalStoreWriteTests`. The file list, without this file, fails first.
- [x] **T6: documentation.** Write the decision record, and update KW-STD-SQL-005 and the architecture page.

## Test plan

`StoreStatementContractTests` finds every statement type of the store with fixed SQL by reflection, so a later slice is covered without a new test. For
each one it checks that:

1. it has the SQL attribute, or is one of the sealed types D5 and D7 name;
2. the SQL prepares against an empty in-memory database created from the current schema;
3. the parameters it binds are exactly the ones its SQL names.

The same class holds the list of twelve store files that may still build SQL text after this slice. It fails when another file
does, and when a listed file no longer needs to be there.

```bash
dotnet build dash/server/KyberDash.sln -c Release
dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreStatementContractTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreDatabaseParameterTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SharedSpanWriteParityTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreListAggregatesTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreWriteTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreRebuildTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SchemaVersionTests"
dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsReadPathTests"
```

## Documentation to update

- `docs/adr/`: a new record at the next free number, and its index row
- `docs/standards/sqlite/sqlite.rules.md` and `docs/standards/sqlite/sqlite.standards.md`
- `docs/dash/architecture.md`

## Risks

- **Slower reads.** `json_each` changes how SQLite plans a keyed read. T3 compares `EXPLAIN QUERY PLAN` before and after; a
  lost index is fixed before the pull request opens.
- **Tests that match SQL text.** About ten test files compare recorded SQL. Expected text changes only where the statement
  changed on purpose; results stay the same.
- **A half-finished move.** The string method survives until slice 6. The file list stops the string path spreading, but the
  protection is partial until then.
- **Reopened alerts elsewhere.** GitHub ignores the scanner's own suppressions, so the harness reader's dismissed alert can
  reopen whenever its line moves. Slice 6 removes the cause.
- **Overlap.** No open pull request touched the store's folders on 2026-12-30. Check again before starting each slice.

## Out of scope

The other twelve store files that hold SQL, the harness database reader, any schema change, and Entity Framework.

## Completion summary

The store's database takes only statement objects. `SessionFigureReader`, `StoredFieldsReader` and `StoreLifecycle`, and
the database's own connection and transaction statements, have moved. Twelve store files still use SQL text and are listed in
`StoreStatementContractTests`.

Changes from the plan:

- `IStoreDatabase` lost its text method in this slice, not in slice 6. Reads that have not moved call a helper in its own
  namespace, so a file must import it to read with text. Writes that have not moved use `SqlBatch`, which needs no import.
  `SessionSpans` became the twelfth listed file; the first draft of this plan counted eleven.
- `StoreSqlAttribute` is internal to the data layer. `ArchitectureBoundaryTests` does not allow a public sealed class, and an
  attribute others can inherit from could make its text.
- `StoreValue` holds only the checks this slice uses. Later slices add theirs.

Checked:

- Old and new session reads returned the same rows on the owner's store of 925 sessions, with the index used and the same time.
- The scanner rule behind alert 329 flags the file on `main` and not the new one.
- A wrong parameter name, a missing attribute, an unlisted table, an accepted empty key and a new file using SQL text each
  failed a contract test.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
| --- | --- | --- | --- | --- | --- | --- |
| D1 | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D2 | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D3 | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D4 | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D5 | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D6 | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D7 | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D8 | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D9 | [sqlite rules](../../standards/sqlite/sqlite.rules.md) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D10 | [Writing a store statement](../../standards/sqlite/sqlite.standards.md#writing-a-store-statement) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| H1 | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| H2 | [Writing a store statement](../../standards/sqlite/sqlite.standards.md#writing-a-store-statement) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| H3 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
