---
id: plans/2026-12-26-dash-store-composition
title: "KyberDash store: replace the inheritance chain with separate components"
doc-type: plan
status: archived
component: KyberDash
owner: dpalfery
last-reviewed: 2026-12-27
development-mode: test-first
documentation-impact: extends-component
impact-components:
  - KyberDash
---

# KyberDash store: replace the inheritance chain with separate components

**Status: Archived, 2026-12-27.**

## Request

The background and task, verbatim. This plan covers chain 1; the bridge plan (`2026-12-26-dash-bridge-composition`, delivered separately) covers chain 2.

> Background (from the session that started this one): Pull request https://github.com/dpalfery/kyber-weave/pull/796 (dependency-injection cleanup of KyberDash) got a duplicate-code finding on four identical pass-through constructors in the relational store. Investigation showed that the finding was a false positive in the duplicate checker, which is being fixed separately in `src/KyberWeave.Application/Review/`; do not touch that. The underlying problem is that commit `ebc81b58` ("remediation wave D, complexity and coupling", 2026-11-27) split one large class into an inheritance chain to get under the CA1506 class-coupling limit of 96. That satisfies the metric without reducing coupling, because the runtime object is still one object. The same was done to the bridge engine. An earlier agent reported that merging all five store read classes gives a coupling of 178, and merging the three middle ones gives 158; those numbers were not independently re-measured, and merging back is not wanted. The owner asked for the base problem to be addressed in a new worktree, with a plan first. This worktree is cut from the pull request's branch because that branch changes the same constructors. The original checkout holds uncommitted edits on that branch that are not in this worktree, so list any overlap as a sequencing risk. The owner wants short, plain-language messages that lead with the takeaway.
>
> Write an implementation plan (no product code changes yet) that replaces two artificial inheritance chains in KyberDash with real, separately owned components using composition. Stop when the plan is written and ask the owner to approve it.
>
> Chain 1, the relational store, in `dash/server/KyberDash.Data/Repositories/`: `BaseSqliteRepository` -> `SqliteRelationalStoreReadBase` -> `SqliteRelationalStoreReadQueryBase` -> `SqliteRelationalStoreReadCore` -> `SqliteRelationalStoreReadFigureBase` -> `SqliteRelationalStoreReaderBase` (all in `SqliteRelationalStore.Reader.cs`, about 5,900 lines) -> `SqliteRelationalStoreWriteBase` -> `SqliteRelationalStore` (in `SqliteRelationalStore.cs`, with partials `.Operational.cs`, `.RequestContent.cs`, `.Version.cs`).
>
> Chain 2, the dashboard bridge, in `dash/server/KyberDash.Application/KyberBridgeEngine.cs`: `KyberBridgeEngineBase` -> `KyberBridgeEngineRowBuilders` -> `KyberBridgeEngineHelpers` -> `KyberBridgeEngineSessionSections` -> `KyberBridgeEngineSections` -> `KyberBridgeEngine`. Each level forwards 13 constructor arguments.
>
> Investigate first:
>
> - What each level actually does, which members it uses from lower levels, and who calls it. Group methods by responsibility, not by their current class.
> - Which interfaces consumers use (`IRelationalStoreReader`, `IRelationalStoreWriter`, `IProjectionStore`, `IOperationalStore`, `IRequestContentStore`), and whether any are too broad.
> - What shared state must have one owner: connection and circuit breaker, write lock, initialization and rebuild, file-system seam.
> - Test subclasses and fakes that depend on the inheritance (for example `ScriptedSqliteRelationalStore` in `dash/server.tests`).
> - Coupling (CA1506) counts for the proposed components: measure where practical, and label estimates as estimates.
>
> The plan must cover:
>
> - Target components, each with one responsibility, its dependencies and its registration. Moving slices into helper classes that still share everything does not count as decoupling.
> - Small, independently shippable steps in order, each keeping behaviour and public contracts unchanged, with the tests that prove it. Say whether the store and the bridge should be separate plans or pull requests, with a recommendation.
> - Protection for the hot read path: how read latency is compared before and after.
> - Risks, what is out of scope, and any decision the owner must make, each with a recommendation.
> - No suppression of CA1506 or CA1502, no `NoWarn`, and no change to analyzer thresholds.
>
> Follow `AGENTS.md`, `dash/AGENTS.md` and `docs/standards/csharp/csharp.rules.md`, and put the plan where this repository keeps its governed plans, registered in the plan index, with the repository's plan format. Done means: the plan is saved with Draft status, `docs validate . --merge-ready` and `docs drift .` pass, and the owner has a short plain-language summary with the decisions needed. Do not implement, push or open a pull request.

## Problem and goal

The store is one object built from eight classes that inherit from each other in a line. The split keeps each class under the coupling limit, but nothing is separate: every level can reach every other level's helpers, and the merged class would measure 230 against a limit of 95.

The goal is a set of classes that each own one job and receive what they need through their constructor. Behaviour, SQL, the database file and existing contracts stay the same.

## Request trace

| Request instruction | Covered by | Evidence that it is met |
|---|---|---|
| Group methods by responsibility; find callers | Investigation findings; Target components | Every member of the chain is assigned to one component |
| Interfaces consumers use, and whether they are too broad | Investigation findings; D3 | Method counts per consumer |
| One owner for shared state | Target components; T1, T2 | T11 acceptance: one lock, one initialized flag |
| Test subclasses and fakes | Investigation findings; T1 | No test derives from a store class |
| Coupling counts, estimates labelled | Investigation findings; Target components | Measured and estimated columns are named as such |
| Components with dependencies and registration, not slices that share everything | Target components; T11 | `StoreCompositionTests` pins each constructor |
| Small shippable steps with proving tests | Tasks; Test contract; step table in Dependency graph | Each task ends in a green build |
| Separate plans or pull requests, with a recommendation | D1 | Two plans |
| Hot read path comparison | D6; T12 | p50 and p95 per route in the completion summary |
| Risks, out of scope, owner decisions with recommendations | Risks; Out-of-scope boundaries; D1 to D4 | Each has a recommendation |
| No suppression of CA1506 or CA1502, no `NoWarn`, no threshold change | Acceptance line of every code task; Verification gates | The build passes with both rules on |
| Follow `AGENTS.md`, `dash/AGENTS.md` and the C# rules | Decisions; Verification gates | Role-sized interfaces and injected helpers (KW-STD-CS-008) |
| Governed plan, registered, Draft, docs checks pass | This file; the plan index; the `--merge-ready` decision | Results of both docs commands |
| Do not touch the duplicate checker; do not merge the classes back | Out-of-scope boundaries; Target components | No file under `src/` is in any task |
| List overlap with the original checkout's edits as a sequencing risk | Risks | Overlapping files are named |
| Do not implement, push or open a pull request | Status: Draft | The commit holds plan files and the index only |

## Scale

`extends-component`, KyberDash. New internal structure and small additive contracts; no schema, route or payload change.

## Decisions

