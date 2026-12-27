---
id: plans/2026-12-26-dash-bridge-composition
title: "KyberDash dashboard bridge: replace the inheritance chain with separate query classes"
doc-type: plan
status: current
component: KyberDash
owner: dpalfery
last-reviewed: 2026-12-27
development-mode: test-first
documentation-impact: extends-component
impact-components:
  - KyberDash
---

# KyberDash dashboard bridge: replace the inheritance chain with separate query classes

**Status: Ready, 2026-12-27.**

## Request

The background and task, verbatim. This plan covers chain 2; [the store plan](../archive/plans/2026-12-26-dash-store-composition.md) covers chain 1.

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

Every dashboard page is answered by one engine built from six classes that inherit from each other in a line, each passing on 13 constructor arguments. Merged, it would measure 174 against a limit of 95. Two helper classes also hold a reference back to the whole engine.

The goal is one class per group of pages, each receiving only what it reads. Routes, payloads and the two public service interfaces stay the same.

## Request trace

| Request instruction | Covered by | Evidence that it is met |
|---|---|---|
| Group methods by responsibility; find callers | Investigation findings; Target components | Every member is assigned to one class |
| Interfaces consumers use, and whether they are too broad | Target components; the store plan's D3 | Each class takes the small read interfaces |
| One owner for shared state | Target components; T2 | Singletons asserted in `DashboardCompositionTests` |
| Test subclasses and fakes | Investigation findings; T1 | Only the shared test host builds the engine |
| Coupling counts, estimates labelled | Investigation findings; Target components | Measured and estimated columns are named as such |
| Components with dependencies and registration, not slices that share everything | Target components; T9 | `DashboardCompositionTests` pins each constructor |
| Small shippable steps with proving tests | Tasks; Test contract; Dependency graph | Each task ends in a green build |
| Separate plans or pull requests, with a recommendation | D1 | Two plans |
| Hot read path comparison | D5; T10 | p50 and p95 per route in the completion summary |
| Risks, out of scope, owner decisions with recommendations | Risks; Out-of-scope boundaries; Decisions | Each has a recommendation |
| No suppression of CA1506 or CA1502, no `NoWarn`, no threshold change | Acceptance line of every code task; Verification gates | The build passes with both rules on |
| Follow `AGENTS.md`, `dash/AGENTS.md` and the C# rules | Decisions; Verification gates | Role-sized interfaces and injected helpers (KW-STD-CS-008) |
| Governed plan, registered, Draft, docs checks pass | This file; the plan index; the `--merge-ready` decision | Results of both docs commands |
| Do not touch the duplicate checker; do not merge the classes back | Out-of-scope boundaries; Target components | No file under `src/` is in any task |
| List overlap with the original checkout's edits as a sequencing risk | Risks | Overlapping files are named |
| Do not implement, push or open a pull request | Status: Draft | The commit holds plan files and the index only |

## Scale

`extends-component`, KyberDash. Internal structure only; no route or payload change.

## Decisions

| ID | Question | Answer / decision | Mitigating and supporting information | Status / approval provenance |
|---|---|---|---|---|
| D1 | When does this start? | After the store plan, on a branch stacked on it. | Both edit the registration file and the architecture document, and the new classes take the store plan's small read interfaces. This file moves to that branch and leaves the store branch before the store pull request opens, because a merge-ready check rejects any open plan. | ANSWERED: owner approved the recommendation, 2026-12-27 |
| D2 | Delete the engine, or keep it as a front door? | Delete `KyberBridgeEngine`. | `DashboardQueryService` already forwards nearly every method to it and `AnalyticsService` calls one, so those services can call the new classes directly. | ANSWERED: owner approved the recommendation, 2026-12-27 |
| D3 | Do the query classes get interfaces? | No. | They have one caller inside one project, and tests go through the two public services. The previous KyberDash plan kept engines concrete for the same reason. | ANSWERED: existing pattern |
| D4 | Do old methods forward during the move? | No. The service switches to the new class in the same step and the engine loses the method. | T1 moves the tests to the services first, so nothing else calls the engine. | ANSWERED: planning choice |
| D5 | What counts as "no slower"? | For each route, p50 within 10% and p95 within 15% of the base, ignoring differences under 2 ms, on the data chosen in the store plan's D4. A miss is fixed before the pull request is opened. | Same limits as the store plan. The base is this branch's merge base, so the store change is not counted twice. | ANSWERED: planning choice |
| D6 | The request says `docs validate . --merge-ready` must pass. Can it, with an open plan? | No. That mode rejects every plan still in `docs/plans/` (`KW-DOC-LIFECYCLE-003`). The Draft is checked with plain `docs validate .` and `docs drift .`; `--merge-ready` must pass at closeout, once the plan is archived. | At authoring, `--merge-ready` reports that one rule once per open plan and nothing else. | ANSWERED: repository rule |
| AP1 | Approve and execute | Approved for execution as planned. | Recorded by the finalize step, which changed no task, file scope, test row or command. | ANSWERED: owner approval, Owner, 2026-12-27: "approve both plans with your four recommendations", 2026-12-27 |

## Design harvest

| Target component | Target doc type | Section | Content to harvest |
|---|---|---|---|
| KyberDash | architecture | Dependency seams and composition root | Query classes, what each receives, and the single owners of failure and freshness state |
| KyberDash | architecture | Sections that name the engine | New class names and code references |

