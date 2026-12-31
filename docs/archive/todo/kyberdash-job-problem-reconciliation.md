---
id: archive/todo/kyberdash-job-problem-reconciliation
title: KyberDash job-problem row reconciliation after a store heals
doc-type: todo
component: KyberDash
status: superseded
owner: dpalfery
last-reviewed: 2026-12-31
documentation-impact: extends-component
impact-components: [KyberDash]
---

# KyberDash job-problem row reconciliation after a store heals

> [!NOTE]
> **Delivered 2026-12-31** with the archived plan
> [../plans/2026-12-30-store-query-objects-close.md](../plans/2026-12-30-store-query-objects-close.md).
> The TypeScript code named below is gone. An import that lists a database to the end now deletes the stored problems
> about that database which it did not find again (`DiscoveryProblems`), and an import that skips it keeps them.

This gap was found on 2026-10-21 (finding F2) and deferred from the
[Kilo Code collection plan](../plans/2026-10-21-kyberdash-kilo-otel-collection.md). The sections up to Decisions describe
the TypeScript engine of that time, not the current code.

## Behaviour then

When a harness-source job threw, for example on a present-but-unreadable kilo.db, `refreshHarnessSources`
(`dash/src/refresh/orchestrator.ts`) recorded one `PROVIDER_PARSE_ERROR` on `harness:<harnessId>:job`.
`reconcileSourceProblems` (`dash/src/canon/store.ts`) owned `harness:<harnessId>:<sourceKey>:<code>` rows only (#243), so
the job row outlived the repair and stayed in the Problems list until that harness was cleaned. Cleaning it also wiped its
records, provenance and checkpoints.

## Why the plan did not fix it

Every harness had the gap, so closing it was a cross-harness contract change outside the approved scope.

## Repairs considered then

- **(a)** Delete the job row when a job completes without throwing.
- **(b)** Record the job problem on a source-keyed span the existing reconcile call owned.
- **(c)** Add a job-unit arm to `reconcileSourceProblems` rather than widening its prefix rule.

The constraint still holds: a run which skips a harness must not clear that harness's problems.

## Decisions

| ID | Question | Answer / decision | Where it is recorded |
|---|---|---|---|
| JP1 | When does a stored problem about a harness database go? | When an import lists that database to the end and does not find the problem again. An import that cannot list the database, or skips the harness, keeps it. | [Local harness source refresh](../../dash/architecture.md#local-harness-source-refresh) |

## Design harvest

| ID | Target component | Target doc type | Target doc | Durable item |
|---|---|---|---|---|
| JPH1 | KyberDash | architecture | [Local harness source refresh](../../dash/architecture.md#local-harness-source-refresh) | Clearing does not wait for a session to be imported, because a session older than the import window never is. |

## Closeout mapping

| ID | Destination | Impact component | Last-reviewed | Status |
|---|---|---|---|---|
| JP1, JPH1 | [Local harness source refresh](../../dash/architecture.md#local-harness-source-refresh) | KyberDash | 2026-12-31 | archived |