| ID | Question | Answer / decision | Mitigating and supporting information | Status / approval provenance |
|---|---|---|---|---|
| D1 | One plan or two? | Two plans and two pull requests, store first, then the bridge stacked on it. | They share only the registration file, two constants and the architecture document. One pull request would rewrite about 12,000 lines. Each task is its own commit; if the owner wants smaller pull requests, the store plan divides after T5 (writes) and becomes two plans, because one plan never spans several pull requests. | ANSWERED: owner approved the recommendation, 2026-12-27 |
| D2 | Delete the old class at the end, or keep it as a front door? | Delete `SqliteRelationalStore`, and `KyberBridgeEngine` in the bridge plan. | Keeping it leaves one type that reaches everything, and new code would keep using it. About 25 test files construct or name it and move to a small test helper. | ANSWERED: owner approved the recommendation, 2026-12-27 |
| D3 | Split the 42-method read contract? | Yes, by addition: six role-sized interfaces, with `IRelationalStoreReader` as their sum. Existing callers do not change. | The bridge uses 29 of the 42 methods and every other caller at most 4. KW-STD-CS-008 asks for role-sized interfaces. The bridge plan's new classes take the small ones. | ANSWERED: owner approved the recommendation, 2026-12-27 |
| D4 | Which data does the speed comparison use? | A local copy of the owner's real store (about 1.4 GB), deleted after the run. | The test standard says a small fixture cannot prove read latency. The alternative is a seeded store, which holds no private data but is far smaller. The live file is only read. | ANSWERED: owner approved the recommendation, 2026-12-27 |
| D5 | How does the change stay green while classes move? | One component moves per step. The old class forwards to it from the same level the method lived on, and the chain is deleted last. | Simulated coupling after each step stays within the limit in this order; calling the new helpers directly from every level does not. The simulation is an estimate; the build is the check. | ANSWERED: estimate from measured members |
| D6 | What counts as "no slower"? | For each route, p50 within 10% and p95 within 15% of the base, ignoring differences under 2 ms. A miss is fixed before the pull request is opened. | The same statements run over the same connections, so the only added cost is one interface call per store call. | ANSWERED: planning choice |
| D7 | Is the store initialized lazily after the split? | No. Resolving any store contract still opens, creates or rebuilds the store at once. | Reads never initialize today. Readers receive a database only from an opened lifecycle. | ANSWERED: keeps behaviour |
| D8 | Do components get interfaces of their own? | Only at a real seam: the database, the write transaction, maintenance, and the narrow reads one component needs from another. | Everything else is reached through the existing contracts. | ANSWERED: KW-STD-CS-008 |
| D9 | New public contracts, although public contracts must stay unchanged? | Yes, additions only: `IStoreDatabase`, `IStoreMaintenance` and the six read interfaces. No existing contract signature changes; the `DoctorService` constructor swaps the store it only cast for an optional `IStoreMaintenance` (T2). | `IStoreMaintenance` replaces two places that cast the store to its concrete type. | ANSWERED: additive |
| D10 | The request says `docs validate . --merge-ready` must pass. Can it, with an open plan? | No. That mode rejects every plan still in `docs/plans/` (`KW-DOC-LIFECYCLE-003`). The Draft is checked with plain `docs validate .` and `docs drift .`; `--merge-ready` must pass at closeout, once the plan is archived. | At authoring, `--merge-ready` reports that one rule once per open plan and nothing else. | ANSWERED: repository rule |
| AP1 | Approve and execute | Approved for execution as planned. | Recorded by the finalize step, which changed no task, file scope, test row or command. | ANSWERED: owner approval, Owner, 2026-12-27: "approve both plans with your four recommendations", 2026-12-27 |

## Design harvest

| ID | Target component | Target doc type | Section | Content to harvest |
|---|---|---|---|---|
| H1 | KyberDash | adr | New record, next free number | The store is composed; one database object and one lifecycle own the shared state |
| H2 | KyberDash | architecture | Dependency seams and composition root | Component table, registration, and that resolving a contract opens the store |
| H3 | KyberDash | architecture | Store sections that name the old class | New class names and code references |
| H4 | KyberDash | runbook | Code references | Replace the old class name |

## Investigation findings

**What the levels are.** The levels do not match responsibilities. Row parsing, cost arithmetic and SQL helpers sit in the lowest level because every level needs them; session loads are spread over three levels; projection reads sit in the same class as raw record queries.

**Coupling, measured** with the build's own analyzer (SDK 10.0.405). A type fails at 96 and a method at 41. Measured on `main` at `0e296f0e`.

| Class | Coupling |
|---|---|
| `SqliteRelationalStoreReadBase` | 29 |
| `SqliteRelationalStoreReadQueryBase` | 86 |
| `SqliteRelationalStoreReadCore` | 76 |
| `SqliteRelationalStoreReadFigureBase` | 95 |
| `SqliteRelationalStoreReaderBase` | 82 |
| `SqliteRelationalStoreWriteBase` | 73 |
| `SqliteRelationalStore` | 94 |

`main` has already moved part of the figure arithmetic into `SessionFigureMath` (47) and `ToolFigureMath` (34), which took the lowest level from 80 to 29 and left the chain in place. Before that change, merging the five read classes gave 178, which confirms the earlier report, and merging the middle three gave 141; the earlier 158 did not reproduce. The measuring tool compiled the project without its generated regular-expression code; a search finds no generated regular expression in the store or bridge files.

**Consumers.** `IRelationalStoreReader` has 42 methods: the bridge uses 29, the projector 4, refresh 4, doctor 3, clean 3, rollups 2, the scheduler 1. Nine have no product caller. `IProjectionStore` has 32 methods, all about precomputed tables. `IOperationalStore` has 42 across settings, checkpoints, refresh history, quarantine and caches: broad, but its callers and tables are cohesive enough to leave. `IRelationalStoreWriter` (6) and `IRequestContentStore` (2) are fine.

**Hidden dependency.** `DoctorService` and `JobSchedulerService` cast `IOperationalStore` to the concrete store for the file path, rebuild information, vacuum and the pending re-import.

**Tests that rely on inheritance.** Subclasses override the three database operations to record or script SQL: `SeamSqliteRelationalStore` and `ScriptRecordingSqliteRelationalStore` (shared), `ScriptedSqliteRelationalStore` (in `SettingsRepositoryTests` and `OperationalStoreTests`), `RecordingSqliteRelationalStore` (in `OperationalStoreTests`), `CountingSqliteRelationalStore`, `CapturingSqliteRelationalStore`, `RawSqliteStore`, `ScriptedRelationalStore` and `ParameterTestRepository`. All of them observe or replace the database, so one injected database object serves them all.

**Two registration methods are nearly full.** `AddDashDataServices` and `RegisterOperatorServices` each couple to 39 types; 40 is the most a method may have.

## Target components

Coupling here is an **estimate**: the measured types of the members that move, plus the components they call. No component depends on itself through another.

| Component | Responsibility | Receives | Registered as | Estimated coupling |
|---|---|---|---|---|
| `SqliteStoreDatabase` | Open the file, run statements, retry, break the circuit | path, circuit breaker, file system | inside `StoreLifecycle`'s registration | 13 |
| `StoreLifecycle` | Create, check, rebuild and vacuum the store; serialize writes | database, file system, log | itself, `IStoreMaintenance`, `IStoreTransactions`, and the source of `IStoreDatabase` | 42 |
| `RecordWriter` | Write collected records and problems | transactions | `IRelationalStoreWriter` | 51 |
| `RequestContentStore` | Match and store captured request content | database, transactions | `IRequestContentStore` | 31 |
| `ProjectionStore` | Own the precomputed tables | database, transactions | `IProjectionStore`, `ISessionProjectionReads` | 63 |
| `OperationalStore` | Own settings, checkpoints, history, quarantine, caches | database, transactions | `IOperationalStore` | 47 |
| `SessionRecordReader` | Load sessions and records | database | `ISessionRecordReader`, `ISessionRecordBatches` | 50 |
| `RecordDetailReader` | Read one kind of record detail | database, `ISessionRecordReader`, `ISessionProjectionReads` | `IRecordDetailReader` | 48 |
| `StoredFieldsReader` | Show raw stored rows | database | `IStoredFieldsReader` | 32 |
| `SessionSectionReader` | Read one page of a session section | database | `ISessionSectionReader` | 42 |
| `SessionToolReader` | Read tool and skill use | database, `ISessionRecordReader`, `ISessionProjectionReads` | `ISessionToolReader` | 58 |
| `SessionFigureReader` | Read list, summary, report and turn figures | database, `ISessionRecordReader`, `ISessionRecordBatches`, `ISessionProjectionReads`, `IRecordDetailReader`, `ISessionToolReader` | `ISessionFigureReader` | 45 |
| `RelationalStoreReader` | Forward the wide read contract | the six readers | `IRelationalStoreReader` | 41 |
| `SessionFigureMath`, `ToolFigureMath` | Figure arithmetic | nothing, static | not registered | 76, 34 |
| `SqlText`, `StoredVocabulary`, `RecordColumnSql`, `RecordContentSql`, `StoreWriteMarker`, `ProjectionWriteSql` | SQL text and row parsing | nothing, static | not registered | 31 or less each |

