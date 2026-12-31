---
id: adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql
title: A KyberDash store statement is a type with fixed SQL
doc-type: adr
status: current
owner: dpalfery
last-reviewed: 2026-12-30
component: KyberDash
decided-by: []
supersedes: []
code-refs:
  - IStoreStatement
  - StoreSqlAttribute
  - StoreStatementText
  - StoredTableStatement
  - CreateTablesStatement
---

# ADR 0100: A KyberDash store statement is a type with fixed SQL

## Status

Accepted, 2026-12-30, by the owner. It changes how the store in
[ADR 0090](0090-kyberdash-relational-store.md) is asked to run a statement, not its schema, its stored
data or its results.

## Context

The store's database methods took a SQL string. Values were already bound as parameters, and a review found
no way for outside text to reach the SQL. Nothing kept it that way: any later change could build a string
with a value in it, and it would compile, run and pass its tests. Code scanning flagged that line three
times, once after each change that moved it.

## Decision

1. **A statement is a type.** `IStoreDatabase` takes an `IStoreStatement`, never text. Each query or write has
   its own sealed record. Decision 5 names the two exceptions, and decision 6 the text type that goes away.
2. **Its SQL is an attribute argument.** The compiler accepts only a constant there, so text made at run time
   does not build.
3. **Its values are typed properties, bound as parameters.** A property refuses a value that is not valid,
   such as an empty key. It never rewrites one: a bound quote cannot change the SQL, and removing it would
   change searches and stored text.
4. **A list of keys is one parameter.** It is bound as a JSON array and read with `json_each`, so the SQL is
   the same for any number of keys.
5. **Two types write their own SQL, because a table name cannot be a parameter.** `CreateTablesStatement` and
   `StoredTableStatement` take the schema catalog's own definitions and refuse any other. `StoreStatementText`
   names them and refuses every other type without the attribute.
6. **The store moves in six steps.** Classes that have not moved still use `SqlStatement`, which holds text. Their reads
   import a helper from its own namespace, and their writes collect text in a `SqlBatch`.
   `StoreStatementContractTests` lists those files. It fails when another file uses SQL text, and when a
   listed file no longer does. The last step deletes the text path.

## Alternatives rejected

- **Remove quotes from values.** It alters data and protects nothing that a parameter does not.
- **One object that holds a SQL string and its values.** The string can still be built from a value.
- **A list of named SQL constants per store.** A constant is safe, but a method that takes a string accepts
  any other string too.
- **Entity Framework.** It is a second way to describe a schema the catalog already generates, and it can run
  raw SQL as well.

## Consequences

- A new query is a new type. A query with an optional filter or two sort directions is two types.
- A test prepares every statement type of the store that has fixed SQL against the current schema, and checks
  that each property binds the parameter of its name. A misspelled column or parameter fails without a test of
  its own. The two types that write their own SQL have their own tests.
- Until the last step, the protection covers the classes that have moved and any new file.
