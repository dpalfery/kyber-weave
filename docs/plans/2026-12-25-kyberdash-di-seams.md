---
id: plans/2026-12-25-kyberdash-di-seams
title: KyberDash constructor injection and interface seams
doc-type: plan
status: draft
component: KyberDash
owner: dpalfery
last-reviewed: 2026-12-25
task-file: none
documentation-impact: extends-component
impact-components:
  - KyberDash
---

# KyberDash constructor injection and interface seams

Status: Ready
Date: 2026-12-25
Goal: Make KyberDash's harness-source registry, ingestion writer, and refresh/ingestion/capture services depend on injected interfaces and required seams instead of concrete types and ambient fallbacks.

## Request

A review of `dash/server` found that, while the 15 Application services implement interfaces and are registered through `TryAddSingleton<I…>` factories, the surrounding wiring does not hold to the same rule:

- R1: `HarnessSourceRegistry` has no interface, takes an optional `IHarnessSqliteSource` (defaulting to a newly built `MicrosoftDataSqliteHarnessSource`), and is consumed as a concrete type by `CanonRefreshEngine`, `TranscriptIngestionService`, and `TranscriptReaderRepository` (the last builds its own registry in its constructor).
- R2: `BoundedIngestWriter` is constructed with `new` inside `OtlpCollectorService`, and in turn constructs `ClaudeRequestBodyCorrelator`; neither is registered in DI.
- R3: `CanonRefreshEngine`, `TranscriptIngestionService`, and `CaptureService` take optional `IHarnessFileSystem` / home-directory / clock parameters and fall back to `PhysicalHarnessFileSystem.Instance`, `Environment.GetFolderPath(UserProfile)`, and `TimeProvider.System` inside the class, so the seam is bypassed whenever a caller omits the argument (including the DI registrations for `CaptureService`).
- R4: `SqliteRelationalStore` has convenience constructors that force `fileSystem: null` (falling back to `PhysicalRelationalStoreFileSystem.Instance` in a base ctor), and the live `KyberDash.Data` `PricingRepository` takes an optional store, silently skipping its pricing-provider registration when null.
- R5: `KyberDash.Application/Repositories/PricingRepository` is a duplicate, parameterless, static-cache implementation that is registered nowhere and constructed nowhere in `dash/server`.
- R6: No behaviour changes: refresh, ingestion, capture, OTLP ingestion, and store semantics stay identical; only construction and dependency shape change.

## Decisions