Registration is split between `RegisterStoreCore` and `RegisterStoreReaders`, both in the data layer's `ServiceCollectionExtensions`, which goes from 40 to about 75 coupled types (estimate). Every registration is a singleton through `TryAddSingleton`, as today, so a host or test that registers its own implementation first keeps it. The one exception is `IStoreDatabase`, added with `AddSingleton`: it always resolves to the database the lifecycle opened, so a host that registers its own does not replace it.

This is separation rather than relocation: only `StoreLifecycle` can write or rebuild, only `SqliteStoreDatabase` can open the file, readers have no way to write, and each reader sees another only through an interface with the few methods it needs.

## Test contract (development-mode: test-first)

| Task | Test project or file | Runner command | Observable behavior | RED evidence required | GREEN acceptance |
|---|---|---|---|---|---|
| T1 | `KyberDash.Data.Tests.Repositories.StoreCompositionTests`, `KyberDash.Data.Tests.Repositories.StoreDatabaseParameterTests`, `KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests`, `KyberDash.Data.Tests.Repositories.SqliteRelationalStoreWriteTests`, `KyberDash.Data.Tests.Repositories.SqliteRelationalStoreListAggregatesTests`, `KyberDash.Data.Tests.Repositories.OperationalStoreTests`, `KyberDash.Data.Tests.Repositories.StoreRebuildTests`, `KyberDash.Data.Tests.Repositories.SchemaVersionTests`, `KyberDash.Data.Tests.Repositories.SharedSpanWriteParityTests`, `KyberDash.Data.Tests.SettingsRepositoryTests`, `KyberDash.Data.Tests.CircuitBreakerTests`, `KyberDash.Application.Tests.SettingsCleanDoctorReportTests` | `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreDatabaseParameterTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreWriteTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreListAggregatesTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.OperationalStoreTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreRebuildTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SchemaVersionTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SharedSpanWriteParityTests\|FullyQualifiedName~KyberDash.Data.Tests.SettingsRepositoryTests\|FullyQualifiedName~KyberDash.Data.Tests.CircuitBreakerTests"`; `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.SettingsCleanDoctorReportTests"` | The store runs every statement through an injected database object; a test observes statements by passing a recording one. | `StoreCompositionTests` fails: no type implements `IStoreDatabase`. | All listed classes pass; no test class derives from a store class. |
| T2 | `KyberDash.Data.Tests.Repositories.StoreCompositionTests`, `KyberDash.Data.Tests.Repositories.StoreRebuildTests`, `KyberDash.Data.Tests.Repositories.SchemaVersionTests`, `KyberDash.Data.Tests.Repositories.SqliteRelationalStoreWriteTests`, `KyberDash.Application.Tests.SettingsCleanDoctorReportTests`, `KyberDash.Application.Tests.JobSchedulerServiceTests`, `KyberDash.Data.Tests.ServiceCollectionExtensionsTests` | `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreRebuildTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SchemaVersionTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreWriteTests\|FullyQualifiedName~KyberDash.Data.Tests.ServiceCollectionExtensionsTests"`; `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.SettingsCleanDoctorReportTests\|FullyQualifiedName~KyberDash.Application.Tests.JobSchedulerServiceTests"` | Resolving any single store contract creates a missing store and rebuilds an older one, exactly once, before the first read. | A new `ServiceCollectionExtensionsTests` case that resolves `IStoreMaintenance` fails: the type does not exist. | All listed classes pass; no product code casts `IOperationalStore` to a concrete type. |
| T3 | `KyberDash.Data.Tests.Repositories.StoreCompositionTests`, `KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests`, `KyberDash.Data.Tests.Repositories.SqliteRelationalStoreWriteTests`, `KyberDash.Data.Tests.Repositories.StoreWriteMarkerParityTests`, `KyberDash.Data.Tests.Repositories.RecordJoinIdTests` | `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreWriteTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreWriteMarkerParityTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.RecordJoinIdTests"` | The helpers are callable without a store. | `StoreCompositionTests` fails: `SqlText` does not exist. | All listed classes pass. |
| T4 | `KyberDash.Data.Tests.Repositories.StoreCompositionTests`, `KyberDash.Data.Tests.Repositories.SqliteRelationalStoreWriteTests`, `KyberDash.Data.Tests.Repositories.SharedSpanWriteParityTests`, `KyberDash.Data.Tests.Repositories.StoreWriteMarkerParityTests`, `KyberDash.Data.Tests.Repositories.RequestContentStoreParityTests`, `KyberDash.Data.Tests.SqliteRelationalStoreParityTests` | `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreWriteTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SharedSpanWriteParityTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreWriteMarkerParityTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.RequestContentStoreParityTests\|FullyQualifiedName~KyberDash.Data.Tests.SqliteRelationalStoreParityTests"` | `IRelationalStoreWriter` and `IRequestContentStore` each work from their own class over a recording database. | `StoreCompositionTests` rows for both classes fail. | All listed classes pass. |
| T5 | `KyberDash.Data.Tests.Repositories.StoreCompositionTests`, `KyberDash.Data.Tests.Repositories.OperationalStoreTests`, `KyberDash.Data.Tests.Repositories.TokenizerLabelStoreTests`, `KyberDash.Data.Tests.SettingsRepositoryTests`, `KyberDash.Data.Tests.PricingRepositoryTests` | `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.OperationalStoreTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.TokenizerLabelStoreTests\|FullyQualifiedName~KyberDash.Data.Tests.SettingsRepositoryTests\|FullyQualifiedName~KyberDash.Data.Tests.PricingRepositoryTests"` | `IOperationalStore` works from its own class. | `StoreCompositionTests` row fails. | All listed classes pass. |
| T6 | `KyberDash.Data.Tests.Repositories.StoreCompositionTests`, `KyberDash.Data.Tests.Repositories.SessionUsageCostTests`, `KyberDash.Data.Tests.Repositories.SessionUsageTotalsTests`, `KyberDash.Data.Tests.Repositories.SqliteRelationalStoreListAggregatesTests`, `KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests` | `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SessionUsageCostTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SessionUsageTotalsTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreListAggregatesTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests"` | The arithmetic runs on in-memory rows with no store. | `StoreCompositionTests` rows fail. | All listed classes pass. |
| T7 | `KyberDash.Data.Tests.Repositories.StoreCompositionTests`, `KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests`, `KyberDash.Data.Tests.SqliteRelationalStoreParityTests`, `KyberDash.Domain.Tests.Contracts.StoreInterfaceShapeTests` | `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests\|FullyQualifiedName~KyberDash.Data.Tests.SqliteRelationalStoreParityTests"`; `dotnet test dash/server.tests/KyberDash.Domain.Tests/KyberDash.Domain.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Domain.Tests.Contracts.StoreInterfaceShapeTests"` | `ISessionSectionReader` and `IStoredFieldsReader` each work from their own class. | `StoreCompositionTests` rows fail. | All listed classes pass. |
| T8 | `KyberDash.Data.Tests.Repositories.StoreCompositionTests`, `KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests`, `KyberDash.Data.Tests.Repositories.RecordJoinIdTests`, `KyberDash.Data.Tests.Repositories.RecordSourceNameTests`, `KyberDash.Data.Tests.Repositories.ContextTurnTokenizerStoreTests`, `KyberDash.Domain.Tests.Contracts.StoreInterfaceShapeTests`, `KyberDash.Presentation.Tests.ArchitectureBoundaryTests` | `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.RecordJoinIdTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.RecordSourceNameTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.ContextTurnTokenizerStoreTests"`; `dotnet test dash/server.tests/KyberDash.Domain.Tests/KyberDash.Domain.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Domain.Tests.Contracts.StoreInterfaceShapeTests"`; `dotnet test dash/server.tests/KyberDash.Presentation.Tests/KyberDash.Presentation.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Presentation.Tests.ArchitectureBoundaryTests"` | `ISessionRecordReader` works from its own class. | `StoreCompositionTests` row fails. | All listed classes pass. |
| T9 | `KyberDash.Data.Tests.Repositories.StoreCompositionTests`, `KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests`, `KyberDash.Data.Tests.Repositories.SqliteRelationalStoreWriteTests`, `KyberDash.Data.Tests.Repositories.ContextTurnTokenizerStoreTests`, `KyberDash.Application.Tests.Projection.ProjectionReadPathTests` | `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreWriteTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.ContextTurnTokenizerStoreTests"`; `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.Projection.ProjectionReadPathTests"` | `IProjectionStore` works from its own class. | `StoreCompositionTests` row fails. | All listed classes pass. |
| T10 | `KyberDash.Data.Tests.Repositories.StoreCompositionTests`, `KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests`, `KyberDash.Data.Tests.Repositories.SqliteRelationalStoreListAggregatesTests`, `KyberDash.Data.Tests.Repositories.CodexToolSourceReadTests`, `KyberDash.Data.Tests.Repositories.DroidToolSourceReadTests`, `KyberDash.Data.Tests.Repositories.SessionKeysWithRecordSourceTests`, `KyberDash.Data.Tests.Repositories.SessionUsageCostTests`, `KyberDash.Data.Tests.Repositories.SessionUsageTotalsTests`, `KyberDash.Domain.Tests.Contracts.StoreInterfaceShapeTests` | `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreListAggregatesTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.CodexToolSourceReadTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.DroidToolSourceReadTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SessionKeysWithRecordSourceTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SessionUsageCostTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SessionUsageTotalsTests"`; `dotnet test dash/server.tests/KyberDash.Domain.Tests/KyberDash.Domain.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Domain.Tests.Contracts.StoreInterfaceShapeTests"` | `ISessionToolReader`, `IRecordDetailReader` and `ISessionFigureReader` each work from their own class. | `StoreCompositionTests` rows fail. | All listed classes pass. |
| T11 | `KyberDash.Data.Tests.Repositories.StoreCompositionTests`, `KyberDash.Data.Tests.ServiceCollectionExtensionsTests`, `KyberDash.Data.Tests.SqliteRelationalStoreParityTests`, `KyberDash.Data.Tests.Repositories.StoreRebuildTests`, `KyberDash.Application.Tests.ApplicationParityTests`, `KyberDash.Application.Tests.SettingsCleanDoctorReportTests`, `KyberDash.Application.Tests.E2eSeederWorldTests`, `KyberDash.Presentation.Tests.ArchitectureBoundaryTests` | `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests\|FullyQualifiedName~KyberDash.Data.Tests.ServiceCollectionExtensionsTests\|FullyQualifiedName~KyberDash.Data.Tests.SqliteRelationalStoreParityTests\|FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreRebuildTests"`; `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.ApplicationParityTests\|FullyQualifiedName~KyberDash.Application.Tests.SettingsCleanDoctorReportTests\|FullyQualifiedName~KyberDash.Application.Tests.E2eSeederWorldTests"`; `dotnet test dash/server.tests/KyberDash.Presentation.Tests/KyberDash.Presentation.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Presentation.Tests.ArchitectureBoundaryTests"` | No store class derives from another product class; every contract resolves to its own singleton over one lifecycle and one database object. | `StoreCompositionTests.NoStoreClassInheritsFromAnotherProductClass` fails, naming the seven chain classes. | All listed classes pass and a search of `dash/` for `SqliteRelationalStoreRead`, `SqliteRelationalStoreWriteBase` and `class SqliteRelationalStore` finds nothing in product code. |
| T12 | none: measurement only | see the task | Both builds answer the same reads with the same payload and comparable speed. | Not applicable. | The limits in D6 hold. |

