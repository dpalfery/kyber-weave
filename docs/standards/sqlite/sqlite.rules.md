---
id: standards/sqlite/rules
title: "sqlite rules"
doc-type: rule
status: current
technology: sqlite
owner: dpalfery
last-reviewed: 2026-12-30
---

# sqlite rules

## The engine

- SQL in this repository is SQLite. KyberDash's own store reaches it through
  `Microsoft.Data.Sqlite.Core` over the system SQLite, and the harness SQLite readers use the same
  client in read-only mode. Register `SQLitePCLRaw.provider.winsqlite3` on Windows and
  `SQLitePCLRaw.provider.sqlite3` elsewhere: Windows has no `sqlite3` library, and asking for one
  loads whatever is on the path. The engine needs SQLite 3.25 or newer (window functions) with the
  JSON functions, and refuses to start on anything else. Do not spawn the `sqlite3` CLI
  per query, and do not add the bundled `SQLitePCLRaw.lib.e_sqlite3` native package.
- `canon.db` is the KyberDash product database. The docs analysis cache is a local
  cache and is not a source of canon history.
- `.codegraph/codegraph.db` belongs to the CodeGraph tool. Leave it alone.

## Schema changes

- A change to the canon schema edits `RelationalSchemaCatalog` and bumps
  `RelationalStoreVersions.SchemaVersion` in the same change.
- An older `canon.db` is deleted unread, including its `-wal` and `-shm` files, and
  history is re-ingested. There is no `ALTER TABLE` migration and no backup copy.
- A database newer than `SchemaVersion` is refused and left in place.
- `CREATE TABLE IF NOT EXISTS` does not change a table that already exists. It is not
  a migration.

## Values

- A canon column does not hold a JSON document. A missing row means the value was not
  reported, and it is not stored as zero.
- **KW-STD-SQL-004 to -007 apply to new code now.** The remediation's first slice gives
  the store database a parameterized command path and the engine its SQLite package.
  Until that slice lands, the existing `TextExpr` call sites stay as debt
  (`docs/todo/csharp-standards-remediation.md`). New code does not add to them, and it adds no
  new CLI database.
- **KW-STD-SQL-004 Parameterized.** Every value enters SQL as a named `$parameter` on the
  command. `TextExpr` and blob literals are retired; existing ones are remediation debt
  (`docs/todo/csharp-standards-remediation.md`).
- **KW-STD-SQL-005 One type per statement.** A query or DML statement added to the KyberDash store
  is its own sealed record that implements `IStoreStatement`. Its SQL is the argument of `[StoreSql]`,
  its values are typed properties, and a property refuses an invalid value rather than rewriting it.
  A list of keys is one JSON array parameter read with `json_each`. No method assembles a
  statement's SQL, with two exceptions. First, `CreateTablesStatement` and `StoredTableStatement`,
  both sealed classes, make SQL from `RelationalSchemaCatalog` definitions, never from text;
  `CreateTablesStatement` uses `SchemaDdlGenerator`, the only sanctioned DDL writer. Second, the
  files `StoreStatementContractTests` lists still assemble SQL text until they are moved; no file is
  added to that list. SQL for any other database is a named `const string`.
- **KW-STD-SQL-006 Named fields.** Read a row by column name (`GetOrdinal`) into a typed record,
  never by position and never by re-parsing text output.
- **KW-STD-SQL-007 In process.** Product runtime code opens every database the product owns,
  the engine's caches included, through `Microsoft.Data.Sqlite.Core` over the system SQLite.
  The `sqlite3` CLI stays for reading CodeGraph's index, and for an integration test that needs
  a real `sqlite3` process.
