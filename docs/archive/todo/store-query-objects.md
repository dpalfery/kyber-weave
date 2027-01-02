---
id: archive/todo/store-query-objects
title: Give every KyberDash store query its own object with fixed SQL and typed parameters
doc-type: todo
component: KyberDash
status: archived
owner: dpalfery
last-reviewed: 2026-12-30
documentation-impact: extends-component
impact-components: [KyberDash]
---

# Give every KyberDash store query its own object

Closed 2026-12-30. All six slices are delivered, and no KyberDash method takes SQL text. The text below is the design as
it was carried out.

**Bottom line:** the store's database methods accept any SQL string. Nothing unsafe reaches them today, but nothing
stops the next change from doing so. This design replaces the string with one object per query: the SQL is fixed at
compile time and the values are typed, validated properties bound through ADO.NET parameters.

This file is the design for the whole move. [The plan inventory](../../plans/README.md) allows one plan per pull request, so
each slice below becomes its own plan. The decision is
[ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md). The slices are:
[foundation](../plans/2026-12-30-store-query-objects-foundation.md),
[session and record reads](../plans/2026-12-30-store-query-objects-reads.md),
[record writes](../plans/2026-12-30-store-query-objects-writes.md),
[projections](../plans/2026-12-30-store-query-objects-projections.md),
[settings and store state](../plans/2026-12-30-store-query-objects-operational.md) and
[harness databases](../plans/2026-12-30-store-query-objects-close.md).

## Why now

- Code scanning alert 329 flags the line that hands a string to SQLite. A review of every caller on `main` at
  `4d8dcba31` found no injection path: values are bound, and table names and sort directions come from fixed lists.