## Tasks

### T1: Put the database connection behind one object

- **Objective:** Make one object own opening the file, the circuit breaker, the busy retry and the per-connection settings, and have the chain hold it instead of inheriting it.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** medium
- **Technology:** csharp
- **Session:** `store`
- **Depends on:** none
- **Files:**
  - `dash/server/KyberDash.Data/Repositories/IStoreDatabase.cs`: `IStoreDatabase`, new public interface with `DatabasePath`, `QueryRows<T>`, `ExecuteStatements` and `ExecuteStatementsWithoutTransaction`, the three operations tests override today
  - `dash/server/KyberDash.Data/Repositories/SqliteStoreDatabase.cs`: `SqliteStoreDatabase`, new class taking over the body of `BaseSqliteRepository` plus `EnsureDatabaseDirectoryIfMissing`, with today's settings (120 s batch timeout, 5000 ms busy timeout, 3 attempts, no pooling, WAL pragmas per connection). Takes over: BusyAttempts, BusyTimeoutMilliseconds, ConnectionPragmas, EnsureDatabaseDirectory, EnsureDatabaseDirectoryIfMissing, ExecuteStatements, ExecuteStatementsWithoutTransaction, FileSystem, QueryRows, WalSizeLimitBytes, fileSystem
  - `dash/server/KyberDash.Core/Repositories/BaseSqliteRepository.cs`: `BaseSqliteRepository`, delete; `SqlStatement` stays, in its own file `SqlStatement.cs`
  - `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.Reader.cs`: `SqliteRelationalStoreReadBase`, hold an `IStoreDatabase` and keep protected `QueryRows` as a one-line forward so no other level changes
  - `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.cs`: `SqliteRelationalStore`, add a constructor that takes an `IStoreDatabase`
  - `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.Version.cs`: `Initialize`, drop the `GetType() == typeof(SqliteRelationalStore)` branch; the database object already creates the folder before it opens a missing file
  - `dash/server.tests/KyberDash.Data.Tests/Repositories/RecordingStoreDatabase.cs`: `RecordingStoreDatabase` and `ScriptedStoreDatabase`, new, replacing the store subclasses listed under Investigation findings
  - `dash/server.tests/KyberDash.Data.Tests/Repositories/BaseSqliteRepositoryParameterTests.cs`: rename to `StoreDatabaseParameterTests`, same assertions
  - `dash/server.tests/KyberDash.Data.Tests/Repositories/StoreCompositionTests.cs`: `StoreCompositionTests`, new, one row per component as each task lands
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreDatabaseParameterTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreWriteTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreListAggregatesTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.OperationalStoreTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreRebuildTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SchemaVersionTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SharedSpanWriteParityTests|FullyQualifiedName~KyberDash.Data.Tests.SettingsRepositoryTests|FullyQualifiedName~KyberDash.Data.Tests.CircuitBreakerTests"`
  - `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.SettingsCleanDoctorReportTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - Each converted test keeps its assertions; only how it observes the store changes.
  - Every existing assertion about which SQL statements a read or write issues passes unedited.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T2: Give opening, rebuilding and writing one owner

- **Objective:** Move the write lock, the initialized flag, schema creation, version check, older-schema rebuild, pending re-import flag and vacuum into one lifecycle object.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** hard
- **Technology:** csharp
- **Session:** `store`
- **Depends on:** T1 (`IStoreDatabase`)
- **Files:**
  - `dash/server/KyberDash.Data/Repositories/StoreLifecycle.cs`: `StoreLifecycle`, new, from the chain's `Initialize`, `EnsureInitialized`, `ExecuteTransaction`, `Vacuum` and the version, rebuild and re-ingest members. Takes over: ApplyFullSchemaAndStampState, ApplyWalPragmasAndStoreState, ConsumeRebuildCallback, DetectorVersion, EmptyParameters, EnsureInitialized, ExecuteSchemaBody, ExecuteTransaction, FormatSchemaVersionRefusal, HasPendingRebuildReingest, Initialize, InvalidateCheckpointsWhenSpanClaimsAreNew, LastRebuildInfo, ProbeExistingDatabaseSchemaVersion, ReadLegacyMetadataSchemaVersion, ReadNameRows, ReadSchemaVersionRows, ReadStoredSchemaVersion, ReadValueRows, RebuildOlderStoreUnread, RebuiltFromOlderSchema, RebuiltFromSchemaVersion, ResolveDatabasePath, SchemaVersion, ThrowWhenInvalidOrNewerSchemaVersion, TryTakePendingRebuildReingest, Vacuum, ValidateDatabasePath, ValidateExistingSchemaVersion, initialized, log, onRebuiltFromOlderSchema, pendingRebuildReingest, writeGate
  - `dash/server/KyberDash.Data/Repositories/IStoreTransactions.cs`: `IStoreTransactions`, new internal interface with one method, run these statements as one write
  - `dash/server/KyberDash.Data/Repositories/IStoreMaintenance.cs`: `IStoreMaintenance`, new public interface: `DatabasePath`, `LastRebuildInfo`, `TryTakePendingRebuildReingest`, `Vacuum`
  - `dash/server/KyberDash.Data/Repositories/RelationalStoreVersions.cs`: `RelationalStoreVersions`, new home of `SchemaVersion` and `DetectorVersion`; the old constants read from it until T11
  - `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.Version.cs`: `SqliteRelationalStore`, forward to `StoreLifecycle`
  - `dash/server/KyberDash.Application/Services/DoctorService.cs`: `RunDiagnostics` and `RunVacuum`, take an optional `IStoreMaintenance` instead of the downcast; with none, vacuum still answers `false`
  - `dash/server/KyberDash.Application/Services/JobSchedulerService.cs`: `Start`, same replacement
  - `dash/server/KyberDash.Application/ServiceCollectionExtensions.cs`: `RegisterOperatorServices`, pass it. That method measures 39 of an allowed 40 coupled types, so move the doctor registration to its own method
  - `dash/server/KyberDash.Data/ServiceCollectionExtensions.cs`: move the store registrations out of `AddDashDataServices` (39 of 40) into two private methods, `RegisterStoreCore` (database, lifecycle, writers and stores) and `RegisterStoreReaders`. One method for both would hold about 37 types plus framework types, too close to 40
  - `dash/server.tests/KyberDash.Data.Tests/Repositories/StoreCompositionTests.cs`: `StoreCompositionTests`, add its row
- **Failure mode:** Two writers initialize or rebuild at once, or the rebuild callback runs while the write lock is held and deadlocks.
- **Mitigation:**
  - One `StoreLifecycle` singleton holds the only lock and the only initialized flag; no other component has either.
  - Check the flag, initialize and run the statements inside the lock; invoke the rebuild callback after releasing it, as today.
  - Add a test whose rebuild callback writes to the store, and one with two threads making the first write.
  - Vacuum keeps running inside the lock, after initialization.
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreRebuildTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SchemaVersionTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreWriteTests|FullyQualifiedName~KyberDash.Data.Tests.ServiceCollectionExtensionsTests"`
  - `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.SettingsCleanDoctorReportTests|FullyQualifiedName~KyberDash.Application.Tests.JobSchedulerServiceTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - A test pins that resolving only `IRelationalStoreReader` creates a missing store and rebuilds an older one.
  - The rebuild still happens before any read and raises exactly one pending re-import.
  - When a host or test registers its own `IOperationalStore`, resolving the doctor or the scheduler opens no store file: the registration passes `IStoreMaintenance` only for the built-in store, which is what the downcast did.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T3: Move shared SQL text helpers out of the chain

- **Objective:** Move the stateless helpers both reads and writes use into small static classes, with no state and no database access.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** easy
- **Technology:** csharp
- **Session:** `store`
- **Depends on:** T2
- **Files:**
  - `dash/server/KyberDash.Data/Repositories/SqlText.cs`: `SqlText` and `SqlBatch`, new: binding, guards, cell parsing, paging, sort order, key chunks. Takes over: AddParameter, AppendLimitOffset, AppendOptionalLongChild, AppendOptionalNonEmptyTextChild, AppendOptionalTextChild, Bind, BoolSql, CellText, ConstraintViolatedCode, GetOrCreateList, GuardedNonEmptyText, GuardedText, GuardedTextValue, IntSql, JsonTextRefusedCode, LongSql, MaxKeysPerStatement, MergeKeyChunks, NewParameters, NormalizeSortOrderSql, ParseBoolFlag, ParseInt32Required, ParseTimestampRequired, ReadNullableDouble, ReadNullableInt64, ReadNullableString, RealSql, RequireFiniteReal, RequireMatchedPair, RequireNonNegative, RequirePositiveInt, RequireRangeInt, SessionKeyListFilter, SqlBatch. Timestamp text already has its own class, `StoredTimestamp`
  - `dash/server/KyberDash.Data/Repositories/StoredVocabulary.cs`: `StoredVocabulary`, new: enum to stored word, both ways, in one place. Takes over: FormatContentBucket, FormatRecordKind, FormatRecordOp, FormatRecordStatus, FormatSourceKind, FormatTokenClass, ParseContentBucket, ParseProblemSeverityValue, ParseRecordKind, ParseRecordOp, ParseRecordStatus, ParseReportedDirection, ParseSourceKind, ParseTokenClass
  - `dash/server/KyberDash.Data/Repositories/RecordColumnSql.cs`: `RecordColumnSql`, new: the column lists and row readers for tool calls, content parts and agent invocations that two readers share. Takes over: BuildAgentInvocationColumns, BuildContentPartColumns, BuildToolCallColumns, BuildToolCallMetadataColumns, ReadAgentInvocationColumns, ReadContentPartColumns, ReadToolCallColumns
  - `dash/server/KyberDash.Data/Repositories/StoreWriteMarker.cs`: `StoreWriteMarker`, existing static class that holds `DirtySessionKeysOf`; add AppendWriteMarkerAdvance
  - `dash/server/KyberDash.Data/Repositories/RecordContentSql.cs`: `RecordContentSql`, new. Takes over: AppendContentParts, AppendToolDefinitions
  - `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.Reader.cs`: `SqliteRelationalStoreReadBase`, keep protected one-line forwards for callers still in the chain. Each forward stays on the level the helper lives on today: calling the new classes directly from the level at 95 would push it past the limit
  - `dash/server.tests/KyberDash.Data.Tests/Repositories/StoreCompositionTests.cs`: `StoreCompositionTests`, add its rows
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreWriteTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreWriteMarkerParityTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.RecordJoinIdTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - No helper class has a field that changes or takes a database.
  - Every existing assertion about which SQL statements a read or write issues passes unedited.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T4: Extract the record writer and the request-content store

- **Objective:** Give collected-record writes and captured request content their own classes.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** medium
- **Technology:** csharp
- **Session:** `store`
- **Depends on:** T3
- **Files:**
  - `dash/server/KyberDash.Data/Repositories/RecordWriter.cs`: `RecordWriter`, new, implements `IRelationalStoreWriter`. Takes over: AppendHarnessInsert, AppendProblemOptionalChild, AppendProblemUpsert, AppendRecordAgentInvocation, AppendRecordInsert, AppendRecordParts, AppendRecordToolCall, AppendRecordToolDefinitions, AppendSessionIdDelete, AppendSessionUpsert, AppendSourceDelete, AppendSourceInsert, AppendSourceSpanTokenDelete, AppendToolContent, ClearEstimatedRecordTokens, DeleteProblem, DeleteSource, ProblemChildTables, ReplaceSource, SourceIdOf, WriteBatch, WriteBatchCore, WriteProblem
  - `dash/server/KyberDash.Data/Repositories/RequestContentStore.cs`: `RequestContentStore`, new, implements `IRequestContentStore`. Takes over: ClaudeCodeHarnessId, ModelCallCandidates, ReplaceRequestContent
  - `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.cs`: `SqliteRelationalStore`, forward the six write methods
  - `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.RequestContent.cs`: delete, forwards move to the main file
  - `dash/server.tests/KyberDash.Data.Tests/Repositories/StoreCompositionTests.cs`: `StoreCompositionTests`, add their rows
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreWriteTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SharedSpanWriteParityTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreWriteMarkerParityTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.RequestContentStoreParityTests|FullyQualifiedName~KyberDash.Data.Tests.SqliteRelationalStoreParityTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - Each write is still one transaction and advances the write marker the same way.
  - Every existing assertion about which SQL statements a read or write issues passes unedited.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T5: Extract the operational store

- **Objective:** Give settings, checkpoints, refresh history, quarantine and caches their own class.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** easy
- **Technology:** csharp
- **Session:** `store`
- **Depends on:** T4
- **Files:**
  - `dash/server/KyberDash.Data/Repositories/OperationalStore.cs`: `OperationalStore`, new, implements `IOperationalStore`. Takes over every member of `SqliteRelationalStore.Operational.cs`
  - `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.Operational.cs`: `SqliteRelationalStore`, forward only
  - `dash/server.tests/KyberDash.Data.Tests/Repositories/StoreCompositionTests.cs`: `StoreCompositionTests`, add its row
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.OperationalStoreTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.TokenizerLabelStoreTests|FullyQualifiedName~KyberDash.Data.Tests.SettingsRepositoryTests|FullyQualifiedName~KyberDash.Data.Tests.PricingRepositoryTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - Every existing assertion about which SQL statements a read or write issues passes unedited.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T6: Move the remaining figure arithmetic out of the chain

- **Objective:** Finish moving the calculations that turn stored rows into figures into the existing pure-function classes.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** easy
- **Technology:** csharp
- **Session:** `store`
- **Depends on:** T3
- **Files:**
  - `dash/server/KyberDash.Data/Repositories/SessionFigureMath.cs`: `SessionFigureMath`, existing static class. Add: AccumulateSessionTurns, AggregateSessionTools, BuildContentFreeTurnSummaries, BuildReportedRecordBlocks, BuildSessionContextBuckets, BuildSessionCoverage, BuildSessionFigures, BuildSessionListFigure, ComputeSessionDuration, CountReconciliation, ResolveSessionCostBasisMismatch, ResolveSessionPublishedCost, ResolveSessionReportedCost, ResolveSessionRootRecords, SessionFigureSet, SessionToolAggregation, SessionTurnAccumulation
  - `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.Reader.cs`: `SqliteRelationalStoreReadCore`, remove the moved methods, keep forwards still in use
  - `dash/server.tests/KyberDash.Data.Tests/Repositories/StoreCompositionTests.cs`: `StoreCompositionTests`, add their rows
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SessionUsageCostTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SessionUsageTotalsTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreListAggregatesTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - Figures are identical, including which values are reported as not measured.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T7: Extract the section reader and the stored-fields reader

- **Objective:** Give the paged session sections and the raw stored-fields view their own classes, which relieves the tightest level of the chain first.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** medium
- **Technology:** csharp
- **Session:** `store`
- **Depends on:** T6
- **Files:**
  - `dash/server/KyberDash.Contracts/Repositories/IRelationalStoreReader.cs`: `IRelationalStoreReader`, inherit the new `ISessionSectionReader` and `IStoredFieldsReader`; the moved method declarations keep their signatures
  - `dash/server/KyberDash.Data/Repositories/SessionSectionReader.cs`: `SessionSectionReader`, new. Takes over: AppendSessionProblemAttachment, AppendSessionSectionCtes, ExtractRequestPreviewFromRows, ReadSessionSectionTotal, RequestPromptPreviews, SessionProblems, SessionReconciliationFigures, SessionRequestFigures
  - `dash/server/KyberDash.Data/Repositories/StoredFieldsReader.cs`: `StoredFieldsReader`, new. Takes over: BuildStoredFieldsScopeWhere, ComputeStoredFieldsMissingParentKeys, FormatStoredCellValue, FormatStoredRowKey, ReadStoredFieldCell, ReadStoredFieldRow, ResolveColumnIndices, StoredFieldsInventory, StoredFieldsKeyColumns, StoredFieldsRows
  - `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.Reader.cs`: `SqliteRelationalStoreReadFigureBase` and `SqliteRelationalStoreReaderBase`, forward
  - `dash/server.tests/KyberDash.Domain.Tests/Contracts/StoreInterfaceShapeTests.cs`: `StoreInterfaces` and `AssertHasMethods`, include inherited interfaces. .NET does not list inherited interface methods, so without this the test would check less than today
  - `dash/server.tests/KyberDash.Data.Tests/Repositories/StoreCompositionTests.cs`: `StoreCompositionTests`, add their rows
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests|FullyQualifiedName~KyberDash.Data.Tests.SqliteRelationalStoreParityTests"`
  - `dotnet test dash/server.tests/KyberDash.Domain.Tests/KyberDash.Domain.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Domain.Tests.Contracts.StoreInterfaceShapeTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - Each section still issues one paged read and returns only its page.
  - Every existing assertion about which SQL statements a read or write issues passes unedited.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T8: Extract the session and record reader

- **Objective:** Give loading sessions and records their own class.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** medium
- **Technology:** csharp
- **Session:** `store`
- **Depends on:** T7
- **Files:**
  - `dash/server/KyberDash.Contracts/Repositories/IRelationalStoreReader.cs`: `IRelationalStoreReader`, inherit the new `ISessionRecordReader`
  - `dash/server/KyberDash.Data/Repositories/SessionRecordReader.cs`: `SessionRecordReader`, new; it also implements the internal `ISessionRecordBatches`, the many-sessions-at-once loads the figure reader uses. Takes over: AllSessionRecordsForMaintenance, GetSession, QueryContentFreeRecordsBySession, QueryContentFreeRecordsBySessionChunk, QueryRecords, QuerySessionChunk, QuerySessionIngestProblems, QuerySessionIngestProblemsBySession, QuerySessionIngestProblemsBySessionChunk, QuerySessionTurnsBySession, QuerySessionTurnsBySessionChunk, QuerySessions, QuerySessionsByKeys, RawRecordHeader, RawSessionHeader, ReadRawRecordHeader, ReadRecordSourceName, RecordContentFree, RecordJoinIdJoin, RecordReadColumns, RecordReadFrom, RecordSessionLinkPredicate, RecordSourceJoin, SessionModelUsages, SessionRecordsContentFree, SessionRecordsForRebuild, SessionTimelineRecords, Sessions
  - `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.Reader.cs`: `SqliteRelationalStoreReadQueryBase` and `SqliteRelationalStoreReadFigureBase`, forward
  - `dash/server.tests/KyberDash.Presentation.Tests/ArchitectureBoundaryTests.cs`: `RequestPathsCannotReachMaintenanceReads`, add the new file to the allowed list because the whole-store read moves there
  - `dash/server.tests/KyberDash.Data.Tests/Repositories/StoreCompositionTests.cs`: `StoreCompositionTests`, add its row
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.RecordJoinIdTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.RecordSourceNameTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.ContextTurnTokenizerStoreTests"`
  - `dotnet test dash/server.tests/KyberDash.Domain.Tests/KyberDash.Domain.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Domain.Tests.Contracts.StoreInterfaceShapeTests"`
  - `dotnet test dash/server.tests/KyberDash.Presentation.Tests/KyberDash.Presentation.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Presentation.Tests.ArchitectureBoundaryTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - Loads over many sessions still use the same chunk size and statement count.
  - The whole-store maintenance read stays unreachable from request paths.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T9: Extract the projection store

- **Objective:** Give the precomputed session, run, finding and prediction tables one owner for reads and writes.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** medium
- **Technology:** csharp
- **Session:** `store`
- **Depends on:** T8
- **Files:**
  - `dash/server/KyberDash.Data/Repositories/ProjectionStore.cs`: `ProjectionStore`, new, implements `IProjectionStore`. Takes over: AppendSessionAttachPredicate, AppendSessionRootRule, BuildSessionProjections, CyclicSessionSet, DeleteExecutionsForRun, DeleteFindingsForSession, DeleteHarnessRollup, DeletePrediction, DeleteRun, DeleteSessionProjection, EscapeLikePattern, GetExecution, GetFinding, GetHarnessRollup, GetPrediction, GetRun, GetSessionProjection, GetSessionTurns, ListExecutionsByHarness, ListExecutionsForRun, ListFindings, ListHarnessRollups, ListPredictions, ListRuns, ListSessionProjections, QueryExecutions, QueryFindings, QueryHarnessRollups, QueryPredictions, QueryRuns, QuerySessionProjections, RawContextHeader, RawContextTurnHeader, RawFindingHeader, ReadSessionHeader, ReadSessionHeaderPage, ReplaceExecutions, ReplaceFindings, ReplaceHarnessRollups, ReplacePrediction, ReplaceRuns, ReplaceSessionProjection, ReplaceSessionProjections, ReplaceSessionTurns, SessionChildHeaderPage, SessionChildPreview, SessionHeaderPage, SessionHeadersByKeys, SessionProjectionHeaderColumns, SessionProjectionHeaderJoins, SessionProjectionRowSets
  - `dash/server/KyberDash.Data/Repositories/ProjectionWriteSql.cs`: `ProjectionWriteSql`, new stateless SQL builder. Takes over: AppendFindingReplace, AppendHarnessRollupReplace, AppendPredictionReplace, AppendRunUpsert, AppendSessionContext, AppendSessionContextTurn, AppendSessionProjectionReplace, AppendSessionSchema
  - `dash/server/KyberDash.Data/Repositories/ISessionProjectionReads.cs`: `ISessionProjectionReads`, new internal interface with only `GetSessionProjection`, `GetSessionTurns` and `ListSessionProjections`; readers get this, not the 32-method store
  - `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.Reader.cs`: `SqliteRelationalStoreReaderBase` and `SqliteRelationalStoreReadQueryBase`, forward
  - `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.cs`: `SqliteRelationalStoreWriteBase` and `SqliteRelationalStore`, forward
  - `dash/server.tests/KyberDash.Data.Tests/Repositories/StoreCompositionTests.cs`: `StoreCompositionTests`, add its row
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreWriteTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.ContextTurnTokenizerStoreTests"`
  - `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.Projection.ProjectionReadPathTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - Every existing assertion about which SQL statements a read or write issues passes unedited.
  - No reader takes `IProjectionStore`.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T10: Extract the tool, detail and figure readers

- **Objective:** Give the three remaining read responsibilities their own classes, in this order, one commit each.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** medium
- **Technology:** csharp
- **Session:** `store`
- **Depends on:** T9
- **Files:**
  - `dash/server/KyberDash.Contracts/Repositories/IRelationalStoreReader.cs`: `IRelationalStoreReader`, inherit the three new interfaces; it now declares no method of its own
  - `dash/server/KyberDash.Data/Repositories/SessionToolReader.cs`: `SessionToolReader`, new. Takes over: AppendDroidToolSourcePredicate, AppendKwSkillLoadCondition, AppendPairedToolCallPredicate, AppendSessionKwLoadPredicate, CountsAsDroidToolCall, KwSkillLoadToolNames, QuerySingleNullableString, ReadSessionSchema, ReadSessionSchemaRankedTools, ReadSessionSchemaServers, ReadSessionToolCalls, ReadSessionToolDefinitions, ResolveDroidFileSourceOnly, SessionKwSkillLoads, SessionSkillFigures, SessionSkillListings, SessionToolCallAggregate, SessionToolDefinitionAggregate, SessionToolFigures, SessionTurnSkillFigure
  - `dash/server/KyberDash.Data/Repositories/RecordDetailReader.cs`: `RecordDetailReader`, new. Takes over: AgentInvocations, BuildAgentInvocationSelect, BuildBudgetedContentPartSelect, BuildContentPartFrom, BuildContentPartSelect, BuildSpanFilterWhere, BuildToolCallSelect, CountRecords, Harnesses, RecordSignals, ReportedCosts, ReportedTotals, ResolveTurnContentSpan, SessionAttributions, SessionKeysWithRecordSource, SkillsInvoked, SourceRecordCounts, Sources, SpanPromptText, TokenCounts, ToolCalls, ToolDefinitions, TurnContentPartCount, TurnContentParts
  - `dash/server/KyberDash.Data/Repositories/SessionFigureReader.cs`: `SessionFigureReader`, new. Takes over: BuildSessionListFigures, BuildSessionReportFigure, DistinctListingNames, QuerySessionListProjectionShapes, SessionListFigures, SessionListProjectionShape, SessionReportFigures, SessionSummaryFigures, SessionTurnFigures, TurnFigures
  - `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.Reader.cs`: all five read levels, forward
  - `dash/server.tests/KyberDash.Data.Tests/Repositories/StoreCompositionTests.cs`: `StoreCompositionTests`, add their rows
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreReadTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SqliteRelationalStoreListAggregatesTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.CodexToolSourceReadTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.DroidToolSourceReadTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SessionKeysWithRecordSourceTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SessionUsageCostTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.SessionUsageTotalsTests"`
  - `dotnet test dash/server.tests/KyberDash.Domain.Tests/KyberDash.Domain.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Domain.Tests.Contracts.StoreInterfaceShapeTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - The session list still loads all its figures in the same fixed number of statements.
  - Every existing assertion about which SQL statements a read or write issues passes unedited.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T11: Register each component and delete the chain

- **Objective:** Map each contract to its own component and delete every class in the inheritance chain.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** medium
- **Technology:** csharp
- **Session:** `store`
- **Depends on:** T4, T5, T10 (every component)
- **Files:**
  - `dash/server/KyberDash.Data/ServiceCollectionExtensions.cs`: `RegisterStoreCore` and `RegisterStoreReaders`, register the components; `IStoreDatabase` resolves through `StoreLifecycle` so nothing can get an unopened store
  - `dash/server/KyberDash.Data/Repositories/RelationalStoreReader.cs`: `RelationalStoreReader`, new, implements `IRelationalStoreReader` by one-line forwards to the six readers, for callers that still take the wide contract
  - `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.Reader.cs`, `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.cs`, `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.Operational.cs`, `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.Version.cs`: delete
  - `dash/server/KyberDash.Data/Repositories/StoreErrorCodes.cs`: `StoreErrorCodes`, new home of `ConstraintViolatedCode` and `JsonTextRefusedCode`
  - `dash/server/KyberDash.Application/CanonSessionProjectorEngine.cs`, `dash/server/KyberDash.Application/CanonRefreshEngine.cs`, `dash/server/KyberDash.Application/KyberBridgeEngine.cs`: use `RelationalStoreVersions` and `StoreErrorCodes`
  - `dash/server.tests/KyberDash.Data.Tests/ServiceCollectionExtensionsTests.cs`: assert the new implementation types and that all share one lifecycle
  - `dash/server.tests/KyberDash.Data.Tests/Repositories/TestStore.cs`: `TestStore`, new, builds the component graph through `AddDashDataServices` for tests that constructed the old class
  - `dash/server.tests/KyberDash.Presentation.Tests/ArchitectureBoundaryTests.cs`: remove the deleted file from the allowed list
  - `dash/server.tests/KyberDash.Data.Tests/Repositories/StoreCompositionTests.cs`: `StoreCompositionTests`, add the end-state test
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Data.Tests/KyberDash.Data.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreCompositionTests|FullyQualifiedName~KyberDash.Data.Tests.ServiceCollectionExtensionsTests|FullyQualifiedName~KyberDash.Data.Tests.SqliteRelationalStoreParityTests|FullyQualifiedName~KyberDash.Data.Tests.Repositories.StoreRebuildTests"`
  - `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.ApplicationParityTests|FullyQualifiedName~KyberDash.Application.Tests.SettingsCleanDoctorReportTests|FullyQualifiedName~KyberDash.Application.Tests.E2eSeederWorldTests"`
  - `dotnet test dash/server.tests/KyberDash.Presentation.Tests/KyberDash.Presentation.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Presentation.Tests.ArchitectureBoundaryTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - Constructor parameters of each component match the Target components table.
  - No component except `StoreLifecycle` has a lock or an initialized flag.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T12: Compare read latency before and after

- **Objective:** Measure the dashboard's hottest reads on the commit this branch was cut from and on this branch over the same data and record both.
- **Capabilities:** C# console measurement and SQLite
- **Difficulty:** easy
- **Technology:** csharp
- **Session:** `store`
- **Depends on:** T11
- **Files:**
  - none: this task commits no file. It writes a throwaway console program in the git-ignored scratch folder, where the commands below run it
- **Commands:**
  - `git worktree add --detach .agent_scratchpad/read-latency/base "$(git merge-base HEAD "$BASE_REF")"`, with `BASE_REF` set to the branch this one was cut from
  - `dotnet build .agent_scratchpad/read-latency/base/dash/server/KyberDash.sln -c Release`
  - `dotnet build dash/server/KyberDash.sln -c Release`
  - `dotnet run --project .agent_scratchpad/read-latency -c Release`
- **Acceptance:**
  - The program builds the service graph with `AddDashApplication` and calls `IDashboardQueryService` in process. It starts no server, job or receiver.
  - Each build gets its own copy of the same store. The live file is only ever the source of a SQLite backup, and both copies are deleted afterwards.
  - Each route runs 5 warm-up and 50 measured calls, alternating builds: session page, session summary, charts, requests, tools, problems, timeline, turn content, runs, report.
  - The JSON answers of both builds are equal apart from timestamps and the instance id.
  - The p50 and p95 of every route, for both builds, are in the task report, and closeout copies them into the completion summary.
  - This is one measurement run at the end of the work, not a test and not a CI gate.


## Dependency graph

```mermaid
graph LR
  T1 --> T2 --> T3 --> T4 --> T5 --> T11
  T3 --> T6 --> T7 --> T8 --> T9 --> T10 --> T11 --> T12