| ID | Question | Answer / decision | Mitigating and supporting information | Status / approval provenance |
|---|---|---|---|---|
| D1 | Should `HarnessSourceRegistry` get an interface? | Yes: add `IHarnessSourceRegistry` in `KyberDash.Data.Collector.Sources` covering `Resolve`, `GetReader`, `DiscoverAll`, `DiscoverForHarness`, `IsExcluded`, `IsOtlpOnly`; require `IHarnessSqliteSource` in the constructor (drop the `?? CreateDefault()` default). Readers stay assembled inside the registry — it is a registry/factory, and its readers need home/limits arguments DI does not supply. | Consumers only use those six members. Keeping reader assembly in the registry avoids registering 30+ reader types with bespoke arguments. | Recommended — accepted by the owner with "do it" (2026-12-25) |
| D2 | Should the engines (`CanonSessionProjectorEngine`, `CanonRollupsEngine`, `KyberBridgeEngine`) get interfaces? | No, in this slice. They stay concrete internal orchestration types. | Their constructors already take interfaces; they are consumed only inside Application. `KyberBridgeEngine` has roughly a hundred public members, so an interface would mirror the whole class for no test benefit today. Revisit if a test needs to fake the bridge. | Recommended — accepted by the owner with "do it" (2026-12-25) |
| D3 | Should `BoundedIngestWriter` get an interface and DI registration? | Yes: add `IBoundedIngestWriter` to `KyberDash.Contracts.Services` (pending bytes/count, `TryEnqueueSpans`/`TryEnqueueLogs`/`TryEnqueueMetrics`, `FlushRelational`), register it as a singleton built from `ITranscriptIngestionService`, `TimeProvider`, and `IRequestContentStore`, and have `OtlpCollectorService` take the interface. Its own optional parameters stay optional — a null ingestion is a documented buffering-only mode used by `CanonIngestTests`. | `OtlpCollectorService` uses only those members. `ClaudeRequestBodyCorrelator` stays built inside the writer from the writer's own injected dependencies, like `CachedTokenCounter` inside `CanonSessionProjectorEngine`. | Recommended — accepted by the owner with "do it" (2026-12-25) |
| D4 | Should `Func<DateTimeOffset>` clocks become `TimeProvider`? | Yes for `CanonRefreshEngine` and `TranscriptIngestionService`: add a required `TimeProvider`, derive the clock from it, and remove the `Func<DateTimeOffset>? clock` parameter. `CaptureService` already takes `TimeProvider`; only its optionality is removed. | Every other service already uses `TimeProvider`; tests use `ManualTimeProvider` (Application.Tests) for fixed instants. | Recommended — accepted by the owner with "do it" (2026-12-25) |
| D5 | Where does the home directory come from in production? | The composition root only: `AddDashApplication` resolves `Environment.GetFolderPath(UserProfile)` once and passes it (as a value, or a constant `Func<string>` for `CaptureService`) into the three services. `DashOptions` gains no new field. | Ambient reads are legitimate at a composition root; they are a defect inside services. `ServerStateRepository.ResolveStateDirectory` keeps its existing static resolution for state directories. | Recommended — accepted by the owner with "do it" (2026-12-25) |
| D6 | Should `SqliteRelationalStore` keep convenience constructors? | No: drop the `(databasePath, circuitBreaker)` and `(DashOptions, circuitBreaker)` overloads and the protected ctor without a file system; every public and protected constructor takes an explicit `IRelationalStoreFileSystem`. Update `SeamSqliteRelationalStore` and the two tests that used the dropped overloads to pass `PhysicalRelationalStoreFileSystem.Instance`. | DI already passes the seam; only two tests used the convenience forms. | Recommended — accepted by the owner with "do it" (2026-12-25) |
| D7 | Should `MenubarService` file work get a file-system seam, and should `Guid.NewGuid()` run ids get an id seam? | No, deferred. | `MenubarService` installs tray bundles on disk and needs a new general file-system abstraction, not `IHarnessFileSystem`. No `IIdGenerator` exists in KyberDash; adding one for three run-id sites is disproportionate. Recorded here so the omission is a decision, not an oversight. | Recommended — accepted by the owner with "do it" (2026-12-25) |
| D8 | What happens to the duplicate `Application` `PricingRepository`? | Delete `dash/server/KyberDash.Application/Repositories/PricingRepository.cs`; the `KyberDash.Data` one is the live implementation. Make its `IOperationalStore` constructor parameter required. | Verified: no registration and no `new PricingRepository` in `dash/server` for the Application copy; the Data copy is the one registered and tested. | Recommended — accepted by the owner with "do it" (2026-12-25) |

## Design harvest

| ID | Fact | Target component | Target doc type |
|---|---|---|---|
| H1 | `IHarnessSourceRegistry` (in `KyberDash.Data.Collector.Sources`) is the consumer-facing contract for harness source discovery; `HarnessSourceRegistry` requires an `IHarnessSqliteSource`. | KyberDash | architecture |
| H2 | `IBoundedIngestWriter` (in `KyberDash.Contracts.Services`) is the OTLP ingestion queue contract; `OtlpCollectorService` depends on it, never on `new BoundedIngestWriter`. | KyberDash | architecture |
| H3 | `CanonRefreshEngine`, `TranscriptIngestionService`, and `CaptureService` take required `IHarnessFileSystem`, home directory, and `TimeProvider`; the composition root (`AddDashApplication`) supplies the home directory and registers `TimeProvider.System`. | KyberDash | architecture |
| H4 | Every `SqliteRelationalStore` constructor takes an explicit `IRelationalStoreFileSystem`; the live `PricingRepository` takes a required `IOperationalStore`. | KyberDash | architecture |

## Tasks