- The same line was flagged and dismissed twice before (alerts 315 and 325). Each refactor that moves it opens a new alert.
- [KW-STD-SQL-005](../../standards/sqlite/sqlite.rules.md) requires one type per statement. No type that
  carries SQL text is left. This work finishes the SQL part of the
  [C# remediation work](https://github.com/dpalfery/kyber-weave/blob/66b470a8168955a24b1970b7e7f6271d780e6abd/docs/todo/csharp-standards-remediation.md) (its Wave B).

## The design

```csharp
[StoreSql("""
    SELECT r.span_id, r.started_at_utc
    FROM record r JOIN record_trace rt ON rt.span_id = r.span_id
    WHERE rt.trace_id = $traceId AND r.started_at_utc BETWEEN $from AND $to
    """)]
internal sealed record ModelCallsByTrace : IStoreStatement
{
    public required string TraceId { get; init => field = StoreValue.Key(value); }
    public required DateTimeOffset From { get; init; }
    public required DateTimeOffset To { get; init; }

    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$traceId", SqliteType.Text).Value = TraceId;
        parameters.Add("$from", SqliteType.Text).Value = StoredTimestamp.Format(From);
        parameters.Add("$to", SqliteType.Text).Value = StoredTimestamp.Format(To);
    }
}
```

- **The compiler guards the SQL.** An attribute argument must be a constant, so runtime text in it does not build.
- **The type guards the values.** A property checks its value when it is set. Binding keeps it out of the SQL text.
- **The database takes the object.** No method accepts a SQL string.
- **Two types are exempt from the attribute, by name.** Creating tables and the raw table viewer need table names, which
  come from the schema catalog. `SqlStatement`, which held text, was a third until slice 6 deleted it. The code that looks up
  a statement's SQL accepts the attribute or one of these types and throws for anything else. A test fails if any other statement type lacks the attribute.

A throwaway build on .NET 10 with the store's package versions confirmed the points the design rests on:

| Question | Result |
|---|---|
| Can runtime text get into the attribute? | No. Interpolation and `+` both fail with `CS0182`. |
| Can queries share a column list? | Yes, when the shared text is a `const string`. |
| Does a value of `x' OR '1'='1` match anything? | No rows. |
| Can a list of keys be one parameter? | Yes: `IN (SELECT value FROM json_each($keys))` still used the index. |
| Can one query cover an optional filter with `$h IS NULL OR …`? | Not well: it scanned the table. Two queries used the index. |
| Does the scanner still flag the line? | No. The rule flags today's shape and not the new one. |
| Does the .NET analyzer CA2100 still warn? | Yes, on the one line that sets the command text. One documented suppression stays. |

## Rules for writing a query object

| Case | What to do |
|---|---|
| Optional filter | One object per filter. Shared text goes in a `const string`. Record reads take a `RecordScope` instead. |
| Many child reads per filter | Read the matching keys first, then run one fixed statement per child table by key list. |
| Key list | One JSON array parameter read with `json_each`. SQLite's JSON functions are already required at startup. |
| Sort direction | Two objects, `ASC` and `DESC`. |
| Optional child row | One object per table. The helpers that take a table name go away. |
| Raw table viewer | A dedicated statement type that accepts only a table the schema catalog lists. |
| Creating tables | A dedicated statement type that takes catalog table definitions and calls `SchemaDdlGenerator` itself. |
| A test that needs its own SQL | A query object declared in the test project. Product code offers no raw-text type once slice 6 lands. |

**Values are validated, not scrubbed.** A property rejects what the store already rejects: null, empty ids, JSON documents,
infinite numbers and out-of-range integers. It does not remove quotes. A bound quote cannot change the SQL, and removing it
would break a search for `don't` and alter stored prompts and code.

**Coupling.** A class may couple to at most 95 types (CA1506), and `OperationalStore` alone needs about 80 statements. Each
area therefore gets static builders that turn one input into its list of statements, and the store class calls those.

## Slices

One plan and one pull request each, in this order. Counts are estimates from a text search; the total is about 350.

| Slice | Scope | Statements, estimated |
|---|---|---|
| 1. Foundation (done) | New types, both test databases, and three small classes: `SessionFigureReader`, `StoredFieldsReader`, `StoreLifecycle` | 20 |
| 2. Session and record reads (done) | `SessionRecordReader`, `SessionSpans`, `RecordDetailReader`, `SessionSectionReader`, `SessionToolReader` | 55 |
| 3. Record writes (done) | `RecordWriter`, `RecordContentSql`, `RequestContentStore`, `StoreWriteMarker` | 85 |
| 4. Projections (done) | `ProjectionStore`, `ProjectionWriteSql` | 95 |
| 5. Operational store (done) | `OperationalStore` | 80 |
| 6. Close the door (done) | Move the harness database reader (18 queries, already fixed text) and the two queries of its table probe, then delete `SqlStatement`, `TextSqlQueries`, the string method, the list of allowed files and the last scanner suppression | 20 |

`SqlStatement` implements `IStoreStatement` as a third exempt type, which let old and new statements run in the same
transaction while the store moved. Slice 6 deleted it.

**The scanner cannot track this work.** Its rule stops matching once the database method takes an object, so alert 329 should
close with slice 1 while most statements are still strings. A test covered the gap: it listed the files still allowed to build SQL
text, and each slice removed its own. Slice 6 deleted the text types, so such a file no longer compiles.

## Done

- No product method accepts SQL text, and `SqlStatement`, `TextSqlQueries` and `SqlBatch` are gone.
- One line sets the command text for the store, one for the harness reader, and one for the check at startup that SQLite
  reads JSON, which is a literal. None carries a `nosemgrep` comment.
- Every statement prepares against the current schema in a test, and its parameters match its SQL.
- This todo is archived in slice 6's pull request.

## Decisions

| ID | Question | Answer / decision | Status / approval provenance |
|---|---|---|---|
| D1 | How is a query given to the database? | As a type of its own, with constant SQL in an attribute and checked properties bound as parameters. | APPROVED by the owner, 2026-12-30 |
| D2 | Are quotes removed from values? | No. A value is checked and bound, never rewritten. | APPROVED by the owner, 2026-12-30 |
| D3 | Does the coding rule change? | Yes. KW-STD-SQL-005 requires one type per statement. | APPROVED by the owner, 2026-12-30 |

## Design harvest

| ID | Fact | Target component | Target doc type |
|---|---|---|---|
| H1 | No KyberDash method takes SQL text | KyberDash | architecture |

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
| --- | --- | --- | --- | --- | --- | --- |
| D1 | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D2 | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| D3 | [sqlite rules](../../standards/sqlite/sqlite.rules.md) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
| H1 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-30 | Documented | [ADR 0100](../../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md) |
