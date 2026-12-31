---
id: todo/kyberdash-job-problem-reconciliation
title: KyberDash job-problem row reconciliation after a store heals
doc-type: todo
component: KyberDash
status: draft
owner: dpalfery
last-reviewed: 2026-10-21
---

# KyberDash job-problem row reconciliation after a store heals

Deferred from the [Kilo Code collection plan](../archive/plans/2026-10-21-kyberdash-kilo-otel-collection.md) (finding F2). The behaviour is recorded in [dash/architecture.md](../dash/architecture.md#local-harness-source-refresh) under "Some problem rows outlive the repair", and in [runbook §10](../dash/runbook.md#10-kilo-shows-no-data). This todo records a gap, not a decision: the repair is deliberately deferred.

## Behaviour today

While looking for sources, a database that exists but will not open, or that lacks an expected table, gives a problem row with code `SQLITE_SOURCE_UNREADABLE` or `SQLITE_SOURCE_SCHEMA_MISSING` and key `sqlite-source:<code>:<harnessId>:<databasePath>` (`SqliteHarnessSourceReader`). Nothing deletes that row when the database later opens.

A source that fails while it is read gives `SOURCE_UNREADABLE` with key `source-unreadable:<harnessId>:<sourceKey>`. The next successful read of that source deletes it (`IRelationalStoreWriter.DeleteProblem`), so those rows are not part of this gap.

The note was first written for the retired TypeScript engine, where the row was a `PROVIDER_PARSE_ERROR` on `harness:<harnessId>:job`.

## Why it was not fixed in the plan

Clearing the row is a change for every harness that reads a database, not only Kilo, and was outside the approved scope. D8's "exactly one problem" acceptance holds with the row present: one row, attributed to the harness and naming the database.

## Candidate repairs

- **(a)** After a discovery that reports no problem for a database, delete that database's `sqlite-source:` rows.
- **(b)** Before a harness is read, delete its `sqlite-source:` rows; the discovery writes back the ones that still hold.

Constraint: a run which skips a harness must not clear that harness's rows.

## Workaround

None. A `kyber clean` keeps problem rows, so it does not remove this one. An old row still counts in the tray's problem count and stays in the Problems list; it changes no token, cost or session figure.

## Acceptance criteria

- Once a database opens again, a pass that reads its harness removes its `SQLITE_SOURCE_UNREADABLE` or `SQLITE_SOURCE_SCHEMA_MISSING` row, without `kyber clean`.
- A run which skips a harness leaves that harness's rows untouched.
- `source-unreadable:` rows are still deleted by the next successful read of their source, as [architecture](../dash/architecture.md#local-harness-source-refresh) says.
- The architecture and runbook notes are updated to match whichever repair lands.