## Investigation findings

**Coupling, measured** with the build's own analyzer. A type fails at 96 and a method at 41.

| Class | Coupling |
|---|---|
| `KyberBridgeEngineBase` | 71 |
| `KyberBridgeEngineRowBuilders` | 77 |
| `KyberBridgeEngineHelpers` | 80 |
| `KyberBridgeEngineSessionSections` | 95 |
| `KyberBridgeEngineSections` | 79 |
| `KyberBridgeEngine` | 55 |
| `AnalyticsBridge` | 40 |
| `ReportBuilder` | 76 |

**What the levels are.** They split by size, not by page. Run queries, for example, are spread over three levels, and guarded reads sit in the lowest one because every page needs them.

**Shared state.** Five things are truly shared: the map of failed sessions with its lock, two last-fault fields, the freshness check that runs the projection engines, and the instance identity. Everything else is a constructor argument copied through each level.

**Callers.** `DashboardQueryService`, `AnalyticsService`, and `DashEndpointMappings` for page-limit constants only.

**Tests.** No test inherits from the engine. Seven files construct it, in eight places, and about 20 name it.

**Fakes.** `InMemoryRelationalStore` implements the store contracts and keeps working; the small read interfaces are parts of the wide one.

## Target components

Coupling here is an **estimate**: the measured types of the members that move, plus the classes they call. No class depends on itself through another. All live in `dash/server/KyberDash.Application/Queries/`.

| Class | Responsibility | Receives | Estimated coupling |
|---|---|---|---|
| `ProjectionHealth` | Remember which session reads failed | operational store | 17 |
| `ProjectionFreshness` | Bring precomputed data up to date before a read | projector, rollups, projection store, health | 13 |
| `SessionReads` | Read one session's figures and isolate a failure | figure, section and tool readers, pricing, health | 32 |
| `SessionPageQueries` | Session list and subagent pages | projections, figure reader, pricing, freshness, health | 40 |
| `SessionSummaryQuery` | One session's summary | projections, session reads, record detail, pricing, freshness | 41 |
| `SessionSectionQueries` | One session's paged sections and timeline | projections, session reads, readers, pricing, freshness | 64 |
| `ContentQueries` | Turn and session content | projections, session reads, record detail, freshness | 44 |
| `SkillQueries` | Skill views | projections, session reads, record reader, freshness | 38 |
| `RunQueries` | Runs and comparisons | projections, record reader, pricing, freshness, health, findings | 55 |
| `FindingQueries` | Findings, predictions, calibration | projections, record reader, clock, freshness | 42 |
| `HarnessQueries` | Harness pages | projections, operational store, record detail, freshness | 33 |
| `CoverageQueries` | Coverage page | stores, health, freshness, collector and listener state, clock | 61 |
| `StoreStatusQueries` | Version, problems, quarantine, stored fields | operational store, stored-fields reader, pricing, instance, freshness | 41 |
| `AnalyticsQueries` | Analytics operations | stores, findings, summary, freshness, clock, instance | 47 |
| `ReportQueries` | The report | stores, coverage, session reads, pricing, health, freshness, clock, instance | 84 |
| `DashboardInstance` | Version, instance id, store path | options | under 10 |
| `DashboardContract`, `ContextPayload`, `SkillPayload`, `HarnessRollupMap` | Constants and payload shaping | nothing, static | 18, 32, 25, 17 |

`DashboardQueryService` goes from 8 to about 20 coupled types, because it receives the query classes instead of one engine.

Every class is a singleton, as the engine is today, registered in a new `DashboardQueryRegistration` class: about 45 coupled types (estimate), split into two methods if one nears 40. The existing registration class measures 75 of 95, so it cannot take them. The registered classes are public and not sealed, like the engines beside them, because a public service takes them in its constructor.

This is separation rather than relocation: no class can reach the whole engine, only `ProjectionFreshness` can start a projection, only `ProjectionHealth` can touch the failure map, and no page class receives a store writer.

## Test contract (development-mode: test-first)

