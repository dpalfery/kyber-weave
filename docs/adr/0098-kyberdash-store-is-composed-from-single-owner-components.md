---
id: adr/0098-kyberdash-store-is-composed-from-single-owner-components
title: The KyberDash store is composed from single-owner components
doc-type: adr
status: current
owner: dpalfery
last-reviewed: 2026-12-27
component: KyberDash
decided-by: []
supersedes: []
code-refs:
  - StoreLifecycle
  - SqliteStoreDatabase
  - IStoreDatabase
  - IStoreTransactions
  - IStoreMaintenance
  - RelationalStoreReader
---

# ADR 0098: The KyberDash store is composed from single-owner components

## Status

Accepted, 2026-12-27. Records the owner's approval of the plan
[Compose the KyberDash store](../archive/plans/2026-12-26-dash-store-composition.md). It changes how
the store in [ADR 0090](0090-kyberdash-relational-store.md) is built, not its schema, its SQL or its
existing contracts.

## Context

The store was one object made of an eight-class inheritance chain. The levels were not
responsibilities: they existed because one class holding all of the code went over the
class-coupling limit. Every level could reach every member below it, so a change to one read could
affect any other, and a caller that needed one read received a type that could do everything. Tests
subclassed the store to observe its SQL.

## Decision

1. **One class owns one job.** Each store contract has its own class, and state is shared only
   through constructor parameters. No store class inherits from another product class;
   `StoreCompositionTests` enforces it.
2. **One owner for the file.** `SqliteStoreDatabase` runs every statement. `StoreLifecycle` alone
   creates, checks and rebuilds the file and holds the only write lock and the only initialized flag.
   `IStoreDatabase` is resolved through the lifecycle, so resolving any store contract opens the
   store first.
3. **Role-sized read contracts, by addition.** Six reader interfaces replace the single list of
   reads. `IRelationalStoreReader` stays as their sum, so existing callers did not change. A new
   consumer takes the smallest one that serves it.
4. **No front door.** The old class is deleted rather than kept as a façade. Tests use a helper that
   builds the same components the product registers.
5. **Shared SQL and arithmetic live in stateless static helpers** that never receive the database.

## Alternatives rejected

- **Merge the chain back into fewer classes.** The merged class goes over the coupling limit, which
  is the reason the chain existed.
- **Move slices into helpers that still share the whole store.** It lowers the measured number and
  leaves the coupling.
- **Keep the old class as a front door.** New code would keep depending on the type that reaches
  everything.
- **Raise or suppress the coupling limit.** The limit was reporting a real problem.

## Consequences

- A new read goes to the reader that owns its tables. When a reader nears the coupling limit it is
  split by responsibility, never by adding a base class.
- A test observes or replaces SQL by passing an `IStoreDatabase`, not by subclassing.
- `IRelationalStoreReader` remains wide. Callers that still take it can move to a smaller contract
  one at a time.