- T1 — Registry seam. Files: `dash/server/KyberDash.Data/Collector/IHarnessSourceReader.cs` (new `IHarnessSourceRegistry` beside `IHarnessSourceReader`, or a new file in the same namespace), `dash/server/KyberDash.Data/Collector/HarnessSourceRegistry.cs`, `dash/server/KyberDash.Data/Repositories/TranscriptReaderRepository.cs`, `dash/server/KyberDash.Application/ServiceCollectionExtensions.cs`, `dash/server/KyberDash.Application/CanonRefreshEngine.cs`, `dash/server/KyberDash.Application/Services/TranscriptIngestionService.cs`, plus test call sites. Test: `KyberDash.Data.Tests.Collector.HarnessSourceRegistryTests` and `KyberDash.Data.Tests.TranscriptReaderRepositoryTests` must pass with a registry built over `InMemoryHarnessSqliteSource`; a new assertion that `HarnessSourceRegistry` rejects a null sqlite source.
- T2 — Required seams in refresh / ingestion / capture. Files: `CanonRefreshEngine.cs`, `TranscriptIngestionService.cs`, `CaptureService.cs`, both `ServiceCollectionExtensions.cs` files (register `TimeProvider.System` with `TryAddSingleton`), and Application.Tests call sites (`ForkedTranscriptImportTests`, `RelationalIngestTests`, `NoEstimateRereadTests`, `SettingsCleanDoctorReportTests`, `OtlpCollectorServiceTests`). Test: the existing ingest/refresh test classes above, updated to pass `ManualTimeProvider` instead of `clock:` lambdas; no `PhysicalHarnessFileSystem.Instance` or `Environment.GetFolderPath` remains in the three classes.
- T3 — DI-registered ingestion writer. Files: new `IBoundedIngestWriter` in `dash/server/KyberDash.Contracts/Services/`, `dash/server/KyberDash.Application/BoundedIngestWriter.cs`, `dash/server/KyberDash.Application/Services/OtlpCollectorService.cs`, `dash/server/KyberDash.Application/ServiceCollectionExtensions.cs`, `dash/server.tests/KyberDash.Application.Tests/OtlpCollectorServiceTests.cs` (its `Ingestion`/`Collector` harness builds the collector through the new registration shape). Test: `KyberDash.Application.Tests.OtlpCollectorServiceTests` and `KyberDash.Domain.Tests.CanonIngestTests` (buffering-only `new BoundedIngestWriter()` mode unchanged).
- T4 — Store constructor and duplicate cleanup. Files: `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.cs`, `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.Reader.cs` (protected ctor chain), `dash/server/KyberDash.Data/Repositories/PricingRepository.cs`, delete `dash/server/KyberDash.Application/Repositories/PricingRepository.cs`, test seams `SeamSqliteRelationalStore`, `SqliteRelationalStoreParityTests`, `SqliteRelationalStoreWriteTests`. Test: `KyberDash.Data.Tests.Repositories.SqliteRelationalStoreWriteTests`, `KyberDash.Data.Tests.SqliteRelationalStoreParityTests`, `KyberDash.Data.Tests.PricingRepositoryTests`.

## Test plan

- Test-first per task: write or adjust the test, run it and see it fail, implement, run it again — using `dotnet test` filtered to the named test classes (non-zero count required).
- Per-task gates: `kyber-weave review gates . --agent dev-medium --paths <each changed file>` until clean.
- No full suite from this run; the full `dash/server/KyberDash.sln` build and the touched test classes are the evidence here, plus `dotnet build dash/server/KyberDash.sln -c Release` at the end. CI runs the full suite.

## Documentation to update

From `docs_find_documents_citing_code_symbol` for the touched symbols: `docs/dash/architecture.md` (cites `HarnessSourceRegistry`, `BoundedIngestWriter`, `OtlpCollectorService`, `CanonRefreshEngine`, `TranscriptIngestionService`, `SqliteRelationalStore`), `docs/dash/runbook.md` (cites `CanonRefreshEngine`), and ADRs `docs/adr/0084-kyberdash-csharp-engine.md`, `docs/adr/0090-kyberdash-relational-store.md`, `docs/adr/0091-store-reads-are-shaped-by-their-consumer.md` (citing, not changing — they describe shipped behaviour, not constructor shapes). Harvest goes to `docs-dev` at closeout; no prose is edited by the implementer except where a code-ref line moves.

## Risks

- `HarnessSourceRegistry()` with no arguments is used by ~33 call sites, mostly tests; making the sqlite source required churns those. Mitigation: tests build the registry over `InMemoryHarnessSqliteSource` (Data.Tests) or `HarnessSourceRegistry.CreateSqliteSource(<temp state dir>)` (Application.Tests), which performs no database access until `Open`.
- `CanonRefreshEngine`'s protected/partial state in `SqliteRelationalStore` is wide; T4 touches only constructor signatures, not query code.
- `TimeProvider.System` registration must use `TryAddSingleton` in both composition roots so a host that pre-registers a clock keeps it.
- Deferred by decision D7: `MenubarService` direct file/process work and `Guid.NewGuid()` run ids.