| Task | Test project or file | Runner command | Observable behavior | RED evidence required | GREEN acceptance |
|---|---|---|---|---|---|
| T1 | `KyberDash.Application.Tests.Analytics.AnalyticsReadPathTests`, `KyberDash.Application.Tests.Analytics.AnalyticsOperationsDetailTests`, `KyberDash.Application.Tests.Analytics.AnalyticsOperationsReadTests`, `KyberDash.Application.Tests.Analytics.AnalyticsErrorEnvelopeTests`, `KyberDash.Application.Tests.Analytics.CanonRunComparisonTests`, `KyberDash.Application.Tests.ApplicationParityTests`, `KyberDash.Application.Tests.ReceiverCoverageTests`, `KyberDash.Application.Tests.SettingsCleanDoctorReportTests`, `KyberDash.Application.Tests.Sessions.SessionSectionEndpointsTests`, `KyberDash.Application.Tests.Sessions.SessionListPagingTests`, `KyberDash.Application.Tests.Sessions.SessionKwSkillLoadsTests`, `KyberDash.Application.Tests.Projection.ProjectionReadPathTests`, `KyberDash.Application.Tests.Projection.FindingPredictionProjectionTests`, `KyberDash.Application.Tests.DashboardCompositionTests` | `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsReadPathTests\|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsOperationsDetailTests\|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsOperationsReadTests\|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsErrorEnvelopeTests\|FullyQualifiedName~KyberDash.Application.Tests.Analytics.CanonRunComparisonTests\|FullyQualifiedName~KyberDash.Application.Tests.ApplicationParityTests\|FullyQualifiedName~KyberDash.Application.Tests.ReceiverCoverageTests\|FullyQualifiedName~KyberDash.Application.Tests.SettingsCleanDoctorReportTests\|FullyQualifiedName~KyberDash.Application.Tests.Sessions.SessionSectionEndpointsTests\|FullyQualifiedName~KyberDash.Application.Tests.Sessions.SessionListPagingTests\|FullyQualifiedName~KyberDash.Application.Tests.Sessions.SessionKwSkillLoadsTests\|FullyQualifiedName~KyberDash.Application.Tests.Projection.ProjectionReadPathTests\|FullyQualifiedName~KyberDash.Application.Tests.Projection.FindingPredictionProjectionTests\|FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests"` | The same requests give the same payloads through `IDashboardQueryService` and `IAnalyticsService`. | `DashboardCompositionTests.OnlyTheTestHostConstructsTheEngine` fails, naming the seven test files that do. | All listed classes pass with their payload assertions unedited. |
| T2 | `KyberDash.Application.Tests.DashboardCompositionTests`, `KyberDash.Application.Tests.Projection.ProjectionReadPathTests`, `KyberDash.Application.Tests.Sessions.SessionSectionEndpointsTests`, `KyberDash.Application.Tests.Analytics.AnalyticsReadPathTests`, `KyberDash.Application.Tests.Sessions.ContextTurnTokenizerLabelTests`, `KyberDash.Application.Tests.ReceiverCoverageTests` | `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests\|FullyQualifiedName~KyberDash.Application.Tests.Projection.ProjectionReadPathTests\|FullyQualifiedName~KyberDash.Application.Tests.Sessions.SessionSectionEndpointsTests\|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsReadPathTests\|FullyQualifiedName~KyberDash.Application.Tests.Sessions.ContextTurnTokenizerLabelTests\|FullyQualifiedName~KyberDash.Application.Tests.ReceiverCoverageTests"` | A failed read of one session is still reported for that session only and still shows on the coverage page. | `DashboardCompositionTests` rows fail. | All listed classes pass. |
| T3 | `KyberDash.Application.Tests.DashboardCompositionTests`, `KyberDash.Application.Tests.Projection.FindingPredictionProjectionTests`, `KyberDash.Application.Tests.Analytics.CanonRunComparisonTests`, `KyberDash.Application.Tests.ApplicationParityTests` | `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests\|FullyQualifiedName~KyberDash.Application.Tests.Projection.FindingPredictionProjectionTests\|FullyQualifiedName~KyberDash.Application.Tests.Analytics.CanonRunComparisonTests\|FullyQualifiedName~KyberDash.Application.Tests.ApplicationParityTests"` | The moved routes answer from their own class. | `DashboardCompositionTests` rows for the new classes fail. | All listed classes pass. |
| T4 | `KyberDash.Application.Tests.DashboardCompositionTests`, `KyberDash.Application.Tests.Sessions.SessionKwSkillLoadsTests`, `KyberDash.Application.Tests.Sessions.SessionSectionEndpointsTests`, `KyberDash.Application.Tests.ApplicationParityTests` | `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests\|FullyQualifiedName~KyberDash.Application.Tests.Sessions.SessionKwSkillLoadsTests\|FullyQualifiedName~KyberDash.Application.Tests.Sessions.SessionSectionEndpointsTests\|FullyQualifiedName~KyberDash.Application.Tests.ApplicationParityTests"` | The moved routes answer from their own class. | `DashboardCompositionTests` rows for the new classes fail. | All listed classes pass. |
| T5 | `KyberDash.Application.Tests.DashboardCompositionTests`, `KyberDash.Application.Tests.Sessions.SessionSectionEndpointsTests`, `KyberDash.Application.Tests.Sessions.ContextTurnTokenizerLabelTests`, `KyberDash.Application.Tests.Analytics.AnalyticsReadPathTests` | `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests\|FullyQualifiedName~KyberDash.Application.Tests.Sessions.SessionSectionEndpointsTests\|FullyQualifiedName~KyberDash.Application.Tests.Sessions.ContextTurnTokenizerLabelTests\|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsReadPathTests"` | The moved routes answer from their own class. | `DashboardCompositionTests` rows for the new classes fail. | All listed classes pass. |
| T6 | `KyberDash.Application.Tests.DashboardCompositionTests`, `KyberDash.Application.Tests.Sessions.SessionListPagingTests`, `KyberDash.Application.Tests.Analytics.AnalyticsReadPathTests`, `KyberDash.Application.Tests.ApplicationParityTests` | `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests\|FullyQualifiedName~KyberDash.Application.Tests.Sessions.SessionListPagingTests\|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsReadPathTests\|FullyQualifiedName~KyberDash.Application.Tests.ApplicationParityTests"` | The moved routes answer from their own class. | `DashboardCompositionTests` rows for the new classes fail. | All listed classes pass. |
| T7 | `KyberDash.Application.Tests.DashboardCompositionTests`, `KyberDash.Application.Tests.ReceiverCoverageTests`, `KyberDash.Application.Tests.ApplicationParityTests`, `KyberDash.Application.Tests.SettingsCleanDoctorReportTests` | `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests\|FullyQualifiedName~KyberDash.Application.Tests.ReceiverCoverageTests\|FullyQualifiedName~KyberDash.Application.Tests.ApplicationParityTests\|FullyQualifiedName~KyberDash.Application.Tests.SettingsCleanDoctorReportTests"` | The moved routes answer from their own class. | `DashboardCompositionTests` rows for the new classes fail. | All listed classes pass. |
| T8 | `KyberDash.Application.Tests.DashboardCompositionTests`, `KyberDash.Application.Tests.Analytics.AnalyticsOperationsDetailTests`, `KyberDash.Application.Tests.Analytics.AnalyticsOperationsReadTests`, `KyberDash.Application.Tests.Analytics.AnalyticsErrorEnvelopeTests`, `KyberDash.Application.Tests.Analytics.AnalyticsReadPathTests`, `KyberDash.Application.Tests.AnalyticsServiceOperationsTests`, `KyberDash.Application.Tests.SettingsCleanDoctorReportTests` | `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests\|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsOperationsDetailTests\|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsOperationsReadTests\|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsErrorEnvelopeTests\|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsReadPathTests\|FullyQualifiedName~KyberDash.Application.Tests.AnalyticsServiceOperationsTests\|FullyQualifiedName~KyberDash.Application.Tests.SettingsCleanDoctorReportTests"` | The moved routes answer from their own class. | `DashboardCompositionTests` rows for the new classes fail. | All listed classes pass. |
| T9 | `KyberDash.Application.Tests.DashboardCompositionTests`, `KyberDash.Application.Tests.ApplicationParityTests`, `KyberDash.Application.Tests.AnalyticsServiceOperationsTests`, `KyberDash.Presentation.Tests.ArchitectureBoundaryTests` | `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests\|FullyQualifiedName~KyberDash.Application.Tests.ApplicationParityTests\|FullyQualifiedName~KyberDash.Application.Tests.AnalyticsServiceOperationsTests"`; `dotnet test dash/server.tests/KyberDash.Presentation.Tests/KyberDash.Presentation.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Presentation.Tests.ArchitectureBoundaryTests"` | The dashboard services depend only on query classes; no query class inherits from another. | `DashboardCompositionTests.NoDashboardQueryClassInheritsFromAnotherProductClass` fails, naming the chain. | All listed classes pass and `KyberBridgeEngine` appears nowhere in `dash/server`. |
| T10 | none: measurement only | see the task | Both builds answer the same reads with the same payload and comparable speed. | Not applicable. | The limits in D5 hold. |