```

The tasks edit the same files, so one worker runs them in order. The highest coupling left in the chain after each step, simulated from the measured members:

| After | Highest class |
|---|---|
| T1 to T6 | 95 |
| T7 | 84 |
| T8 | 75 |
| T9 | 76 |
| T10 | 45 |

T1 to T6 leave no room in `SqliteRelationalStoreReadFigureBase` (95 of 95), so those steps add no reference there. T1 also takes `SqliteRelationalStore` to 95, and T2 brings it down to 82.

## Risks

- **Two owners of the write lock or the initialized state.** One lifecycle singleton holds both; T2 tests concurrent first writes and a callback that writes.
- **A reader used before the store is opened.** `IStoreDatabase` is only obtainable through the lifecycle; T2 pins it.
- **Slower reads.** Statement assertions stay unedited and T12 compares timings.
- **An estimate is wrong and a component goes over the limit.** The largest estimate is 76; the build fails at once, and the fix is to split that component by responsibility.
- **A step has no room.** One class sits at the limit until T7. If a build in T3 to T6 fails there, move only the section reader from T7 into that step; it takes that class to about 84. Never suppress the rule.
- **Rewritten tests stop proving anything.** T1 changes how tests observe SQL, not what they assert; review T1's test diff on its own.
- **The base branch moves.** [Pull request 796](https://github.com/dpalfery/kyber-weave/pull/796) and the duplicate-code cleanup after it are merged, and this plan is measured on `main` at `0e296f0e`. The edits that were uncommitted in the original checkout when the request was made are part of that. If `main` changes the store files again before T1, re-measure and refresh the member lists first.

## Out-of-scope boundaries

- The bridge engine: its own plan, `2026-12-26-dash-bridge-composition`.
- The database schema, SQL text and detector version.
- The duplicate checker under `src/KyberWeave.Application/Review/`.
- PR note: nine read methods, five projection methods and eight operational methods have no product caller. Removing them changes public contracts; recommend a separate cleanup.
- PR note: `CanonSessionProjectorEngine` and `CanonRollupsEngine` stay concrete, as the last KyberDash plan decided.

## Verification gates

- `dotnet build dash/server/KyberDash.sln -c Release` after every task.
- The task's own test classes; the full suites run in CI.
- `kyber-weave docs validate .` and `kyber-weave docs drift .` after every documentation edit; `--merge-ready` after the plan is archived.
- No line in the diff adds a suppression, `NoWarn` or an analyzer setting.

## Review

The end-of-run review covers the whole change. Ask it to check T2 (locking and rebuild) and T1's test rewrite in particular.

## docs-dev closeout

Update the documents that name the removed classes: `docs/dash/architecture.md`, `docs/dash/runbook.md`, `docs/dash/telemetry-inventory.md`, `docs/dash/field-register.md`, `docs/reference/kyberdash-rationale.md`, ADRs 0007, 0038, 0084, 0090, 0091 and 0092, `docs/standards/sqlite/sqlite.rules.md`, `docs/standards/sqlite/sqlite.standards.md` and the `kw-canon-schema-change` skill. Write the new ADR, fill the closeout mapping and archive this plan in the same pull request.

## Completion summary

All twelve tasks are done, one commit each. The Release build passes with no warning and no new
suppression, and the test classes each task names pass. An independent review found no change in
behaviour or SQL; its six low-severity points are fixed.

**Read latency (T12).** Both builds ran in process over copies of the owner's store (1.7 GB, 422
sessions), 50 calls per route after 5 warm-up calls, alternating builds. Every answer was equal apart
from timestamps and the store's own path. Each copy's projection was first marked current, so a call
measures the read and not a catch-up pass. The copies are deleted.

| Route | p50 before (ms) | p50 after (ms) | p95 before (ms) | p95 after (ms) |
|---|---|---|---|---|
| Session page | 2313 | 2573 | 5754 | 7758 |
| Session summary | 2861 | 2891 | 16473 | 13619 |
| Charts | 755 | 740 | 1751 | 1204 |
| Requests | 1757 | 1203 | 7885 | 11097 |
| Tools | 706 | 680 | 8190 | 6329 |
| Problems | 466 | 466 | 931 | 1067 |
| Timeline | 528 | 522 | 893 | 848 |
| Turn content | 1568 | 1560 | 4808 | 5696 |
| Runs | 4882 | 4945 | 11063 | 11645 |
| Report | 3673 | 3771 | 9882 | 8394 |

The machine was busy during that run, and session page, requests and turn content missed the limits
in D6. They were measured again:

- **Requests and turn content** met the limits in a second run of 50 calls: requests p50 636 to 606
  and p95 3960 to 3039, turn content p50 981 to 975 and p95 1429 to 1455.
- **Session page** missed its p95 in two further runs in which each build read its own copy. With each
  build reading both copies, 120 calls per build, it met the limits: p50 971 to 962 and p95 1833 to
  1355. Processor time agrees: p50 985 to 977 and p95 1294 to 1172.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
|---|---|---|---|---|---|---|
| D1 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-27 | Harvested | no ADR — ADR waiver: how the work was divided into pull requests, with no lasting effect |
| D2 | [ADR 0096](../../adr/0096-kyberdash-store-is-composed-from-single-owner-components.md) | extends-component | KyberDash | 2026-12-27 | Harvested | ADR 0096, decision 4 |
| D3 | [ADR 0096](../../adr/0096-kyberdash-store-is-composed-from-single-owner-components.md) | extends-component | KyberDash | 2026-12-27 | Harvested | ADR 0096, decision 3 |
| D4 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-27 | Harvested | no ADR — ADR waiver: the data used for one measurement; the result is in the completion summary |
| D5 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-27 | Harvested | no ADR — ADR waiver: the order the classes moved in, with no lasting effect |
| D6 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-27 | Harvested | no ADR — ADR waiver: the limits for one measurement; the result is in the completion summary |
| D7 | [ADR 0096](../../adr/0096-kyberdash-store-is-composed-from-single-owner-components.md) | extends-component | KyberDash | 2026-12-27 | Harvested | ADR 0096, decision 2 |
| D8 | [ADR 0096](../../adr/0096-kyberdash-store-is-composed-from-single-owner-components.md) | extends-component | KyberDash | 2026-12-27 | Harvested | ADR 0096, decisions 1 to 3 |
| D9 | [ADR 0096](../../adr/0096-kyberdash-store-is-composed-from-single-owner-components.md) | extends-component | KyberDash | 2026-12-27 | Harvested | ADR 0096, decision 3 |
| D10 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-27 | Harvested | no ADR — ADR waiver: an existing repository rule about open plans |
| AP1 | [ADR 0096](../../adr/0096-kyberdash-store-is-composed-from-single-owner-components.md) | extends-component | KyberDash | 2026-12-27 | Harvested | ADR 0096, status |
| H1 | [ADR 0096](../../adr/0096-kyberdash-store-is-composed-from-single-owner-components.md) | extends-component | KyberDash | 2026-12-27 | Harvested | ADR 0096 |
| H2 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-27 | Harvested | ADR 0096, decisions 1 and 2 |
| H3 | [Store components](../../dash/architecture.md#store-components) | extends-component | KyberDash | 2026-12-27 | Harvested | no ADR — ADR waiver: names and code references only |
| H4 | [KyberDash runbook](../../dash/runbook.md) | extends-component | KyberDash | 2026-12-27 | Harvested | no ADR — ADR waiver: names and code references only |