## Tasks

### T1: Test the dashboard through its public services

- **Objective:** Move tests off the engine class and onto the two public services, so later steps can remove engine methods without editing tests.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** medium
- **Technology:** csharp
- **Session:** `bridge`
- **Depends on:** none
- **Files:**
  - `dash/server.tests/KyberDash.Application.Tests/Fakes/DashboardTestHost.cs`: `DashboardTestHost`, new: builds both services over supplied fakes, clock and instance id. Until T2 it is the one place that constructs the engine, because the registration cannot pass a clock or an instance id yet
  - `dash/server.tests/KyberDash.Application.Tests/**/*.cs`: replace the eight `new KyberBridgeEngine(` calls and the variables typed to the engine
  - `dash/server.tests/KyberDash.Application.Tests/DashboardCompositionTests.cs`: `DashboardCompositionTests`, new
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsReadPathTests|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsOperationsDetailTests|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsOperationsReadTests|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsErrorEnvelopeTests|FullyQualifiedName~KyberDash.Application.Tests.Analytics.CanonRunComparisonTests|FullyQualifiedName~KyberDash.Application.Tests.ApplicationParityTests|FullyQualifiedName~KyberDash.Application.Tests.ReceiverCoverageTests|FullyQualifiedName~KyberDash.Application.Tests.SettingsCleanDoctorReportTests|FullyQualifiedName~KyberDash.Application.Tests.Sessions.SessionSectionEndpointsTests|FullyQualifiedName~KyberDash.Application.Tests.Sessions.SessionListPagingTests|FullyQualifiedName~KyberDash.Application.Tests.Sessions.SessionKwSkillLoadsTests|FullyQualifiedName~KyberDash.Application.Tests.Projection.ProjectionReadPathTests|FullyQualifiedName~KyberDash.Application.Tests.Projection.FindingPredictionProjectionTests|FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - No product file changes in this step.
  - Analytics tests that read the status code and envelope get both from `AnalyticsExecutionResult`.

### T2: Give shared dashboard state one owner each

- **Objective:** Extract the failure record, the freshness check, the instance identity and the fault-isolating reads.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** hard
- **Technology:** csharp
- **Session:** `bridge`
- **Depends on:** T1
- **Files:**
  - `dash/server/KyberDash.Application/Queries/DashboardContract.cs`: `DashboardContract`, new public static class: page limits, contract version, paging, date format, JSON options. Takes over: ApiContractVersion, CamelCaseJsonOptions, CompareRecords, ContentResponseBudget, DefaultSectionPageLimit, DefaultSessionPageLimit, DefaultSubagentPageLimit, ExtractUsdCost, MixedTokenizer, NormalizeHarnessFilter, NormalizeSectionOrder, NormalizeSessionSearch, NotMeasurableBlock, PageOf, PageOffset, PagingEnvelope, ProjectionFailedStatus, ReportedTotalOnlyNote, SubagentPreviewLimit, TimestampFormat, ToTurnDto, TruncateUtf8
  - `dash/server/KyberDash.Application/Queries/DashboardInstance.cs`: `DashboardInstance`, new: version, instance id, store path
  - `dash/server/KyberDash.Application/Queries/ProjectionHealth.cs`: `ProjectionHealth`, new: failure map, its lock, last-pass and last-batch faults. Takes over: BuildProjectionHealth, ClearBatchedReadFault, IsSessionReadFault, IsTransientStoreFault, RecordBatchedReadFault, RecordProjectionFailure, lastBatchedReadFault, lastProjectionPassFault, projectionFailureLock, projectionFailures
  - `dash/server/KyberDash.Application/Queries/ProjectionFreshness.cs`: `ProjectionFreshness`, new: `EnsureProjected`, the only class here that holds the two projection engines, with one narrow member for the run rollups. Takes over: EnsureProjected, projector
  - `dash/server/KyberDash.Application/Queries/SessionReads.cs`: `SessionReads`, new: the twelve near-identical guarded reads over one private helper. Takes over: ReadSessionSummaryFigures, TrySessionKwSkillLoads, TrySessionProblems, TrySessionReconciliationFigures, TrySessionRequestFigures, TrySessionSkillFigures, TrySessionSkillListings, TrySessionTimelineTree, TrySessionToolFigures, TrySessionTurnFigures, TrySessionTurnSkillFigure, TryTurnFigures
  - `dash/server/KyberDash.Application/Queries/SkillPayload.cs`: `SkillPayload`, new, stateless. Takes over: BuildSkillsPayload, BuildTurnSkillsEntry, CollectSkillCounts, InvokedSideForUnprojected, ListedSide, OfferedToolNames, ServedSkillNames
  - `dash/server/KyberDash.Application/Queries/ContextPayload.cs`: `ContextPayload`, new, stateless. Takes over: AddTokenizerLabels, AddTranscriptOmissionTelemetry, BuildContextEdge, BuildContextPayload, BuildStoredContextTurn, IsGenericFallbackMeasurability
  - `dash/server/KyberDash.Application/Queries/HarnessRollupMap.cs`: `HarnessRollupMap`, new, stateless. Takes over: ComputeFieldCoverageOf, MetricTagOf, ToHarnessRollupRow
  - `dash/server/KyberDash.Application/KyberBridgeEngine.cs`: `KyberBridgeEngineBase`, hold them and forward to them. Add nothing to `KyberBridgeEngineSessionSections`: it measures 95, the highest value that passes
  - `dash/server/KyberDash.Api/Endpoints/DashEndpointMappings.cs`: read the page limits from `DashboardContract`
  - `dash/server/KyberDash.Application/Queries/DashboardQueryRegistration.cs`: `DashboardQueryRegistration`, new internal static class with `AddDashboardQueries`, using constructor injection so each registration names one type. The existing `ServiceCollectionExtensions` measures 75 of 95 and cannot take about 20 more classes
  - `dash/server/KyberDash.Application/ServiceCollectionExtensions.cs`: `RegisterEngines`, call `AddDashboardQueries` and pass the engine its shared objects
  - `dash/server.tests/KyberDash.Application.Tests/Fakes/DashboardTestHost.cs`: `DashboardTestHost`, build both services through `AddDashApplication` over the supplied fakes, now that the clock and `DashboardInstance` can be registered
  - `dash/server.tests/KyberDash.Application.Tests/DashboardCompositionTests.cs`: `DashboardCompositionTests`, add their rows
- **Failure mode:** Two copies of the failure map exist, so a fault recorded by one page never reaches the coverage page.
- **Mitigation:**
  - `ProjectionHealth`, `ProjectionFreshness` and `DashboardInstance` are singletons; a test asserts every consumer gets the same one.
  - The map and both fault fields stay private behind the one lock; callers use methods, never the lock.
  - Add a test that fails one session read through one component and reads the fault through the coverage route.
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests|FullyQualifiedName~KyberDash.Application.Tests.Projection.ProjectionReadPathTests|FullyQualifiedName~KyberDash.Application.Tests.Sessions.SessionSectionEndpointsTests|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsReadPathTests|FullyQualifiedName~KyberDash.Application.Tests.Sessions.ContextTurnTokenizerLabelTests|FullyQualifiedName~KyberDash.Application.Tests.ReceiverCoverageTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - The instance id is generated once per process.
  - The JSON of every moved route is unchanged; no assertion on a payload is edited.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T3: Extract findings and runs

- **Objective:** Give findings, predictions and calibration one class, and runs and comparisons another. This frees room in the class that is at the limit.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** easy
- **Technology:** csharp
- **Session:** `bridge`
- **Depends on:** T2
- **Files:**
  - `dash/server/KyberDash.Application/Queries/FindingQueries.cs`: `FindingQueries`, new. Takes over: GetCalibration, GetFindingById, GetFindings, GetPredictions, ToFindingRow, ToPredictionRow, TryRecordPrediction
  - `dash/server/KyberDash.Application/Queries/RunQueries.cs`: `RunQueries`, new. Takes over: BuildExecutionTree, BuildFigureIndex, BuildRunBySessionIndex, CollectTurnTools, CountFindingsByRun, ExecutionTreeNode, ExtractRunTurns, GetCompare, GetCompareRuns, GetRunById, GetRuns, IsExecutionAncestorOrSelf, ResolveComparisonRun, RunSessionFigures, SessionFiguresOf, SummarizeRunSessions, ToExecutionTreeDto
  - `dash/server/KyberDash.Application/KyberBridgeEngine.cs`: `KyberBridgeEngineHelpers`, `KyberBridgeEngineSessionSections` and `KyberBridgeEngineSections`, remove the moved methods
  - `dash/server/KyberDash.Application/Services/DashboardQueryService.cs`: `DashboardQueryService`, call the new classes for the moved routes
  - `dash/server/KyberDash.Application/Queries/DashboardQueryRegistration.cs`: `AddDashboardQueries`, register it
  - `dash/server.tests/KyberDash.Application.Tests/DashboardCompositionTests.cs`: `DashboardCompositionTests`, add their rows
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests|FullyQualifiedName~KyberDash.Application.Tests.Projection.FindingPredictionProjectionTests|FullyQualifiedName~KyberDash.Application.Tests.Analytics.CanonRunComparisonTests|FullyQualifiedName~KyberDash.Application.Tests.ApplicationParityTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - The JSON of every moved route is unchanged; no assertion on a payload is edited.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T4: Extract content and skills

- **Objective:** Give turn and session content one class and skill views another.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** easy
- **Technology:** csharp
- **Session:** `bridge`
- **Depends on:** T3
- **Files:**
  - `dash/server/KyberDash.Application/Queries/ContentQueries.cs`: `ContentQueries`, new. Takes over: AddPartDetail, BuildContentChunks, BuildContentResponse, ContentSpanResolution, GetSessionContent, GetSpanAttributes, GetTurnContent, GroupContentPartsBySpan, GroupToolCallsBySpan, ProjectionFailedContentPayload, ProjectionFailedTurnPayload, ResolveContentSpan, ServesCapturedToolResult, ToContentEntry, ToToolContentEntry, ToTurnContentEntry, ToolCallEntries, ToolInputPartKey, ToolPartEntry, ToolResultPartKey
  - `dash/server/KyberDash.Application/Queries/SkillQueries.cs`: `SkillQueries`, new. Takes over: GetSessionKwSkills, GetSessionSkills
  - `dash/server/KyberDash.Application/KyberBridgeEngine.cs`: `KyberBridgeEngineHelpers` and `KyberBridgeEngineSessionSections`, remove the moved methods
  - `dash/server/KyberDash.Application/Services/DashboardQueryService.cs`: `DashboardQueryService`, call the new classes for the moved routes
  - `dash/server/KyberDash.Application/Queries/DashboardQueryRegistration.cs`: `AddDashboardQueries`, register it
  - `dash/server.tests/KyberDash.Application.Tests/DashboardCompositionTests.cs`: `DashboardCompositionTests`, add their rows
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests|FullyQualifiedName~KyberDash.Application.Tests.Sessions.SessionKwSkillLoadsTests|FullyQualifiedName~KyberDash.Application.Tests.Sessions.SessionSectionEndpointsTests|FullyQualifiedName~KyberDash.Application.Tests.ApplicationParityTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - The JSON of every moved route is unchanged; no assertion on a payload is edited.
  - Content responses keep the 32 KiB budget and cut text at the same byte.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T5: Extract session sections

- **Objective:** Give the paged sections of one session, including the timeline, their own class.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** easy
- **Technology:** csharp
- **Session:** `bridge`
- **Depends on:** T4
- **Files:**
  - `dash/server/KyberDash.Application/Queries/SessionSectionQueries.cs`: `SessionSectionQueries`, new. Takes over: FindTimelineNode, GetSessionCharts, GetSessionProblems, GetSessionReconciliation, GetSessionRequests, GetSessionServers, GetSessionTimeline, GetSessionTools, GetTurnFigures, ReconciliationRows, RequestRows, ServerRows, TimelineRow, TimelineTreeBounds, ToolRows
  - `dash/server/KyberDash.Application/KyberBridgeEngine.cs`: `KyberBridgeEngineSessionSections`, remove the moved methods
  - `dash/server/KyberDash.Application/Services/DashboardQueryService.cs`: `DashboardQueryService`, call the new classes for the moved routes
  - `dash/server/KyberDash.Application/Queries/DashboardQueryRegistration.cs`: `AddDashboardQueries`, register it
  - `dash/server.tests/KyberDash.Application.Tests/DashboardCompositionTests.cs`: `DashboardCompositionTests`, add their rows
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests|FullyQualifiedName~KyberDash.Application.Tests.Sessions.SessionSectionEndpointsTests|FullyQualifiedName~KyberDash.Application.Tests.Sessions.ContextTurnTokenizerLabelTests|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsReadPathTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - The JSON of every moved route is unchanged; no assertion on a payload is edited.
  - A request for one section issues the same store reads as before.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T6: Extract the session list and summary

- **Objective:** Give the session list and the session summary their own classes.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** easy
- **Technology:** csharp
- **Session:** `bridge`
- **Depends on:** T5
- **Files:**
  - `dash/server/KyberDash.Application/Queries/SessionPageQueries.cs`: `SessionPageQueries`, new. Takes over: GetSessionPage, GetSubagentPage, ReadSessionPageFigures, SessionNode, ToSessionDto, ToSessionNode, TokenFigure
  - `dash/server/KyberDash.Application/Queries/SessionSummaryQuery.cs`: `SessionSummaryQuery`, new. Takes over: BuildCostBasisMismatchObject, BuildNotes, BuildSessionSummary, BuildSessionSummaryElement, BuildSessionSummaryPayload, CountUnusedTools, GetSessionSummary, ResolveContextLimitSource
  - `dash/server/KyberDash.Application/KyberBridgeEngine.cs`: `KyberBridgeEngineRowBuilders`, `KyberBridgeEngineHelpers` and `KyberBridgeEngine`, remove the moved methods
  - `dash/server/KyberDash.Application/Services/DashboardQueryService.cs`: `DashboardQueryService`, call the new classes for the moved routes
  - `dash/server/KyberDash.Application/Queries/DashboardQueryRegistration.cs`: `AddDashboardQueries`, register it
  - `dash/server.tests/KyberDash.Application.Tests/DashboardCompositionTests.cs`: `DashboardCompositionTests`, add their rows
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests|FullyQualifiedName~KyberDash.Application.Tests.Sessions.SessionListPagingTests|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsReadPathTests|FullyQualifiedName~KyberDash.Application.Tests.ApplicationParityTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - The JSON of every moved route is unchanged; no assertion on a payload is edited.
  - The session list still makes one batched figures read per page.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T7: Extract harness, coverage and store status

- **Objective:** Give harness pages, the coverage page, and store status with quarantine and problems their own classes.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** easy
- **Technology:** csharp
- **Session:** `bridge`
- **Depends on:** T6
- **Files:**
  - `dash/server/KyberDash.Application/Queries/HarnessQueries.cs`: `HarnessQueries`, new. Takes over: BuildCheckpointSummary, BuildHarnessAggregationContext, BuildHarnessSummaryDto, GetHarnessById, GetHarnesses, HarnessAggregationContext
  - `dash/server/KyberDash.Application/Queries/CoverageQueries.cs`: `CoverageQueries`, new. Takes over: BuildIngestCoverage, BuildRefreshCoverage, BuildRefreshCoverageState, FormatSourceDisplay, GetCoverage, RefreshCoverageState
  - `dash/server/KyberDash.Application/Queries/StoreStatusQueries.cs`: `StoreStatusQueries`, new. Takes over: GetMeta, GetModelCatalog, GetProblemDetail, GetProblemsPage, GetQuarantineDetail, GetQuarantinePage, GetStoredFieldRows, GetStoredFieldsInventory, GetTimeline, GetVersion, ToProblemDto
  - `dash/server/KyberDash.Application/KyberBridgeEngine.cs`: `KyberBridgeEngineHelpers` and `KyberBridgeEngineSections`, remove the moved methods
  - `dash/server/KyberDash.Application/Services/DashboardQueryService.cs`: `DashboardQueryService`, call the new classes for the moved routes
  - `dash/server/KyberDash.Application/Queries/DashboardQueryRegistration.cs`: `AddDashboardQueries`, register it
  - `dash/server.tests/KyberDash.Application.Tests/DashboardCompositionTests.cs`: `DashboardCompositionTests`, add their rows
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests|FullyQualifiedName~KyberDash.Application.Tests.ReceiverCoverageTests|FullyQualifiedName~KyberDash.Application.Tests.ApplicationParityTests|FullyQualifiedName~KyberDash.Application.Tests.SettingsCleanDoctorReportTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - The JSON of every moved route is unchanged; no assertion on a payload is edited.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T8: Extract analytics and the report

- **Objective:** Turn the two helper classes that hold a reference back to the whole engine into independent classes, which removes the circular object graph.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** medium
- **Technology:** csharp
- **Session:** `bridge`
- **Depends on:** T7
- **Files:**
  - `dash/server/KyberDash.Application/Queries/AnalyticsQueries.cs`: `AnalyticsQueries`, new. Takes over every member of `AnalyticsBridge` except its reference to the engine
  - `dash/server/KyberDash.Application/Queries/ReportQueries.cs`: `ReportQueries`, new. Takes over every member of `ReportBuilder` except its reference to the engine
  - `dash/server/KyberDash.Application/KyberBridgeEngine.cs`: `AnalyticsBridge` and `ReportBuilder`, remove the moved methods
  - `dash/server/KyberDash.Application/Services/DashboardQueryService.cs`: `DashboardQueryService`, call the new classes for the moved routes
  - `dash/server/KyberDash.Application/Queries/DashboardQueryRegistration.cs`: `AddDashboardQueries`, register it
  - `dash/server/KyberDash.Application/Services/AnalyticsService.cs`: `AnalyticsService`, call `AnalyticsQueries`
  - `dash/server.tests/KyberDash.Application.Tests/DashboardCompositionTests.cs`: `DashboardCompositionTests`, add their rows
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsOperationsDetailTests|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsOperationsReadTests|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsErrorEnvelopeTests|FullyQualifiedName~KyberDash.Application.Tests.Analytics.AnalyticsReadPathTests|FullyQualifiedName~KyberDash.Application.Tests.AnalyticsServiceOperationsTests|FullyQualifiedName~KyberDash.Application.Tests.SettingsCleanDoctorReportTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - The JSON of every moved route is unchanged; no assertion on a payload is edited.
  - The report still makes one batched figures read and one turn read per session, as its test asserts.
  - A store failure still answers 503 with the same error code.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T9: Delete the engine

- **Objective:** Remove the six chain classes and their registration.
- **Capabilities:** C# application code and xUnit tests
- **Difficulty:** easy
- **Technology:** csharp
- **Session:** `bridge`
- **Depends on:** T8
- **Files:**
  - `dash/server/KyberDash.Application/KyberBridgeEngine.cs`: delete
  - `dash/server/KyberDash.Application/ServiceCollectionExtensions.cs`: `RegisterEngines`, remove the engine registration
  - `dash/server/KyberDash.Application/CanonRecordHydration.cs`: correct the comment that names the engine
  - `dash/server.tests/KyberDash.Application.Tests/DashboardCompositionTests.cs`: `DashboardCompositionTests`, add the end-state test
- **Commands:**
  - `dotnet test dash/server.tests/KyberDash.Application.Tests/KyberDash.Application.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Application.Tests.DashboardCompositionTests|FullyQualifiedName~KyberDash.Application.Tests.ApplicationParityTests|FullyQualifiedName~KyberDash.Application.Tests.AnalyticsServiceOperationsTests"`
  - `dotnet test dash/server.tests/KyberDash.Presentation.Tests/KyberDash.Presentation.Tests.csproj -c Release --filter "FullyQualifiedName~KyberDash.Presentation.Tests.ArchitectureBoundaryTests"`
  - `dotnet build dash/server/KyberDash.sln -c Release`
- **Acceptance:**
  - Constructor parameters of each class match the Target components table.
  - No class holds a reference to a class that holds it.
  - The Release build passes with CA1506 and CA1502 on, and no suppression, `NoWarn` or threshold edit appears in the diff.

### T10: Compare read latency before and after

- **Objective:** Measure the dashboard's hottest reads on the commit this branch was cut from and on this branch over the same data and record both.
- **Capabilities:** C# console measurement and SQLite
- **Difficulty:** easy
- **Technology:** csharp
- **Session:** `bridge`
- **Depends on:** T9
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
  - Each route runs 5 warm-up and 50 measured calls, alternating builds: session page, session summary, charts, requests, tools, problems, timeline, turn content, runs, report, coverage, and the analytics query operation.
  - The JSON answers of both builds are equal apart from timestamps and the instance id.
  - The p50 and p95 of every route, for both builds, are in the task report, and closeout copies them into the completion summary.
  - This is one measurement run at the end of the work, not a test and not a CI gate.


## Dependency graph

```mermaid
graph LR
  T1 --> T2 --> T3 --> T4 --> T5 --> T6 --> T7 --> T8 --> T9 --> T10
```

The tasks edit the same file, so one worker runs them in order. The highest coupling left in the engine after each step, simulated from the measured members: 95 after T2, 88 after T3, then 76 (the report builder) until T8 removes it.

## Risks

- **Shared state is split by accident.** T2 makes each piece a singleton and tests a fault end to end.
- **No room in one class until T3.** `KyberBridgeEngineSessionSections` is at the limit, so T2 adds nothing to it.
- **A payload changes silently.** T1 keeps every payload assertion, and T10 compares the JSON of both builds.
- **`ReportQueries` is the largest class (estimate 84).** If it measures over the limit, split building the report's scope from building its figures.
- **The base moves.** [Pull request 796](https://github.com/dpalfery/kyber-weave/pull/796) is merged, and the engine classes measure the same on `main` at `0e296f0e`. The store plan also edits `dash/server/KyberDash.Application/ServiceCollectionExtensions.cs`, `SettingsCleanDoctorReportTests.cs`, `ApplicationParityTests.cs` and `docs/dash/architecture.md`. Start from the finished store branch and re-measure the engine classes before T2.

## Out-of-scope boundaries

- The store: [its own plan](../archive/plans/2026-12-26-dash-store-composition.md).
- Routes, payloads, `IDashboardQueryService` and `IAnalyticsService`.
- PR note: `IDashboardQueryService` has 41 methods. Splitting it touches every endpoint; recommend leaving it.
- PR note: `CanonSessionProjectorEngine` and `CanonRollupsEngine` stay concrete.

## Verification gates

- `dotnet build dash/server/KyberDash.sln -c Release` after every task.
- The task's own test classes; the full suites run in CI.
- `kyber-weave docs validate .` and `kyber-weave docs drift .` after every documentation edit; `--merge-ready` after the plan is archived.
- No line in the diff adds a suppression, `NoWarn` or an analyzer setting.

## Review

The end-of-run review covers the whole change. Ask it to check T1's test rewrite and T2's shared state in particular.

## docs-dev closeout

Update `docs/dash/architecture.md` and any other document that names the removed classes, using `kyber-weave docs drift .` to find code references. No ADR: this follows the store plan's decision and existing patterns. Fill the closeout mapping and archive this plan in the same pull request.
