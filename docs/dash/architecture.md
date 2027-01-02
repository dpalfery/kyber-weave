---
id: dash/architecture
title: KyberDash architecture
doc-type: architecture
component: KyberDash
source-root: dash
status: current
owner: dpalfery
last-reviewed: 2027-01-02
decided-by:
  - adr/0084-kyberdash-csharp-engine
  - adr/0020-kyberdash-one-time-fork
  - adr/0031-kyberdash-capture-command-owns-harness-telemetry-keys
  - adr/0048-opencode-capture-is-a-v2-only-plugin-pipeline
  - adr/0055-factory-capture-is-a-hooks-plugin-pipeline
  - adr/0047-kyberdash-self-spawns-through-one-guarded-chokepoint
  - adr/0008-kyberdash-single-canonical-store
  - adr/0009-multi-signal-ingestion-span-shaped-record
  - adr/0010-keywords-prefix-coverage-and-oov-idf
  - adr/0011-asad-only-context-view-and-payload-contract
  - adr/0103-kyberdash-looks-up-a-context-size-last-in-a-public-model-list
  - adr/0012-progressive-disclosure-6-level-diagnostic-spine
  - adr/0013-telemetry-grounded-finding-contracts-and-waste-ranking
  - adr/0014-unclipped-turn-inspection-and-copy-out-protocol
  - adr/0015-opt-in-llm-context-review-seam
  - adr/0016-kyberdash-harness-source-refresh
  - adr/0018-kyberdash-content-retention-purge
  - adr/0033-kyberdash-surfaces-are-display-layers
  - adr/0035-kyberdash-quarantine-raw-packet-evidence
  - adr/0038-post-run-transcript-sync-subagent-hierarchy
  - adr/0041-kyberdash-retire-legacy-context-schema-routes
  - adr/0043-kyberdash-analysis-mcp-read-only-boundary
  - adr/0090-kyberdash-relational-store
  - adr/0091-store-reads-are-shaped-by-their-consumer
  - adr/0092-dashboard-views-load-by-section-and-page
  - adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn
keywords:
  - dashboard
  - codeburn
  - display layer
  - jobhost
  - desktop
  - menubar
  - projection
  - otlp
  - refresh
  - sessions
  - tool_yield
  - tool_calls
  - skills
lead: the-kyberdash-tray-dashtray
sections:
  the-kyberdash-tray-dashtray:
    keywords:
      - tauri
code-refs:
  - ReportedContextWindows
  - SessionContextWindows
  - ModelWindowLookup
  - ModelWindowList
  - IModelWindowSource
  - LiteLlmModelWindowSource
  - IModelWindowRepository
  - ModelWindowRepository
  - ModelWindowService
  - DashEndpointMappings
  - KyberBridgeEngine
  - DashboardQueryService
  - IDashboardQueryService
  - JobSchedulerService
  - JobsLease
  - OtlpCollector
  - OtlpCollectorService
  - BoundedIngestWriter
  - IBoundedIngestWriter
  - CanonIngestPipeline
  - CanonAdapters
  - IHarnessAdapter
  - AdapterRegistry
  - CanonicalRecord
  - CostBlock
  - TokenUsage
  - CanonValidation
  - CanonPricing
  - CanonSynth
  - ReaderTurn
  - CanonContextAnalysis
  - CanonFindings
  - CanonRollupsEngine
  - CanonSessionProjectorEngine
  - CanonRefreshEngine
  - CleanService
  - SettingsService
  - CanonDbPath
  - CachedTokenCounter
  - FactoryHookMapper
  - FactoryKeys
  - FactoryPluginInstaller
  - McpStdioHost
  - MenubarService
  - ProcessRunner
  - IsOpencodeEnvelopeSpan
  - IsSupportedOpencodeEnvelope
  - IsDroidEnvelopeSpan
  - IsSupportedDroidEnvelope
  - MapHookEvent
  - DecodeMetricsJson
  - PurgeExpiredContent
  - ProjectIncremental
  - DedupeTwinTurns
  - GetSessionSummary
  - AnalyzeContext
  - DetectFindings
  - RefreshHarnessSources
  - RelationalSchemaCatalog
  - SchemaDdlGenerator
  - LegacyTableReplacementMap
  - StoreLifecycle
  - SqliteStoreDatabase
  - RelationalStoreVersions
  - RecordWriter
  - ProjectionStore
  - SessionProjectionReader
  - OperationalStore
  - RelationalStoreReader
  - ISessionRecordReader
  - IRecordDetailReader
  - IStoredFieldsReader
  - ISessionSectionReader
  - ISessionToolReader
  - ISessionFigureReader
  - OtlpLogMapper
  - OtlpSpanMapperCore
  - PiSpanMapper
  - TranscriptIngestionService
  - IRelationalStoreReader
  - IRelationalStoreWriter
  - IProjectionStore
  - IOperationalStore
  - CollectedBatch
  - HarnessSourceRegistry
  - IHarnessSourceRegistry
  - IHarnessSourceReader
  - PricingRepository
  - IHarnessMapper
  - ProjectIncrementalForReads
  - SessionAttributions
  - SessionRecordsForRebuild
  - AllSessionRecordsForMaintenance
  - SessionListFigures
  - SessionHeaderPage
  - SessionChildHeaderPage
  - SessionChildPreview
  - SessionHeadersByKeys
  - SessionSummaryFigures
  - SessionTurnFigures
  - TurnFigures
  - SessionRequestFigures
  - SessionReconciliationFigures
  - SessionProblems
  - SessionToolFigures
  - SessionSkillFigures
  - SessionTimelineRecords
  - StoredFieldsInventory
  - StoredFieldsInventoryView
  - StoredFieldsRows
  - StoredTableRows
  - RequestPromptPreviews
  - SpanPromptText
  - SessionReportFigures
  - SessionRecordsContentFree
  - RecordContentFree
  - TurnContentParts
  - SourceRecordCounts
  - ClaudeTranscriptMapper
  - CanonRecordHydration
---

# KyberDash architecture

KyberDash is a locally-run product that answers three questions about coding agents: what
they cost, what filled their context windows, and whether a change to either actually helped.
It reads the session files that 41 agent tools already write to disk **and** receives
OpenTelemetry spans directly, then runs the same normalization and analysis over both.

It began as a soft fork of the MIT-licensed CodeBurn project and is now a **one-time fork**:
first-party code under `dash/`, with no upstream relationship
([ADR 0020](../adr/0020-kyberdash-one-time-fork.md)). The session-file breadth came from
CodeBurn; the span analysis depth — disjoint token accounting, basis-carrying cost, context
composition, tool and schema cost, quarantine — came from the retired Python pipeline
(`agent-session-analysis-dashboard`).

The measured failures that shape several requirements — a 5.8× cost understatement, negative
fresh input on 293 of 307 spans, 25 of 1,009 spans losing a parent, 2.9 GB for 37,623 stored
spans — are recorded in [KyberDash measurable rationale](../reference/kyberdash-rationale.md).
They are correctness constraints, not style choices: they document failures that already
occurred in the Python pipeline, and a reimplementation that drops a requirement reproduces the
failure. The foundational architecture decisions — the one-time fork, the embedded receiver,
the span-shaped canonical model, single-file distribution and the C# engine cutover — are recorded in
[ADR 0020](../adr/0020-kyberdash-one-time-fork.md).

## The no-estimate rule

> KyberDash never estimates the data it collects and displays: a value the harness did not report is shown as not measured; the fix is capturing the real value. This rule applies to KyberDash (`dash/**` and `docs/dash/**`) only. One exception: token counts of text may use the model's own published tokenizer or, when the model publishes none, the closest standard local tokenizer, always labelled with the tokenizer used and whether it is the model's own; tokenization never calls an API. Every other estimate stays banned.

An estimate is any figure the harness did not report that is not exact arithmetic on reported
values: a split of a session total across calls or turns, a count from text length, a heuristic
floor, or an invented band. A cost computed from published per-token rates is a calculation, and
is described as "calculated from published rates". The rule is decided in
[honest unobservability](../rules/honest-unobservability.md#hard-rule-kyberdash-never-estimates).

## Honest token figures in the projection

Four rules decide which token figure a session shows once no figure is estimated. Each is decided in one place.

### Records keep their source

`CollectedRecord.SourceName` carries the source of every record a reader returns for projection: the OTLP
service name for an OTLP row, `codeburn/<harness_id>` for a file row. `CanonRecordHydration.Hydrate`
(`dash/server/KyberDash.Application/CanonRecordHydration.cs`) uses it instead of the placeholder `relational`,
which is what the source rules in `CanonSessionProjectorEngine` key on: `SplitDroidSessionRecords` (the
[Factory source-precedence rule](#the-factory-source-precedence-rule)), `IsFileSource`, the twin-turn collapse
(`DedupeTwinTurns`, `CollapseCluster`) and `CollapseOverlapFileJoins` (Cursor). These rules are documented for every
harness; they were silently inert for every session read back from the relational store until the source was restored.
That change is why `RelationalStoreVersions.DetectorVersion` became `6`; it is `9` today, beside
`RelationalStoreVersions.SchemaVersion` `30`. Generation `7` is described under
[Skills view contract](#skills-view-contract), generation `8` (Claude Code v2 transcript hydration) under
[Collector attribution and read-side API projection](#collector-attribution-and-read-side-api-projection),
and generation `9` (stored tool-input fingerprints carried into the duplicate-tool-call detector) under
[Pure Signals and Findings Engine](#pure-signals-and-findings-engine-canonfindings).

### Twin turns join on a vendor id, or on the session

A turn seen by both an OTLP source and a file source is one turn, and the sources never add up. `CollapseIdJoins`
joins them on ids the vendor documents: a Claude Code OTLP `llm.invoke` row and its transcript row join on the provider
`request_id` or on the Anthropic `message.id` (stored as `response_id`, schema 27; the mappers write them, and
`OtlpJoinIds` reads them from a span). Codex carries no shared id (its `auth.request_id` names an auth request), so
`PairCodexFileModelCalls` pairs them one to one on the data both sides carry: a rollout model call joins an OTLP model
call only on equal reported counters in the same session within `TwinTurnMaxSkewMs`, the earliest unpaired file call
with the earliest unpaired OTLP call. The paired file call's parts and content move onto the OTLP turn. A file call
nothing pairs with stays a turn, so calls whose counters differ are both counted until Codex exports a shared call id.
The rollout file's records still supply what OTLP lacks, such as a tool call only the file saw. A tool call both sources carry under the same
`call_id` is one call ([ADR 0009](../adr/0009-multi-signal-ingestion-span-shaped-record.md) decision 4): the reader counts it
once from the OTLP row, which supplies the call's name and outcome, and lists a KW skill load from the file row, which alone
carries the reply text; a file row wins the listing only when it is itself a KW load, so a file row that is not one leaves the OTLP load row listed. `PairedToolCall` holds the shared-call-id rule; `ToolCallSourceRule`
(`dash/server/KyberDash.Domain/ToolCallSourceRule.cs`) applies the Droid source choice first, then the shared ids among the
rows it kept, for the reader's summary read, the in-memory twin and `KyberBridgeEngine.CollectTurnTools`. The reader's tool
and KW skill-load reads apply the same order to their own rows, and `CanonSessionProjectorEngine`'s tool figures apply it
through `SplitDroidSessionRecords` and `PairedToolCall`.

### Session totals come from reported session usage

A session whose records carry no token counter of their own takes its totals from the usage the harness reported for the
whole session (`session_model_usage`), resolved by `ReportedSessionUsage.Resolve`
(`dash/server/KyberDash.Domain/ReportedSessionUsage.cs`). Per-call and per-turn figures stay not measured; nothing is split.
What a snapshot means is the harness's, so the rule reads it per harness:

| Harness | Snapshots written | Totals |
|---|---|---|
| Droid, Warp | one, at position 0 | summed across models |
| Copilot CLI | one per `session.shutdown`, each restating the CLI's cumulative per-model counters | the latest value per model and token class; a counter that goes down is the CLI resetting (compaction), the usage before the reset is in no snapshot, so the totals are not measured |
| any other harness with several snapshots | several | not measured; nothing evidences whether they restate or add up |

A figure reported with no input/output split is the `total` class (schema 26): Warp reports one, and it stays a total,
never an invented split. Mixed with split classes it is ambiguous and not measured. Copilot CLI's shutdown input is
stored as fresh input (cache-exclusive), the way the per-turn figure is. The cost of such a session is priced from
the reported usage at each model's own published rate and is described as "calculated from published rates"
(`costIsCalculated`).

### Text-derived counts carry a tokenizer label

Counts of text (tool definitions, skills, content parts, context buckets) are produced locally by `LocalTextTokenizer`
(`dash/server/KyberDash.Data/Tokenization/LocalTextTokenizer.cs`) behind the `ITextTokenizer` seam, on
`Microsoft.ML.Tokenizers` 3.0.0 with the `o200k_base` and `cl100k_base` vocabularies shipped in NuGet data packages, so a
count never reaches the network. The model's own published tokenizer is used when the library knows the model; every other model
(Claude included) gets the one standard stand-in, `o200k_base`, labelled as a stand-in. The label is stored beside the figure
(`content_part_withheld_tokenizer`, `session_context_turn_tokenizer`, `tool_definition_tokenizer`) and served as `tokenizer`
and `tokenizerIsModelOwn`, with a session-level `tokenizers` list and the value "mixed" when one figure combines several. A
stored figure with no label, or one labelled by the retired characters-per-four counter, reads as not measured. The web shows
the label ("o200k_base, standard tokenizer — not <model>'s own") and never presents a text count as an estimate. Findings built on
these counts carry no error bar and no heuristic floor, and a jump in fresh input is measured against the previous
measured turn.

### Unreported token counters stay unreported

A token class the source did not report has no `record_token_count` row. A reported zero is a row whose count is `0`.
A negative counter is an ingest problem and writes no record. Session list, summary and turn figures stay null when
no token row exists; a measured zero stays `0`. `GET /api/kyber/span/{id}/attributes` returns `tokens: null` for a
record with no token rows, and a per-class object whose omitted classes are null when only some classes were
reported. The session overview shows an em dash for a null total. `fmtMeasuredTokens` prints
`not measured` for a null figure. The turn inspector honors the API reported total and does not add reasoning into
output. The keyed whole-turn drawer reads the per-turn route. An output-only payload has `tokens: null` and
`output: 20`; the drawer shows that output and leaves missing classes as not recorded. A total is shown only when
the route sent one: the browser never adds the classes up, and an absent total reads as not recorded like any other
figure. The span inspector renders `result.tokens`, and says so when that read fails. The store already treated a missing child row as not reported
([ADR 0090](../adr/0090-kyberdash-relational-store.md)); the live receiver and the OTLP collectors now write that shape.

## High-level architecture

```mermaid
flowchart TB
    subgraph sources["Ingest sources"]
        FS["Session files<br/>41 providers, upstream parser"]
        RF["folder refresh and import<br/>harness-source units"]
        OT["OTLP/HTTP :4318<br/>traces + logs, JSON + protobuf"]
        AS["Aspire export<br/>optional"]
    end

    subgraph normalize["Normalization"]
        SY["CanonSynth<br/>dash/server/KyberDash.Domain"]
        AD["Harness adapters<br/>fingerprint + vote"]
    end

    ST["Relational store — SQLite<br/>disjoint tokens, cost basis, quarantine, problems"]

    subgraph projection["Shared canonical projection"]
        PR["CanonSessionProjectorEngine<br/>incremental dirty-key projection"]
    end

    subgraph analyses["Analyses"]
        AN1["Schema cost R8"]
        AN2["Context buckets R7"]
        AN3["Timeline R9"]
        AN4["Compare R10"]
    end

    subgraph surfaces["Surfaces"]
        REPORT["ContextReport<br/>CLI report + GET /api/kyber/report"]
        WEB["Web dashboard<br/>dash/web/"]
        TRAY["Tray popover + status item<br/>dash/tray/"]
    end

    FS --> SY
    RF --> SY
    OT --> AD
    AS --> AD
    SY --> ST
    AD --> ST
    ST --> PR
    PR --> AN1 & AN2 & AN3 & AN4
    AN1 & AN2 & AN3 & AN4 --> REPORT
    REPORT --> WEB & TRAY
```

One canonical model serves both ingest paths: the session-file providers are **span
synthesizers**, converting a parsed provider call into canonical records exactly as an OTLP
payload is decoded and normalized. No analysis knows or asks which path its data arrived by,
which is how Requirement 11.1 — one data path, not two parallel ones — is satisfied.

Both ingest paths also end in **one shared projection** (below): no surface derives sessions
from raw records, and no surface keeps a second derivation of the same figures.

## Repository layout

`dash/` is first-party code ([ADR 0020](../adr/0020-kyberdash-one-time-fork.md)): any file is
edited on its merits, under the repository's gates.

| Path | Contents |
|---|---|
| `dash/server/**` | The C# Clean Architecture solution (`dash/server/KyberDash.sln`). `KyberDash.Core`, `KyberDash.Domain`, `KyberDash.Contracts`, `KyberDash.Data`, and `KyberDash.Application` hold the engine: provider synthesis and readers, canonical store and projection, findings and rollups, pricing, OTLP collector, refresh orchestration, settings, and the REST endpoints |
| `dash/server/KyberDash.{Cli,Api,Mcp}/**` | The three presentation hosts: `kyberdash` (CLI router, reporter, diagnostics, menubar installer, e2e-seed launcher), `kyberdash-api` (the loopback `/api/kyber/*` server and OTLP collector), and `kyberdash-mcp` (the stdio MCP analytics server) |
| `dash/server.tests/**` | The engine's test projects (`KyberDash.Domain.Tests`, `KyberDash.Data.Tests`, `KyberDash.Application.Tests`, `KyberDash.Presentation.Tests`) |
| `dash/web/**` | The React web dashboard |
| `dash/tray/**` | The KyberDash tray — a Tauri 2 Rust shell (`src-tauri/`) plus a React popover UI (`ui/`) |

The former `dash/kyber/**` and `dash/src/**` TypeScript engine trees — along with the Electron desktop app,
the inherited Windows tray, the macOS menu-bar bundle, and the Ink TUI — were retired and replaced by
the C# Clean Architecture solution under `dash/server/**`. No copy of the retired engine is kept in the
tree; git history holds it, so the table above is the whole current layout.

## Dependency seams and composition root

KyberDash services take their collaborators as required constructor arguments: contracts from
`KyberDash.Contracts`, seams such as `IHarnessFileSystem`, `IRelationalStoreFileSystem` and
`TimeProvider`, and plain values. The composition root (`AddDashApplication` and
`AddDashDataServices` in `dash/server/KyberDash.Application/ServiceCollectionExtensions.cs` and
`dash/server/KyberDash.Data/ServiceCollectionExtensions.cs`) is the one place that reads the
environment and chooses an implementation for a service. A few pre-existing paths still fall
back when their optional argument is omitted: `TranscriptReaderRepository` defaults its home
directory, file-system seam, and clock to the user profile, `PhysicalHarnessFileSystem.Instance`,
and `TimeProvider.System`; `OtlpCollectorService` and `BoundedIngestWriter` default an omitted
clock to `TimeProvider.System`; and `CaptureService.InstallPlugin` reads the real plugin path
through `File.Exists`/`Directory.Exists` and `CaptureService.ResolvePluginFile`. Service
registrations use `TryAddSingleton`, so a host or test that registers its own implementation first
replaces the built-in one. Harness mappers are a set, so they differ: the data layer registers them
with `TryAddEnumerable`, which keeps a host's mapper alongside the built-ins, and the three
harness-mapper aliases use plain `AddSingleton` so `TryAddEnumerable` does not dedupe them by their
shared wrapper type.

| Contract | Where | Who depends on it | Implementation |
|---|---|---|---|
| `IHarnessSourceRegistry` | `KyberDash.Data.Collector.Sources` | `CanonRefreshEngine`, `TranscriptIngestionService`, `TranscriptReaderRepository` | `HarnessSourceRegistry`, constructed with a required `IHarnessSqliteSource` from `HarnessSourceRegistry.CreateSqliteSource(stateDirectory)` |
| `IBoundedIngestWriter` | `KyberDash.Contracts.Services` | `OtlpCollectorService` | `BoundedIngestWriter`, a DI singleton built from `ITranscriptIngestionService`, `TimeProvider` and `IRequestContentStore` |

**Harness source discovery.** `IHarnessSourceRegistry` exposes the six members consumers use —
`Resolve`, `GetReader`, `DiscoverAll`, `DiscoverForHarness`, `IsExcluded`, `IsOtlpOnly`. The
registry stays the place that assembles its readers, because a reader needs the home directory
and limits DI does not supply; a consumer never depends on the concrete `HarnessSourceRegistry`.
`HarnessSourceRegistry` rejects a null `IHarnessSqliteSource` at construction.

**OTLP ingestion queue.** `IBoundedIngestWriter` exposes the queue state and admission surface —
`PendingBytes`, `PendingItems`, `TryEnqueueSpans`, `TryEnqueueLogs`, `TryEnqueueMetrics` and
`FlushRelational` — and `OtlpCollectorService` depends only on it, never on a writer it
constructs itself. `BoundedIngestWriter`'s own optional parameters stay optional: a writer built
with no ingestion service is a supported buffering-only mode. It builds its
`ClaudeRequestBodyCorrelator` from its injected `IRequestContentStore` and `TimeProvider`.

**File-system, home and clock seams.** `CanonRefreshEngine`, `TranscriptIngestionService` and
`CaptureService` require their `IHarnessFileSystem`, home directory and `TimeProvider` in the
constructor, and none of the three constructors falls back to `PhysicalHarnessFileSystem.Instance`,
`Environment.GetFolderPath(UserProfile)` or `TimeProvider.System`. The static
`CaptureService.ResolvePluginFile` described above still reads the user profile itself.
`AddDashApplication` resolves the home and state directories together when it creates each service
and passes the home directory in (as a value, or as a constant `Func<string>` for `CaptureService`).
A host with no home directory still starts when a state directory is configured, with harness
discovery rooted there; with neither, resolving the state directory fails and names
`KYBERDASH_STATE_DIR`. `AddDashApplication` registers `TimeProvider.System` with
`TryAddSingleton` so a host that pre-registers a clock keeps it. `DashOptions` carries no
home-directory field. `ServerStateRepository.ResolveStateDirectory` keeps its static resolution
for the state directory.

**Relational store and pricing.** `StoreLifecycle` and `SqliteStoreDatabase` each
require an explicit `IRelationalStoreFileSystem`; neither defaults to
`PhysicalRelationalStoreFileSystem.Instance`. The live `PricingRepository`
(`dash/server/KyberDash.Data/Repositories/PricingRepository.cs`) takes no store and registers itself as the process
pricing provider when constructed; the duplicate `KyberDash.Application.Repositories.PricingRepository` was deleted.
Pricing holds no model-window state: the public model list has its own
[repository and service](#context-size-per-turn).

**Orchestration engines stay concrete.** `CanonSessionProjectorEngine` and `CanonRollupsEngine`
take interfaces in their constructors; `KyberBridgeEngine` takes those two engines as concrete
types alongside interface dependencies. All three are constructed and injected only inside
`KyberDash.Application` (`KyberDash.Api` reads `KyberBridgeEngine`'s page-limit constants, never an
instance), so they stay concrete types with no interface of their own.
`MenubarService`'s direct file and process work and the `Guid.NewGuid()` run ids remain ambient
in this slice; both are deferred rather than overlooked.

## Ingest layer

| Component | Path | Contract |
|---|---|---|
| Provider parsers & readers | `dash/server/KyberDash.Domain/CanonSynth.cs` (`ParsedProviderCall`, `ReaderTurn`) and `dash/server/KyberDash.Data/Repositories/TranscriptReaderRepository.cs` | Produces parsed `ParsedProviderCall` and `ReaderTurn` models with native record and deduplication keys. |
| `CanonSynth` | `dash/server/KyberDash.Domain/CanonSynth.cs` | Consumes parsed calls; emits canonical records with a declared measurability map. Preserves cross-provider deduplication keys rather than adding a parallel mechanism (R3). Implements child `tool.invoke` span extraction, 64 KiB result truncation, and structured error status (contracts below). |
| `OtlpCollector` & `OtlpCollectorService` | `dash/server/KyberDash.Domain/OtlpCollector.cs`, `OtlpCollectorService.cs` | HTTP listener on the OTLP-standard port 4318 at `POST /v1/traces`, `POST /v1/logs`, and `POST /v1/metrics`. Decodes OTLP JSON and protobuf to span, log, and metric shapes. `OtlpCollector.StripIdentityAttributes` drops account-identity keys from every attribute map at decode and from nested map or array values inside an attribute (key-value lists and arrays of AnyValue), at every depth the decoders accept; non-identity fields are kept. Each decoded log gets a unique `OtlpCollector.DeriveLogId` (correlation identity, timestamp, and payload digest) so duplicate deliveries of the same class do not collide. A log is mapped by `OtlpLogMapper.Map` (`dash/server/KyberDash.Data/Harnesses/Otlp/OtlpLogMapper.cs`) into `CollectedBatch` rows via `IRelationalStoreWriter.WriteBatch` or a standalone `CollectedProblem` via `IRelationalStoreWriter.WriteProblem`, and is never a parallel canonical record; the retired TypeScript engine enriched a correlated span-shaped record with it, and the C# engine does not. The session key reads `session_id`, falling back to `session.id`, in both JSON and protobuf decoders. |
| `BoundedIngestWriter` | `dash/server/KyberDash.Application/BoundedIngestWriter.cs` | Implements `IBoundedIngestWriter` (`KyberDash.Contracts.Services`), the queue contract `OtlpCollectorService` depends on. Batches writes behind bounded admission (R2.5): the accepted backlog enforces configurable span/log and memory bounds; an oversize batch is permanently rejected (`413`) and a full backlog is shed transiently (`503` + `Retry-After`). Request bodies are capped at 64 MiB (`OtlpCollector.DefaultMaxBodyBytes`). |

### Collection-mechanism hierarchy and completeness contract

PRIMARY collection is OpenTelemetry (OTel), plugin hooks, and direct database reads;
file ingest (the scheduled folder refresh and `kyber import-history`) is backup and fallback
only — a fallback-derived value is never billed as a primary measurement. Completeness
is decided by the [harness collection standard](../rules/kyberdash-harness-collection.md):
every standard-named dimension measured where the source supplies it, otherwise
`not_measurable`/dash with a stated reason, never complete on a missing or empty dimension.

### Tool extraction and child-record contracts (issue #180)

During synthesis, tool calls and their associated results generate distinct child span-shaped records (`op: 'tool.invoke'`) linked to the parent turn's conversation session key:

- **Argument and result pairing:** Tool invocations extracted by provider readers (`TranscriptReaderRepository` / `CanonSynth`) pair each tool call with its matching tool result by call ID.
- **Structured error status:** Tool execution status (`ok` vs `error`) is determined strictly from structured metadata (`is_error === true` on the tool result object, or a non-zero `exit_code` in structured output). Heuristic regex scanning of tool output text (e.g. matching "error" or "exception") is prohibited to prevent false positives from compiler output or grep results.
- **64KiB storage bounds:** Tool result content stored in content parts (`part: 'tool_result_content'`) is bounded to 64KiB (`MAX_TOOL_RESULT_BYTES = 65_536`). When truncation occurs, the part is marked `truncated: true`, text is sliced cleanly at a valid UTF-8 boundary (`truncateUtf8`), and the pre-truncation byte length is recorded in `attributes['gen_ai.tool.result_bytes']`. Tool arguments in raw payloads are similarly bounded to 64KiB (`MAX_TOOL_ARGUMENTS_BYTES`), and truncated arguments record `attributes['gen_ai.tool.arguments_hash']` (SHA-256 digest of normalized arguments) and `attributes['gen_ai.tool.arguments_truncated'] = true`.
- **Relationship to unclipped inspection (ADR 0014):** ADR 0014 guarantees unclipped inspection and presentation of retained content in the UI and clipboard export. Ingest-time 64KiB bounding is a transport/storage management constraint that prevents database bloat while supplying exact payload size telemetry to finding detectors (such as `oversized-tool-result`); it does not clip the presentation of retained bytes.
- **Honest unobservability:** Offered tools (`tools_offered`) are never defaulted from static harness profiles. If a harness transcript does not explicitly export offered tool schemas, `tools_offered` remains unmeasured (`—` in UI) and `tool_yield` is not measurable.
- **Deferred subagent correlation:** `Task` subagent tool calls are treated as standard top-level tool invocations; nested child session trace correlation is deferred (tracked across follow-up issues #210–#215).

The receiver is embedded rather than relying on an external Aspire dashboard because the
dashboard is a ring buffer — eviction is a measured data-loss class (R2.7) — and because
Requirement 2 must hold without Docker, a container runtime, or a collector. The existing
collectors already post OTLP JSON to port 4318, so they work unchanged. Non-model and
unmatched telemetry is quarantined with an auditable reason instead of becoming a session.

Receiver activity is auditable in `ingest_log`: the span sink writes one row per distinct
span source in each decoded batch (`service.name`, `'otlp'` when unnamed), sized to the
arriving batch so quarantined traffic still counts as received, and the log sink writes
one `otlp:logs` row per log batch so last-received reflects any receiver request. Writes
join the writer's existing store handle after the ingest call returns; there is no schema
change and no second projection. An empty log reads as unknown downstream — "no receiver
activity recorded" — never as stopped or running, because receiver liveness is not
observable from the web server.

### Claude request-body log correlation

A Claude Code `api_request_body` log is written when a model request starts, but the
`llm_request` span it describes is exported only when the request ends, so the log usually
arrives first. The log is also stamped with the parent span that was active (the interaction, or
the tool execution a sub-agent call follows), not with the call's own span. The C# engine
therefore attaches the body's content to the model-call record the span later produces, and
writes no record of its own for the log: before this correlation each body became a model call
with zero token counts, a phantom turn.

```mermaid
flowchart TD
    LOG["Claude api_request_body log"] --> MAP["OtlpLogMapper: parse body, no record"]
    MAP -->|"unusable body"| WARN["Warning CLAUDE_REQUEST_BODY_UNUSABLE, no body text"]
    MAP -->|"parsed body"| HOLD["ClaudeRequestBodyCorrelator holds it"]
    SPANS["Model-call records written by a flush"] --> EVAL
    HOLD --> EVAL["Re-evaluated on every flush: ClaudeRequestBodyMatcher"]
    EVAL -->|"one call qualifies"| ATTACH["IRequestContentStore.ReplaceRequestContent"]
    EVAL -->|"none, or a tie"| HOLD
    HOLD -->|"15 minutes, call lost, or evicted"| EXPIRE["Warning CLAUDE_REQUEST_BODY_UNUSABLE"]
```

**Parsing (`OtlpLogMapper`, `ClaudeApiRequestBodyParser`).**

- **What identifies a body log.** A log attributed to `claude-code` whose `event.name` is
  `api_request_body`, with or without the `claude_code.` prefix. The JSON is the string in the
  `body` attribute; a log whose own body holds the JSON is read too. Desktop body logs arrive under
  the `com.anthropic.claude_code.events` scope, so any scope starting `com.anthropic.claude_code`
  attributes a log to Claude Code. A Claude event log whose body text only repeats its event name
  gains no conversation part.
- **What each piece becomes.** `system` becomes `system_prompt`. Messages become
  `conversation_history` and keep the role when it is system, user or assistant. Tool-result
  blocks become `tool_result_content`. `tools` become tool definitions with measured schema
  tokens. Thinking blocks are skipped; an image or other binary block becomes a placeholder such as
  `[image block]`. The content measurer applies the size cap, JSON withholding and tokenizer labels.
  A body with no `tools` array leaves tool definitions absent.
- **A body that cannot be used.** A body cut at the sender limit (`body_truncated`), sent by
  reference (`body_ref`), missing, or not valid JSON writes no record and leaves every call's counts
  alone. The mapper records a warning with code `CLAUDE_REQUEST_BODY_UNUSABLE` that gives the
  reason and never the body text or a file path.

**Matching (`ClaudeRequestBodyMatcher`).**

- **Candidates.** Only OTLP-sourced Claude model calls that reported tokens, in the body's trace or,
  for a body with no trace id, in its session. A transcript record is never chosen, because
  attaching to one would replace the content its transcript supplied. The store lists them through
  `IRequestContentStore`.
- **Named call first.** The call whose span the log names, when that span is a model call.
- **Nearest start.** Otherwise the call with the nearest start within 2 seconds of the log that had
  not yet ended when the body was logged. A log-derived call's start is its stamp less its duration,
  because Claude's `api_request` log is emitted when the call finishes. A tie, or no candidate, is
  no match.

**Holding and attaching (`ClaudeRequestBodyCorrelator`).**

- **Holding.** A body that matches nothing is held for 15 minutes from receipt, in memory, up to 256
  bodies and 128 MiB of body text; the oldest are evicted first. Held bodies are lost when the engine
  restarts, and the calls they belonged to keep their counts but lack that content.
- **Re-evaluation.** `BoundedIngestWriter` hands every flush to the correlator, including a flush that
  carries spans and no logs, so the body attaches whether it arrives before its call, after it, or in
  the same flush. Each flush re-evaluates every held body, so a body first matched to a short call
  can move to the nearer call whose span arrives later.
- **Later log wins.** When two bodies claim one call, the later log timestamp wins, and the higher
  log id on equal times, so arrival order never decides. The losing body leaves nothing behind.
- **Attaching.** `IRequestContentStore.ReplaceRequestContent` swaps the call's system-prompt,
  conversation-history and tool-result parts and all of its tool definitions in place, appending
  after the call's other parts. The call keeps its tokens, cost and unrelated parts, and its session
  is marked for projection. The SQLite store and the in-memory fake behave the same. A flush that
  rewrites the call, such as a repeated span export, drops the attached content, so the correlator
  attaches the body again.
- **Warnings.** A body that expires, loses its call to a later body, or is evicted unattached
  produces the `CLAUDE_REQUEST_BODY_UNUSABLE` warning, again without body text. The collector flushes
  only when data is queued, so such a warning can wait for the next export.
- **Consent and retention.** The sender's opt-in, `OTEL_LOG_RAW_API_BODIES`, is the gate; the
  receiver's content-consent setting stays Factory-only. Attached content lives in the normal
  content tables, so the operator's text deletion setting applies to it.

The retired TypeScript engine staged logs in a `pending_logs` table and ran a startup relink of
quarantined bodies ([runbook §2i](runbook.md#2i-claude-request-body-relink-and-quarantined-count)).
The C# engine has neither: it keeps no log staging table, runs no relink, and holds bodies in
memory only.

Measured behaviour, residuals, and the counts behind them are in the
[telemetry inventory](telemetry-inventory.md#claude-request-body-correlation).

### OpenCode V2 capture plugin pipeline (`kyberdash-opencode`)

KyberDash captures OpenCode through one pipeline, and it supports OpenCode 2.x only
([ADR 0048](../adr/0048-opencode-capture-is-a-v2-only-plugin-pipeline.md)):

```mermaid
flowchart LR
    Host["OpenCode 2.x<br/>hooks and bus events"] --> Plugin["kyberdash-opencode<br/>capture engine"]
    Plugin -->|"OTLP/HTTP JSON, contract 3"| Receiver["Loopback receiver<br/>127.0.0.1:4318"]
    Receiver --> Adapter["OpenCode adapter<br/>CanonAdapters"]
    Adapter --> Store["canon.db records<br/>RecordWriter"]
    Store --> Projection["Shared projection<br/>CanonSessionProjectorEngine"]
    Projection --> API["/api/kyber/*"]
    API --> Dashboard["Web dashboard"]
```

The plugin is a sender, not a surface. Each span is posted as OTLP/HTTP JSON to
`http://127.0.0.1:4318/v1/traces` using the V2 contract-3 format. Both raw content keys and compiled
`conversation_history` respect the OpenCode consent file before leaving OpenCode. The KyberDash
`opencode` adapter consumes those fields, validates them through `OtlpCollectorService` and
`CanonIngestPipeline.IngestBatch`, and the dashboard reads them only through `/api/kyber/*` (display-layer rule, KD-011).

**Capture writer and cutover.** `kyberdash kyber capture plugin install` (`dash/server/KyberDash.Cli/Program.cs`)
retains the CLI probe/flag surface (`--harness opencode`, `--if-installed`, `--config-dir`), resolving
`--config-dir`, else `$OPENCODE_CONFIG_DIR`, else `~/.config/opencode`, while the legacy TypeScript
OpenCode plugin bundler under `dash/src/capture/` was retired in the C# cutover
([ADR 0048](../adr/0048-opencode-capture-is-a-v2-only-plugin-pipeline.md),
[ADR 0084](../adr/0084-kyberdash-csharp-engine.md)).

**Engine and projection.** `kyberdash engine ensure --if-running` (`dash/server/KyberDash.Cli/Program.cs`) attaches
only when a live engine holds the endpoint (ADR 0039) and starts nothing when none runs. `kyber-weave update`
runs it after the binaries commit when no tray is installed; with a tray, the update quits the tray, runs `engine stop`, relaunches the tray so it owns the engine, then checks `engine verify` and `menubar --running`. The detector generation is `RelationalStoreVersions.DetectorVersion`
`9` (`dash/server/KyberDash.Data/Repositories/RelationalStoreVersions.cs`). `CanonSessionProjectorEngine.IsProjectionCurrent`
(`dash/server/KyberDash.Application/CanonSessionProjectorEngine.cs`) treats a store stamped with any other value as stale,
so derived findings are rebuilt with the current rules rather than kept. Under `kyberdash web`, `JobSchedulerService`
runs maintenance ticks that call `CanonSessionProjectorEngine.ProjectIncremental` when
`IsProjectionCurrent` is false, then `TranscriptIngestionService.PurgeExpiredContent`. Read requests gate on
`IsProjectionCurrentForReads`, which ignores the detector stamp, and a budget-bounded read pass never restamps it,
so only a full maintenance pass moves the stamp. A store stamped with an older
detector version is therefore re-projected to `RelationalStoreVersions.DetectorVersion` on startup/tick, and a current
stamp skips redundant projection with no separate `kyber build`.

The contract-3 envelope. The claim and the mapping live in `CanonAdapters` (`IsOpencodeEnvelopeSpan`,
`IsSupportedOpencodeEnvelope`, `OpencodeContractVersion = "3"`,
`OpencodeContractVersionKey = "opencode.contract_version"` in `dash/server/KyberDash.Domain/CanonAdapters.cs`).

- **Version.** Every envelope span names its contract under `opencode.contract_version`, currently
  `'3'`. A span with any other or missing version quarantines under the fixed reason
  `unknown opencode contract version` before the adapter vote, so no adapter claims it. Contract-2
  rows built before the bump stay in quarantine. The owner's old OpenCode rows are removed only by
  the command in the [runbook](runbook.md#1b-opencode-capture-enable-and-verify).
- **Claim rule.** The `opencode` adapter claims only a contract-3 envelope span. Native OpenCode
  spans (`Session.*`, OpenInference, AI SDK and the legacy `ai.*` names) carry no envelope marker and
  are not claimed by any harness. They fall to the unclaimed quarantine.
- **Trace shape.** One trace per OpenCode session. `opencode.request` is parentless and covers one
  execution, from `session.execution.started` to its terminal event. `opencode.step` is one model
  call, a child of its request. `opencode.tool` is one tool call, a child of the step whose message id
  it names. Each span carries `opencode.contract_version`, `opencode.session.id` and
  `opencode.span.kind`. Span ids are SHA-256 derivations of the session and an anchor (the
  execution-started event id, the step's message id, or the tool call id), so a re-delivered span is
  the same row.
- **Usage.** A step carries OpenCode's own integers: `opencode.usage.input`, `.output`, `.reasoning`,
  `.cache_read` and `.cache_write`. OpenCode's token classes are disjoint, so the canonical mapping
  is: fresh input = `input`; cache read = `cache.read`; cache creation = `cache.write`;
  output = `output + reasoning`; reasoning = `reasoning`.
- **Cost.** Cost is OpenCode's reported figure, carried verbatim as a harness-basis block, and a
  reported `0` stays a priced `0`. A step with no reported cost is `unknown` with status `no_rate`.
  There is no published-rate fallback for OpenCode. The currency is recorded as USD,
  which is an assumption: OpenCode's cost field names no currency.
- **Request duration.** Every span uses OpenCode's own `created` timestamps. The session's
  `duration_ms` sums the request roots when its records nest (see **Projection** below).
- **Content (consent only).** Content goes to parts and never to `record.raw`. Under consent a request
  carries the prompt text of each execution (`conversation_history`) and the session title
  (`kyber.session.label`). A step carries the system prompt (`system_prompt`), the tool catalogue as a
  JSON array of `{name, description, input}` (`tool_definitions`), and the listed skill ids. Tool
  inputs and results are not captured.
- **Metadata (always).** Usage, cost, timings, request and turn structure, model, agent, tool name,
  call id, status, error type, byte sizes and invoked skill ids flow with or without consent.
- **Skills invoked.** Three sources feed `kyber.skills.invoked` on the step: the `skill` tool's input
  id, the skills attached to a prompt, and `session.skill.activated` when it fires. The projection's
  per-turn maximum stops the same skill being counted twice.
- **Raw metadata and timeline.** `record.raw` holds metadata keys only. Timeline evidence matching
  ignores the `kyber.*` namespace, so a session titled "fix subagent title" does not regroup the
  timeline.
- **Plugin entry.** The loadable entry (`entry.ts`) exports one value, `default`:
  `{ id: 'kyberdash-opencode', setup }`. `setup` returns OpenCode's `Cleanup`, which stops the bus
  subscription and flushes the outbox. Nothing runs at import, and a `setup` that fails resolves to a
  no-op cleanup rather than failing OpenCode.
- **Skills listing.** The listed skill ids come from `opencode.context.skills` (the context hook's
  listing). When that is absent or empty, they are parsed from the `<available_skills>` block of the
  system prompt (`opencode-plugin/skills-block.ts`, shared by the plugin and the adapter). A malformed
  or missing block yields a named not-measurable reason, never an empty measured list.
- **Ownership and duplicates.** One global plugin loads once per directory instance, and again
  on hot reload. The bus delivers every session to every instance. Three guards stop one event being
  emitted twice or to the wrong project. An instance emits a session only after one of its own hooks
  fired for it, or when the event names its directory; events for other sessions wait in a small
  bounded buffer and are dropped. Span ids are deterministic, so re-delivery is idempotent. A new
  `setup` for a directory stops the older generation.
- **Bounds and terminal events.** A request span is emitted only at `session.execution.succeeded`,
  `failed` or `interrupted`. `experimental.idle` never closes one. An execution with no terminal event
  is emitted once with outcome `unknown`, ending at its last observed event, after 30 minutes with no
  events for that session or at `Cleanup`. Per-session state is capped at 64 sessions, with the oldest
  evicted first. Every hook and event handler swallows its own errors.
- **Consent.** The consent file `~/.kyberdash/opencode-plugin.json` (`{ "version": 1, "content":
  <boolean> }`) decides whether content flows, and the env override `KYBERDASH_OPENCODE_CONTEXT=1` (on)
  or `0` (off) takes precedence over it. The plugin reads consent on every event, so a change needs no
  reinstall. Install never turns content on. In the design the Settings switch does; today it does not
  ([issue 696](https://github.com/dpalfery/kyber-weave/issues/696)). Session titles are model
  summaries of the prompt, so they count as content. Invoked skill ids are identifiers, so they are
  metadata.
- **Projection (shared rules, generic to any nested harness).** `summary.duration_ms` sums the
  request roots when a session's records nest, and sums every record otherwise.
  `requests[i].turns` counts the turn records under request `i`. `label` is the latest
  `kyber.session.label`, else the existing fallback. `requests[i].prompt` is a preview of at most
  200 characters of the request's prompt, taken literally: nothing unquotes or rewrites it. With content withheld it is the not-measurable object
  `{ availability: 'not_measurable', reason }`, never zero or an empty string. The same object stands for `summary.tools_offered` when tool definitions are withheld.
- **Measurability.** Token usage, cost and the cache counters come from the step's reported
  figures. The plugin exports cache read and cache write whenever OpenCode reports them.
  A step that reports no counter stays `not_measurable` with the OpenCode reason, never zero. Tool and
  pressure dimensions keep their existing evidence rules.
- **Absent versus zero (D8, ADR 0033).** In `KyberBridgeEngine.GetReport` (`dash/server/KyberDash.Application/KyberBridgeEngine.cs`), a
  context bucket whose part was never observed is `unmeasurable` with a named reason. It is not
  `measured(0)`. Only a bucket with an observed part is `measured`. The tray renders that state and
  does not decide it. An OpenCode session with no system prompt observed therefore shows the reason
  text, not "0 tokens".
- **Assembly.** `entry.ts` subscribes to the bus and registers the hooks. `plugin.ts` (the capture
  engine) joins them into request, step and tool records, `mapper.ts` turns each finished record into
  an OTLP span, and the outbox delivers it (`transport/`). One codebase serves Desktop and CLI.

Usage flows on this path. A step's usage and reported cost are metadata and always flow, and the
session totals are sums of OpenCode's own counters. Prompt text, the system prompt, tool definitions
and the skills listing flow only under consent, and assembled text honours the operator's text deletion setting.
A session with no counters and no content still projects as a visible session. Its unmeasured
dimensions carry reasons, and its unchartable turns are counted (`unmeasuredTurns`); see
[the shared canonical projection](#the-shared-canonical-projection). Operator steps are in the
[runbook](runbook.md#1b-opencode-capture-enable-and-verify).

The end-to-end check of live capture is the OpenCode live gate: a scripted two-prompt session on the owner's
machine whose figures must equal OpenCode's own totals. It passed on 2026-10-31 (OpenCode CLI 2.2.3), with the
session title waived. The `dash/e2e/harness-collection.spec.ts` OpenCode
scenario replays recorded OpenCode 2.2.1 events through the production plugin, receiver, adapter and
projection. It proves what the dashboard renders from that replay. It is not proof of live capture.

**Known limits.**

- Versions below 2.2.1 are unverified.
- Tool inputs and results are not captured, only the tool's name, status and sizes.
- Subagent child sessions are not linked to their parent session.
- The plugin sends no context window. `opencode.model.context_limit` is declared in `contract.ts`,
  but no code produces it in this build. A live turn on LM Studio gets the size the model is loaded with, read by the
  server; any other turn's window follows the declared-window rules
  ([ADR 0030](../adr/0030-kyberdash-declared-context-window-provenance.md)). The server stores
  `opencode.model.context_limit` as the turn's reported size if it arrives
  ([context size per turn](#context-size-per-turn)).
- OpenCode did not reload an edited global plugin file without a restart in the 2026-10-31 live gate: no plugin
  load line followed the install, and the running service's file watcher had stopped. Restart OpenCode after an
  install or upgrade. The install guidance says the same when new sessions do not appear.
- A session whose project instance loads late can miss its title. The plugin then labels it "OpenCode session"
  (the 2026-10-31 live gate waived this row).

### OpenCode native OpenTelemetry is not collected

On OpenCode 2.2.x, native OpenTelemetry carried no usage in the 2026-10-30 measurement (0 of 55,261
spans), and OpenCode ignores the `experimental.openTelemetry` key that older KyberDash builds wrote.
KyberDash therefore maps no native OpenCode span. The AI SDK, OpenInference and legacy `ai.*` mappings
and their fixtures are removed, and native spans fall to the unclaimed quarantine. The V1 table import
(`opencode.db` and JSON session files) is removed too, so the plugin is the one source of OpenCode data.
The decision and the alternatives it rejected are in
[ADR 0048](../adr/0048-opencode-capture-is-a-v2-only-plugin-pipeline.md). The per-source outcome is in the
[telemetry inventory](telemetry-inventory.md).

### Factory (Droid) capture plugin pipeline (`kyberdash-factory`)

KyberDash captures Factory through one hooks-plugin pipeline
([ADR 0055](../adr/0055-factory-capture-is-a-hooks-plugin-pipeline.md)):

```mermaid
flowchart LR
    Host["Factory (Droid)<br/>hook events"] --> Plugin["kyberdash-factory<br/>the harness's cached plugin"]
    Plugin -->|"OTLP/HTTP JSON, contract 1"| Receiver["Loopback receiver<br/>127.0.0.1 KYBER_OTLP_PORT<br/>default 4318"]
    Receiver --> Adapter["droid adapter<br/>CanonAdapters (C#)"]
    Adapter --> Store["canon.db records<br/>RecordWriter (C#)"]
    Store --> Projection["Shared projection<br/>CanonSessionProjectorEngine (C#)"]
    Projection --> API["/api/kyber/* (DashEndpointMappings)"]
    API --> Dashboard["Web dashboard (dash/web/)"]
```

Factory reaches KyberDash through a **marketplace** the harness installs from, not through a
configuration key (`kyberdash`, from `dash/server/KyberDash.Cli/Program.cs`, manages consent via `kyber capture plugin consent` while
`FactoryHookMapper` / `CanonAdapters` map and normalize the v1 wire contract).

**The owned marketplace tree.** KyberDash owns one whole tree under its own state directory,
published and then installed by the harness's own commands:

```text
<the marketplace tree>/
├── .factory-plugin/
│   └── marketplace.json     # the marketplace manifest: names the plugin, points at it by a relative path
└── kyberdash-factory/      # the plugin payload
    ├── .factory-plugin/
    │   └── plugin.json      # Factory plugin manifest
    └── hooks/
        ├── hooks.json       # registers the script on the six hook events
        └── kyberdash-factory.mjs # the bundled capture script
```

The install is `droid plugin marketplace add <the marketplace tree>` followed by
`droid plugin install kyberdash-factory@kyberdash --scope user`, and the teardown is
`droid plugin uninstall kyberdash-factory@kyberdash --scope user` followed by
`droid plugin marketplace remove kyberdash`. The registered marketplace name is the tree
directory's basename rather than the manifest's own `name` field, so the directory name is
load-bearing and the plugin identity is `kyberdash-factory@kyberdash`. The plugin that runs is
the **harness's cached copy** of the tree, and `${DROID_PLUGIN_ROOT}` expands to that cached
path. The tree's `hooks/hooks.json` is keyed **directly by event name**, the shape Factory's own
documentation shows for a plugin's hooks file; the top-level `hooks` wrapper KyberDash first
shipped was the shape Factory documents for the `hooks` key inside `settings.json`, and it worked
only through undocumented tolerance.

The receipt is `~/.kyberdash/factory-plugin-receipt.json` — one digest per owned file, because
the owned unit is a tree and not a single file, and the tree KyberDash owns is not the harness's
cache copy. Ownership requires that receipt: it must name marketplace `kyberdash` and plugin
`kyberdash-factory@kyberdash`, and every recorded digest must still match. A tree with no receipt
is **foreign**, even when its bytes match the current bundle. Removal requires every recorded
digest to match, so an edited file is left in place.

Before a tree write, the installer writes a staging receipt
`~/.kyberdash/factory-plugin-receipt.writing.json` with state `writing`, the prior hashes of
managed files that already existed, and the expected hashes of the current bundle. A ready
receipt outranks leftover staging: if the ready receipt still proves ownership, leftover staging
is deleted and the tree is classified from the ready receipt. Incomplete recovery runs only when
there is no ready receipt and a Kyber staging receipt is present. Recovery replaces a managed
file only when that file is absent or its hash matches the staging receipt's prior or expected
hash. A managed file whose bytes match neither hash is edited or foreign data and stays
protected: strict install refuses it, and `--preserve` keeps it. After the ready receipt is
written, the staging file is deleted. A failed write leaves the staging receipt so the next
install can recover; it is not reported as foreign.

**The upgrade path.** A tree the receipt proves KyberDash wrote, whose bytes still match that
receipt, and whose content is **not** the current bundle is an **upgrade**. A tree whose bytes
drifted stays `edited` (the owner's edit is the owner's). A tree no receipt proves stays
`foreign`, whether its bytes match an older bundle or the current one: matching bytes never
establish ownership. On an upgrade the
Kyber-owned tree and its receipt are rewritten with the current bundle, and the harness's
**cached copy** is then refreshed through the harness's own command, chosen from the harness's
own registry rather than guessed: the plugin **installed** → `droid plugin update
kyberdash-factory@kyberdash --scope user`; the plugin **not installed** and the marketplace
**registered** → `droid plugin install kyberdash-factory@kyberdash --scope user`; and the
plugin **installed** while the marketplace is **not** registered → the registration is restored
**first**, because `droid plugin update` fails without it ("Marketplace \"kyberdash\" not
found"). `droid plugin install` is **never** run against an installed plugin, because the harness
refuses it ("already installed at user scope"). `unchanged` therefore means **both** a current
tree and an installed harness copy, so a routine `kyber-weave update` or Squad call that finds
everything current runs no harness command and mutates nothing.

KyberDash never creates, reads, merges, rewrites or restores the owner's
`~/.factory/settings.json`, `~/.factory/hooks.json` or the project equivalents; the harness's
own commands change the settings file during an install KyberDash requested, and the restore
criterion is therefore semantic — no entry the install added remains, no entry the owner had is
lost, and every other key is unchanged in content.

**The wire contract.** Contract version `1`, in the `factory.*` attribute namespace, with its own
span names (`factory.session`, `factory.turn`, `factory.tool`) and deterministic mapping rules
(`FactoryKeys` and `FactoryHookMapper` in `dash/server/KyberDash.Domain/FactoryHookMapper.cs`, tested in `dash/server.tests/KyberDash.Domain.Tests/CanonIngestTests.cs`). The
OpenCode contract-3 keys are deliberately not reused: the OpenCode adapter claims every span
carrying them, so an `opencode.*` key here would attribute every Factory row to OpenCode. The
six registered hook events are `SessionStart`, `UserPromptSubmit`, `PreToolUse`, `PostToolUse`,
`Stop` and `SessionEnd`; `PreCompact` produces no span in this contract, so no
process is spent on it. `SubagentStop` is not registered: Factory's documented payload for that
event carries `task_name`, `task_result`, `task_error` and `stop_hook_active`, and **no child
session id** — the common `session_id` is the session the hook fires in, which for a subagent's
stop is the **parent's** session, so a span there would name the parent as the child, and a
registration would cost a process per subagent stop for no span. `FactoryHookMapper.MapHookEvent` is
pure: an attribute the payload does not carry is absent, never zero and never an empty string,
and the prompt text is capped at 64 KiB and marked when it is cut.

**Install and consent contract.** `kyberdash kyber capture plugin install --harness factory` publishes the Kyber-owned marketplace tree under the KyberDash state directory (`--state-dir`, else the default state directory) and asks Droid to install `kyberdash-factory@kyberdash` at user scope (`FactoryPluginInstaller` in `dash/server/KyberDash.Application/Capture/Factory/FactoryPluginInstaller.cs`). It does not write `~/.factory/plugins/`. Disk writes and `droid` commands go through capture seams, so unit tests stay in memory. `kyberdash kyber capture plugin consent --harness factory --on|--off` writes `~/.kyberdash/factory-plugin.json` (`{ "contentCapture": <boolean>, "updatedAt": <time> }`). The shipped hook runner is `hooks/kyberdash-factory.mjs`, invoked as `node "${DROID_PLUGIN_ROOT}/hooks/kyberdash-factory.mjs"`. It maps the six registered events with the same contract-1 rules as `FactoryHookMapper`, posts `factory.session`, `factory.turn` and `factory.tool` to `http://127.0.0.1:<port>/v1/traces`, omits a field the harness did not report, leaves token counts `not_measurable`, and always exits 0. A missing or empty `KYBER_OTLP_PORT` uses loopback port 4318. A present value is used only when it is an integer from 1 to 65535. An invalid value does not fall back to 4318: the runner makes no network route, spools the span, and still exits 0. A failed or timed-out delivery also spools. Prompt text travels only under consent. Install never creates or rewrites `factory-plugin.json`. A payload with no `session_id` gets an anonymous identity `anon-` plus 16 hex digits of a payload digest, used only to derive trace and span ids; `factory.session.id` stays absent. The shipped runner digests `JSON.stringify(payload)`. `FactoryHookMapper` digests `JsonSerializer.Serialize(payload)`. Those serializers are not claimed to produce identical anonymous ids. `FactoryHookMapper.MapHookEvent` omits `factory.turn.prompt.text` unless `FactoryMapOptions.ContentAllowed` is true. Application unit tests pin the installer through in-memory seams and pin that the embedded runner is the shipped source; they do not start Node or open a socket. The shipped JavaScript is executed by the separate `dash-factory-hook-test` gate (`node --test dash/server.tests/factory-hook/kyberdash-factory.hook.test.mjs`): six cases, injected fetch, no sockets.

**What the consent governs, and what it does not.** Consent governs `factory.turn.prompt.text` and Factory's native OpenTelemetry content attributes at emission and ingest. It does **not** govern the Factory **file source**, which reads the owner's first user-message fragment out of the owner's own transcript. On ingest, `CanonIngestPipeline.IngestBatch` (`dash/server/KyberDash.Application/CanonIngestPipeline.cs`) validates the `droid` envelope (`CanonAdapters.IsSupportedDroidEnvelope`) and quarantines unsupported or missing contract versions under `unknown droid contract version`, while `FactoryWireSpan` tool attributes carry byte counts (`factory.tool.input.bytes`, `factory.tool.result.bytes`) rather than raw content.

**The prompt reaches the session payload.** When `factory.turn.prompt.text` is present, the `droid` adapter files it as the
record's `conversation_history` part (`dash/server/KyberDash.Domain/CanonAdapters.cs`), the way the OpenCode
adapter files its prompt, so the session's own content carries what was asked and the dashboard's
session view shows it. The **prompt turn** whose prompt the consent withheld declares the prompt
`not_measurable` with a reason that names the consent, so the absence is stated rather than shown
as a blank; the plugin's **completion turn** for the same turn carries no prompt by construction,
so it says nothing about one. The projected prompt is a content part like every other, so the
text deletion setting applies to it.

**A turn stored before the mapping is not repaired on rebuild.** `kyber build` re-projects the
derived tables from the stored records and their stored parts
(`CanonSessionProjectorEngine.ProjectIncremental`). It does not run the harness adapters over raw
payloads again, so such a turn keeps no `conversation_history` part
([runbook §3](runbook.md#3-repairing-stored-records)).

**Current install, and what is not restored.** The C# engine installs and upgrades the Factory plugin through `capture plugin install`. `capture enable`, `capture disable` and `capture status` are still absent as CLI verbs, the Settings switch does not install or remove the plugin, and uninstall is not restored. The uninstall procedure, the Settings-switch consent, and the fuller status vocabulary below remain the design those missing verbs restore.

**Install modes.** `capture plugin install --harness factory` without `--preserve` is strict:

- **Strict** refuses a foreign tree (no ready receipt proves KyberDash wrote it), an owner-edited tree (bytes no longer match the receipt), or an unreadable tree or receipt with exit 1, and writes nothing.
- **Preserve** (`--preserve`, used by Squad and `kyber-weave update`): keeps such a tree, prints `factory plugin: kept-foreign`, `kept-edited` or `kept-unreadable`, and exits 0.
- A ready receipt outranks leftover staging. Incomplete recovery runs only with no ready receipt and a Kyber staging receipt, and only replaces a managed file that is absent or matches the staging receipt's prior or expected hash. Independently replaced content is refused as edited unless `--preserve` is set.
- **`--if-installed`** decides from the **harness's own registry**, not from the tree on disk and not from the presence of `~/.factory`. When the registry does not report the plugin installed, the verb prints `factory plugin: skipped-not-installed` and writes nothing.
- A missing `droid` binary, a failed marketplace or plugin command, a `droid` timeout, or a failed tree write exits 1 and names the failure. The verb never prints `unchanged` when the install did not happen.
- A second run against a current owned tree, a registered marketplace and an installed harness copy prints `factory plugin: unchanged <dir>` and writes nothing.

**The status surface's fixed words (design).** The current Settings payload reports only
`plugin: installed` or `plugin: not installed` from the harness registry. The design `capture status`
and Settings row report the **tree's**
state, in fixed words: `plugin: installed`, `plugin: not installed`, `plugin: unreadable` (not a
regular directory, or a file in it is not a regular file), `plugin: modified since install or
not written by KyberDash`, and — for a tree KyberDash wrote that holds the **previous** bundle —
`plugin: installed (an older version than this build)`. That last word is the `upgrade`
classification, and it is deliberately distinct from `plugin: modified since install or not
written by KyberDash`: a tree KyberDash wrote and still owns, whose bytes are simply an older
bundle, is neither an owner edit nor a foreign tree. The install is what resolves it — the
install rewrites the tree with the current bundle and then refreshes the harness's cached copy,
the same refresh the `--if-installed` clause above promises — so the row reads
`plugin: installed` again once the install has run.

**The install's own verdict names the tree.** The printed line says what happened to the **tree**: a tree written fresh prints `factory plugin: wrote <dir>`, a current tree with an installed harness copy prints `factory plugin: unchanged <dir>`, and a superseded tree prints `factory plugin: upgraded <dir>`. The harness's **cached copy** is refreshed with `droid plugin update` whenever the plugin is already installed and either the tree content changed or the marketplace registration had to be restored.

**The install lifecycle's vocabulary (design).** External Factory installations classify the harness-side state into
`marketplace-tree-written` (the Kyber-owned tree landed; the harness does not have it yet),
`marketplace-registered` (the harness registered the marketplace; the plugin is not installed),
`plugin-installed` (the plugin is installed and enabled), `conflict` (the harness holds a
marketplace name or a plugin identity KyberDash does not own), and `unknown` (the harness's own
state could not be read).

The Settings capture payload reports Factory plugin install from the harness registry (`plugin: installed` or `plugin: not installed`) and the receipt as present or absent. Presence of `~/.factory` still marks the Factory harness as detected; it is not plugin-install evidence.

Every partial state is named, and every one of them is resumable by re-running the install. An
interrupted harness-side step is never repaired by hand: the harness's cache copy and its own
plugin record are the harness's files, and the repair is to re-run the harness's own command. A
missing `droid` CLI reads as `unknown` with the named cause, never as an install that succeeded.

**The refusal vocabulary (design).** The current strict install refuses a foreign or edited tree with `factory plugin: refused foreign tree` or `refused edited tree`. The design refusal names its cause: `conflict` (a name the harness holds that
KyberDash does not own), `drift` (the tree the owner edited) and `unreadable` (the tree, or the
harness's own state, could not be read). Strict mode refuses with exit 1 and writes nothing;
preserve mode keeps the state with a warning and exits 0.

**The tree or the receipt proves the plugin identity (design).** The current installer treats a tree with no ready receipt as foreign, unless a Kyber staging receipt marks an incomplete write. The design rule below is the older OR: what makes a plugin identity KyberDash's
own is **either** the tree KyberDash wrote **or** the receipt that proves it — an OR, not a
fallback order. The tree's presence proves the identity ours when KyberDash wrote that tree; the
receipt proves it when the tree is gone but the receipt survives, and a receipt proves an identity
only when it names **this** tree, **this** marketplace and **this** identity
(`kyberdash-factory@kyberdash`); every part of that has to hold, so a receipt naming another
tree, another marketplace or no identity at all proves nothing, and an arbitrary plugin identity is
never treated as ours. The receipt is the proof that survives the harness's own teardown — the
harness removes a marketplace registration **without** removing the plugin, so a plugin can
outlive the registration that named it. Ownership therefore does not rest on the tree's presence
alone: a tree that is absent while the receipt still proves the plugin identity is **ours**, not a
conflict, and the install then runs the sequence the harness's own registry dictates — the
marketplace registration is restored **first** when it is missing, and `plugin update` refreshes
the harness's cached copy against the installed plugin, because `plugin install` is refused for an
installed plugin. The tree's presence is what proves a marketplace ours when the harness names no
source to compare against; the tree's presence **or** the receipt is what proves the plugin
identity ours.

**The same rule applies at the uninstall.** The uninstall reads the receipt it already has to
remove and derives the same proven identity from it — the receipt names **this** tree, **this**
marketplace and **this** identity, and is not the previous route's legacy receipt — so a plugin
the receipt proves is ours is removed through the harness's own
`droid plugin uninstall kyberdash-factory@kyberdash --scope user` instead of being classified as
a conflict. A conflict answer there would run no harness command, delete the receipt and report
success while the plugin stayed installed and kept capturing. A marketplace named `kyberdash` that
somebody else registered is still a conflict, and it is still left alone.

**The residue rule — report, never patch.** If the harness's own uninstall leaves an entry
behind, KyberDash names it (which registry, which entry) and prints the exact `droid plugin …`
command that removes it, and never writes the owner's settings file to clean it up. The teardown
removes KyberDash's own tree on a conflict and leaves the foreign entry alone: the tree is
KyberDash's and the receipt proves it, while the entry that holds KyberDash's **name** is
somebody else's.

**An organisation's hard controls can refuse the route.** `strictKnownMarketplaces` makes the
higher-level list the ceiling for marketplace sources, `strictEnabledPlugins` makes the
`enabledPlugins` map the exhaustive plugin allowlist — so a user-scope install is rejected — and
`allowManagedHooksOnly` drops user- and project-level hooks, so the plugin can install, register
as enabled and never fire a hook. KyberDash works around **none** of them: the only way to add a
marketplace or an enablement without the harness's commands is to write the owner's settings
file, which this section forbids. The first two are **visible** — the harness's command fails and
the refusal is reported with the harness's own stderr quoted; the third is **silent**, and the
surfaces must not read "installed" as "capturing".

**The shared `droid` harness id.** Factory is one harness under one canonical id, `droid` — the
id the Factory file source and adapters use (`CanonAdapters` in `dash/server/KyberDash.Domain/CanonAdapters.cs`), so the dashboard shows
Factory once and the plugin's rows sit beside the file source's rows. One adapter, named
`droid`, claims the plugin envelope, and only the plugin envelope: it recognises a span by its
attribute fingerprint alone, never by the span's source name (R6.2), and Factory's **native** span
surface is not among the fingerprints it recognises (see
[the native path](#factorys-native-opentelemetry-path-authorized-complementary)). An envelope span
naming an unsupported or missing contract version scores zero and quarantines under the fixed
reason `unknown droid contract version` (`CanonAdapters.UnknownDroidContractVersionReason`), the same guard the OpenCode envelope carries
(`CanonAdapters.UnknownOpencodeContractVersionReason`).

### The Factory source-precedence rule

Factory is one harness reached through two capture sources, and a session both sources observed
has to say which source owns which half of it. The rule is decided in one place —
`CanonSessionProjectorEngine.SplitDroidSessionRecords` (`dash/server/KyberDash.Application/CanonSessionProjectorEngine.cs`) — and it **splits by what each source can measure**; it never merges the two. The
relational reader's stored figures (`SessionToolReader.cs`) apply the same split to a
session's stored rows, reading each record's stored `source.source_kind`, so the summary, tools,
and KW skill-load reads count a paired session's tool calls once. `ToolCallSourceRule`
(`dash/server/KyberDash.Domain/ToolCallSourceRule.cs`) holds that order for reads that work from
collected records: the source choice first, then the shared-call-id rule over the rows it kept. The
SQL reads follow the same order and also compute shared call ids only from the rows the source
choice kept, so a plugin row and a file row sharing a call id count once.

| The session's figure | Read from | Why |
|---|---|---|
| turn count, timeline turns, request roots, per-turn model, context turns | the **plugin rows** | the plugin is the PRIMARY mechanism and alone observes the turn boundary |
| tool invocations | the **file rows' tool records** when the transcript has any tool record for the session; otherwise the **plugin rows** | the plugin's tool spans cannot tell two calls of one session apart, because Factory's hook payload carries no call id ([ADR 0055](../adr/0055-factory-capture-is-a-hooks-plugin-pipeline.md), amended 2026-11-09), so the transcript is the tool source wherever it has one |
| duration | the **file rows' durations**, summed | the transcript carries each call's timestamp and the boundary it is measured from; the plugin's spans start and end at the same instant, so they measure no duration |
| token totals (input, output, cache read, cache creation) and the availability that gates them | the **file rows** | the file source is the only source of counters. Session totals are stored once as session usage; per-call and per-turn tokens are not measured |
| cost | the turn records **and** the counter records | the file row carries the only priced cost — the plugin rows carry none — and the two record sets are disjoint, so pricing the union prices nothing twice |

A paired Droid session has no per-turn token figure to draw. The per-turn spend chart therefore shows its
`turn-spend-not-measurable` state (any harness whose turns carry no counter gets the same state), while the overview tiles
show the file's session totals, read from reported session usage (see
[Session totals come from reported session usage](#session-totals-come-from-reported-session-usage)).

The split is **total over two buckets**: every Factory record lands in exactly one of them, the
**turn records** or the **counter records**, and `SplitDroidSessionRecords` is the one place that
assigns them. The two buckets are disjoint, so nothing is priced twice.

- **Turn records** — the plugin's records, and any Factory record of neither source, so a record
  is never dropped.
- **Counter records** — the file source's records, identified by the `codeburn/` source prefix.

The **file tool records** are not a third bucket. They are a view into the counter records: the
file source's `tool.invoke` records, returned alongside the split so the session derivation can
decide the tool-call source (the transcript's tool records when there are any, otherwise the
plugin's). The session derivation excludes `tool.invoke` records from the counter records it uses
for duration, tokens, cost, models and context. Tool records carry no tokens or cost, and their
time lies inside the parent llm call, so only the tool count reads them.

The file row in a paired session is a **counter carrier**: it contributes its counters and its
cost, and, for a session whose transcript has tool calls, its tool invocations and its duration.
It is not a turn, not a timeline entry and not a request root. A paired session's tool source is
one source only: the file tool records when there are any, otherwise the plugin's tool records.
Its duration is the sum of the file source's llm (non-tool) counter records' active durations,
which the active-duration rule in
[the Factory file source](telemetry-inventory.md#what-the-file-source-measures) defines. Tool
records are excluded, because their time already lies inside those durations.

Two more figures follow the same split. The **cost** is one figure over the union of the turn
records and the counter records — disjoint sets, so nothing is priced twice — and the cost-basis
verdict is computed over that same union. The **context analysis** reads the turn records, and
where no turn record carries a measured input — a paired Factory session's plugin turns report
no counter at all — it falls back to the counter records. Those carry the session usage the
companion file reported, once per session, so the session's totals come from reported session
usage while per-turn context is not measured: Factory records usage at session level and no
per-call or per-turn figure exists to keep (see
[the Factory file source](telemetry-inventory.md#what-the-file-source-measures)).

The session's **model** follows the same split: the turn records' model where a turn record
names one, the counter record's model where none does. See
[the model a Factory session publishes](telemetry-inventory.md#the-model-a-factory-session-publishes).

The rule is **inert for every other harness**: a record of another harness belongs to neither
list, so every other session keeps the derivation it has. A **plugin-only** Factory session
keeps the plugin's own declarations, so its totals read `not_measurable` with the reason the
plugin adapter gives; a **file-only** session keeps the file source's. The pairing is
**exact-match only** — no fuzzy join, no time window, no counter-equality join — and it never
fabricates: a paired session's totals are the file row's counters, and a plugin-only session's
totals are absent, never zero.

### Where the Factory file rows come from

The file source is read over, and both reads write the **same** rows.

- The **refresh** reads every Factory session under the history window — and only when a run is
  allowed to read folder sources at all (`settings.folder_import.scheduled` is off by default, so
  an unattended run reads none).
- The **plugin-captured counter pass** (`JobSchedulerService.RefreshPluginCapturedCounters`,
  `dash/server/KyberDash.Application/Services/JobSchedulerService.cs`) reads only the sessions the
  Factory plugin captured. It asks the store for the Droid sessions that have a record from the
  plugin's OTLP source (`kyberdash-factory-plugin`), newest first and at most 80 per pass, then
  `TranscriptIngestionService.RefreshPluginSessionFiles` finds each file through the `droid`
  registration's own reader — never a path built from a session id — and sends it through the same
  checkpoint check, mapper and store write the folder import uses. It writes per-file source
  checkpoints only: no refresh-run row, and no claim of history coverage. The pass runs in the one
  step that both `POST /api/kyber/refresh` (and the import paths) and every maintenance tick call
  before projection, so a plugin-captured session gains its counters on the next refresh or tick
  rather than waiting for a folder import that is off by default. A paused install
  (`settings.jobs.paused`) runs neither this pass nor the scheduled import on the timer, and refuses
  `POST /api/kyber/refresh`.

Both reads go through the same provider and the same synthesizer, so the rows carry the same
identity: a later folder import **replaces** the live rows rather than adding a second copy of
the same counters, and the split above still prices and counts nothing twice. The pass reads
only sessions the plugin captured — it never invents a Factory session the capture did not see —
and it runs under the caller's job guard, so it never overlaps a folder import.

A sessions root that exists but cannot be listed is skipped without a message, so the pass reads no
files and still succeeds. A session whose id is not a plain file name is not a session of ours: the
id comes out of a span, so it is data and never a path. The project's name comes from the
session's own file, the way the file source derives it, so the two paths file one session the
same way.

### Factory's native OpenTelemetry path (authorized, complementary)

Factory's own native export can be pointed at the KyberDash receiver:
`export OTEL_TELEMETRY_ENDPOINT="http://localhost:4318"` is Factory's own documented example,
and Droid pushes OTLP/HTTP directly, so no collector is needed and KyberDash is simply the
customer's own collector. The path is authorized as a **second, complementary** path
([ADR 0055](../adr/0055-factory-capture-is-a-hooks-plugin-pipeline.md)), never as the primary
one.

**The organisation's pin is read from the harness's own directory.** An organisation's managed
settings reach the machine two ways: the **cached view** the harness writes into its own
directory — `<home>/.factory/org-managed-settings.cache.json`, whose `managedSettings.telemetry`
carries the pinned values — and the **system-managed copy** (`settings.json` under the platform's
system-managed directory), whose `telemetry` block carries them. Both are read, so a machine that
holds only one of them still reports the organisation's pin. The cached view is **not** read from
the directory `FACTORY_DIR` moves: that variable moves the harness's **sessions tree** and
nothing else, so the harness keeps its own settings and its cached organisation settings in its
Nothing moves `$FACTORY_DIR` over the organisation-settings boundary (`FACTORY_DIR` scopes Factory's sessions tree only).

**The receiver.** `POST /v1/metrics` sits beside `POST /v1/traces` and `POST /v1/logs`
(`OtlpCollectorService` in `dash/server/KyberDash.Application/Services/OtlpCollectorService.cs`, wired by `OtlpEndpointMappings` in `dash/server/KyberDash.Api/Endpoints/OtlpEndpointMappings.cs`). OTLP/JSON and OTLP protobuf metrics are decoded (`OtlpCollector.DecodeMetricsJson`, `OtlpCollector.DecodeMetricsProtobuf`) and queued through `BoundedIngestWriter.TryEnqueueMetrics` (`dash/server/KyberDash.Application/BoundedIngestWriter.cs`) with the same admission, shedding and size-ceiling discipline as the span
path. Only OTLP/HTTP is documented for Factory — port 4318, no gRPC, no 4317 — so no other
protocol is added. Logs are never exported by Droid, so `/v1/logs` receives nothing from Factory.

**Where the metric points go.** Decoded metric points target the relational store's own `metric_point` table (`RelationalSchemaCatalog` in `dash/server/KyberDash.Domain/Schema/RelationalSchemaCatalog.cs`, written via `IOperationalStore.PutMetricPoints`). A point's identity digests everything the row carries — **including the interval the point's measurement covers** — so a re-delivered point lands on the row it already occupies instead of beside it.
row carries the metric's name, kind and unit, its aggregation temporality, the point's timestamp,
**the start of the interval the point's measurement covers**, and its value or its count and sum,
the point's attributes, the resource attributes, the scope,
and the exporter's `service.name` as the row's **source**. A point that carried no value of its
own keeps the value absent, never zero, and a point that declared no interval carries none —
absent, never a fabricated zero.

**What the row stores is the exporter's own content.** `attributes_json` holds the point's own
attributes and `resource_json` the resource attributes, and the store writes both **verbatim** —
it redacts nothing. The receiver is what decides, at the decode seam and before anything is
stored: it strips account identity from the metric **resource** and from the metric **point's own
attributes**, and from nested map or array values inside those attribute maps, exactly as it does
for spans and logs. So `resource_json` carries the exporter's
resource attributes (`service.name`, `service.version`, `os.type`, …), `attributes_json` carries
the point's own attributes, and neither carries `user.id`, `user.email` or `organization.id` —
Factory's native export puts those identity keys on every data point (the vocabulary table below
is the exporter's own, not the stored row's), and the receiver is where they are dropped, so they
never reach the stored row. The keys that survive are the correlation and usage evidence:
`session.id`, `conversation.id`, the whole `gen_ai.*` namespace, and the point's own measurement
attributes such as `model.id` or `skill.name`. Those are not identity, so they are kept.

The `metric_point` table and its `metric_point_start_time` child are declared in `RelationalSchemaCatalog`
and created by `SchemaDdlGenerator`; the interval start (`start_time_unix_nano`) is a first-class
child row (`metric_point_start_time`), absent when the point declared no interval, never a fabricated zero.

A metric point has **no span**, so its row carries **no harness attribution** — there is no span
to fingerprint — and the exporter's `service.name` is a source, not an attribution. That is also
why a **scoped per-harness wipe cannot clear these rows**: it cannot claim a row it cannot
attribute. No clean removes them, a full one included.

**Nothing projects them yet.** The canon projection and the dashboard have no metric concept, so
a metric point is a stored fact and not a figure the dashboard shows, and no reader is told a
metric was measured and shown as one. The projection that would read them is later work.

The writer's rule is **unchanged**: a sink that cannot persist metrics does not offer the port,
and the writer **refuses** the batch rather than accepting one it would drop. The arrival is
recorded as receiver activity under the single `otlp:metrics` key, carrying the number of points
the batch carried, and that audit write is fenced exactly like the span and log audit writes: a
failed audit row never fails the ingest it audits and never requeues the batch.

**The native span claim is withdrawn.** **No adapter claims a native span.** The `droid` adapter
recognises only the plugin envelope. It used to recognise the native `genai` fingerprint by
attribute — never by source name — and that fingerprint (`gen_ai.agent.name` = `droid`) sits on
the trace **root alone**. The registry normalises a group's score by the group's span count, so a
trace of one root and `k` children scores `1/(1+k)` against the registry's **0.6** threshold: a
real turn's trace has at least one child, scores at most **0.5**, and is quarantined. Measured
against real captured spans: **accepted 0, quarantined 2**. The `legacy` format's content-shaped
spans carry no attribute fingerprint at all — only span names, which no adapter may claim. A
native span therefore leaves the corpus for quarantine as **`unclaimed`**, and the quarantine row
keeps the whole decoded packet as the audit evidence. The native **metrics** path is untouched by
this: it is what remains of the native path.

The vocabulary Factory's own export uses is:

| Aspect | Value |
|---|---|
| Root span | `invoke_agent droid` (Internal) |
| Children | `chat <model>` (Client); `execute_tool <tool>` (Internal) — tool spans are siblings of the chat spans, never nested |
| Operation | `gen_ai.operation.name` ∈ `invoke_agent` \| `chat` \| `execute_tool` |
| Agent | `gen_ai.agent.name` = `droid`, on the root |
| Session | `gen_ai.conversation.id` = the Droid session id; `session.id` on every data point |
| Model | `gen_ai.request.model` (chat span) |
| Provider | `gen_ai.provider.name` ∈ `anthropic` \| `openai` \| `gcp.gemini` \| `x_ai` \| `deepseek` \| `mistral_ai` |
| Tool | `gen_ai.tool.name`, `gen_ai.tool.call.id`, `gen_ai.tool.type` = `function` |
| Outcome | `error.type` = `rejected` for a policy-denied tool call; `gen_ai.response.finish_reasons` (array) |
| Server | `server.address`, `server.port` |
| Content (gated) | `gen_ai.input.messages` (root), `gen_ai.output.messages` (chat), `gen_ai.tool.call.arguments`, `gen_ai.tool.call.result` |
| Common (every data point) | `user.id`, `user.email`, `organization.id`, `session.id`, `model.id`, `parent_session.id` |
| Resource | `service.name` = `cli`, `service.version`, `os.type`, `os.version`, `host.arch`, `terminal.type`, `telemetry.granularity` |

**Plugin-first precedence.** The plugin envelope is the only Factory span KyberDash claims, so
there is nothing for a native span to be counted with: every native span is quarantined as
`unclaimed` and never reaches the corpus.

**What the native path cannot do.** Its metrics carry **no token or cost counters** — Factory's
own documentation states that token and cost data "are not exported as customer OTEL metrics" —
and the export carries **no subagent lineage**. A Factory session's counters therefore still come
from the file source, and the native path replaces neither the plugin rows nor the file source's
counters.

**Where it is silently absent.** Factory's endpoint is configured by machine environment
variables (`OTEL_TELEMETRY_ENDPOINT` and its siblings); there is no personal `settings.json`
telemetry key. An organisation-managed `telemetry` block **overrides** those variables, so a
deployment under such an override exports nothing locally and the plugin path is the only
capture path in that deployment. KyberDash reports what it observes and never claims the native
path is available when none arrives.

## Local harness-source refresh

Session files also enter the store through `TranscriptIngestionService.RefreshHarnessSources`
(`dash/server/KyberDash.Application/Services/TranscriptIngestionService.cs`). Four callers reach it: the
timer while `settings.folder_import.scheduled` is on, `kyber import-history` and its API route, the
re-import after a clean, and the one import after a store rebuild. That path is the production local-history ingest; OTLP remains a separate receiver.
`kyberdash kyber refresh` is not one of them: like `kyber build`, it only rebuilds the derived tables from
stored records.

A run processes each harness source unit, a native file or a database conversation. It reads the units last active
since `commandStartedAt − N×7 days`, where N is **2** for a scheduled refresh and 1 to 52
for an import (default **1**), and imports all records of each. A conversation with no stored activity time is read too, as every chat in Cursor's chat database is ([details](#the-sqlite-source-reader)). The [runbook](runbook.md#2c-import-folder-history-kyber-import-history) owns
the import command's flags and exit codes.

Each accepted unit is persisted with `IRelationalStoreWriter.WriteBatch`: source, session, record, and `ingest_problem` rows with `record_provenance` and `source_checkpoint` children in one transaction, plus `IOperationalStore.UpsertSourceCheckpoint` and `UpsertRefreshRun`. Every
refresh run additionally records its coverage window in `refresh_run.history_weeks` — the
weeks that run read, except that the one-time re-read, which no weeks limit, records 2. The [runbook](runbook.md#2a-local-harness-source-refresh) says which runs count towards
the window the surfaces show, and what a clean does to it. Rows predating window tracking read as `null`, which
every surface renders as unknown with the reason "recorded before window tracking", never
coerced to a default or to zero
([honest unobservability](../rules/honest-unobservability.md)). A unit that was read but
yields no records keeps the status `ok`, with a record count of zero and no reason. A unit that could not be
read, parsed or stored has the status `failed` and the reason `SOURCE_UNREADABLE` in `last_error_code`. The Codex OTLP adapter (`CanonAdapters` in `dash/server/KyberDash.Domain/CanonAdapters.cs`) is the sixth fingerprint voter; see the Codex OTLP note in [telemetry-inventory](telemetry-inventory.md). When parser extraction rules change or a parser defect is repaired, bumping `RefreshSourceInput.ParserContractVersion` (e.g. `'4'` for Kilo sources) invalidates reusable checkpoints without deleting historical metadata, forcing `RefreshHarnessSources` to re-parse units and commit newly extracted records. `recordCount` is the number of records the latest read of the unit produced, zero when it failed. A true source-unreadable denial (typically macOS TCC on Group Containers)
is not retried as another user and does not fabricate rows: discovery reports `exists: true` with `accessError: permission-denied`, and doctor's `emptyVerdict`
names the path as not readable — permission denied — with a platform-specific remedy (Full
Disk Access on macOS, owner/permissions otherwise). A zero-record checkpoint remains a truthful count of *parsed* records
([honest unobservability](../rules/honest-unobservability.md)). After jobs
drain, the store is projected through `CanonSessionProjectorEngine.ProjectIncremental` — the same shared entry the live receiver uses
(see [The shared canonical projection](#the-shared-canonical-projection)). At the end of an engine pass
or a terminal import, `TranscriptIngestionService.PurgeExpiredContent` then deletes old text if the operator
turned that on ([ADR 0018](../adr/0018-kyberdash-content-retention-purge.md)); a terminal refresh never deletes text. Gemini is never a
stored harness id; split client surfaces stay distinct. A Gemini **selector label** may still
appear in the UI as usage / survey chrome; it is not `harness=gemini` in `canon.db`. A
surface's **Refresh data** (`POST /api/kyber/refresh`), which the engine refuses while jobs are paused, reads the plugin-captured counters, then runs the
projection and, if the operator turned it on, the deletion of old text. It imports no folder history: the timer does, while
`settings.folder_import.scheduled` is on (off by default) and jobs are not paused, and so does an import someone asks for ([ADR 0033](../adr/0033-kyberdash-surfaces-are-display-layers.md)).

The contract is [ADR 0016](../adr/0016-kyberdash-harness-source-refresh.md).

**A present-but-unreadable store is a problem, not an empty history.** Discovery does not silently skip
a SQLite store that exists but will not open, or that fails its required-table check: it records
`SQLITE_SOURCE_UNREADABLE` or `SQLITE_SOURCE_SCHEMA_MISSING`, attributed to the harness and naming the
database, and other harnesses continue. An **absent** store stays silent, because
absence is a negative existence check. The Kilo databases read through the same rule.

**A discovery problem goes when the database no longer has it.** An import that lists a database to the end deletes the
harness's stored problems whose location is that database and that it did not find again (`DiscoveryProblems.Store`). A
database it could not list keeps them. This does not wait for a session to be imported, because a session older than
the import window never is.

### Claude Desktop and CLI file-synth content

`claude-cli` and `claude-desktop` share the Claude JSONL path: counter envelopes
from the session file are synthesized into `synth:` records, and
`CanonSynth.SynthesizeEnvelopes` / `CanonSynth.Synthesize` attach `ReaderTurn` parts when a turn pairs.
Buckets the transcript supplies — `conversation_history` and
`tool_result_content` — land on the record; `system_prompt` and
`tool_definitions` remain `not_measurable` from session files alone (raw API
body logging is a separate owner gate). Pairing uses `nativeRecordId`
(Claude `message.id`) matched to the call `turnId`. Id-less calls and
id-map misses fall back to `turns[index]` unless the reader declares
`positionalPairingUnsafe`. A positional fallback whose turn carries its own
`nativeRecordId` still requires that id to equal the call's `turnId`, so
readers that stamp ids only reach the positional arm for id-less calls.
Cursor is never paired positionally. The reader honors the refresh
`dateRange` so window-sliced calls stay aligned, and advancing the Claude family `ParserContractVersion`
invalidates stale checkpoints so a subsequent folder import re-synthesizes the
empty desktop rows of every transcript last active inside its window. Transcripts last active before it stay counters-only. The
bucket table and repair boundary are in the
[telemetry inventory](telemetry-inventory.md#claude-desktop-and-cli-file-synth-parts-issue-216).

### Kilo Code content reader and id-based pairing

Kilo's shared runtime stores one `message` row per turn and one `part` row per fragment in
`~/.local/share/kilo/kilo.db` (`<kilo.db>:<sessionId>`). `TranscriptReaderRepository` (`dash/server/KyberDash.Data/Repositories/TranscriptReaderRepository.cs`) supports one turn per
**token-bearing** assistant message, in `time_created, id` order, with `nativeRecordId` equal to
the Kilo `message.id`. A missing store or session yields zero turns without throwing; a store that
exists but will not open keeps the open error, so the ingest seam reports it instead of reading an
empty history.

Pairing is by id, never by index: a zero-token assistant message (such as a router reply) makes the call list and reader turn list different lengths, so pairing uses `pairingId = message.id` and `positionalPairingUnsafe` rather than index alignment.

Measurability follows the store rather than the harness's ambition. `kilo`, `kilo-code` and
`kilo-shared-runtime` declare `['schema_cost', 'system_prompt', 'tool_definitions',
'instruction_context']` unmeasurable by default, while `kilo-vscode-legacy` declares every canonical
content key because the legacy task tree carries no reader-compatible parts. The buckets and what
supplies them are tabulated in the
[telemetry inventory](telemetry-inventory.md#kilo-code-capture-plugin-and-why-not-otlp).
When parser contract version is `'4'`, counters-only checkpoints under `'3'` are re-read rather than migrated, per ADR 0016's repair contract.

**Per-record measurability keys on the harness id for `kilo-vscode-legacy` only.**
`CanonSynth.SynthesizeCall` (`dash/server/KyberDash.Domain/CanonSynth.cs`) stamps measurability by `call.Provider` except for `kilo-vscode-legacy`, where it selects the envelope's harness id (`HarnessIdFor`) because `kilo-vscode-legacy` shares `kilo-code`'s provider string while reading the legacy task tree.

### Record identity and the window-independent ordinal

`CanonSynth.NativeRecordIdentity` (`dash/server/KyberDash.Domain/CanonSynth.cs`) picks a call's record identity from the first of these that exists:

1. the envelope's `nativeRecordId`, which falls back from `turnId`;
2. `turnId`;
3. `ParsedProviderCall.RecordIdentity` (`dash/server/KyberDash.Domain/CanonSynth.cs`), an identity-only field. Kilo sets it to the message id on every assistant call, in root and child sessions. Pairing and twin collapse never read it, so `PairingId` and collapse keys are unchanged;
4. the part of the deduplication key after `<provider>:<sessionId>:`;
5. otherwise a hash of session, timestamp, `llm.invoke` and an ordinal.

Kilo child-session (subagent) messages used to reach step 5. Their key starts with the child's session id, not the root's, so the prefix rule in step 4 missed.

The hash's ordinal is the call's occurrence index among the batch's kept calls with the same harness, the same native session id and the same timestamp, in source order (`CanonSynth.SynthesizeEnvelopes` and `CanonSynth.Synthesize`). It used to be the call's index in the whole windowed batch. The refresh window is cut by timestamp, so every call that shares a timestamp is either wholly in or wholly out. The ordinal therefore no longer moves when the window's start moves or when another session leaves the batch. Two distinct calls at the same instant still get distinct ids (occurrence 0, 1, …).

Before this change a re-read could mint a new id for the same hash-backed call on each run, and the old row stayed beside it. One Kilo session held 15,136 rows for its calls, up to four copies of each. Commits now supersede stale hash-backed copies; the retired v24 duplicate-record repair is recorded in [ADR 0016](../adr/0016-kyberdash-harness-source-refresh.md) (amended 2026-11-10) and the [runbook's schema 24 section](runbook.md#2e1-upgrading-the-store-to-schema-24-duplicate-record-repair).

## The shared canonical projection

Static dot-folder refresh and live OTLP are two ingress adapters over ONE canonical store,
and both end in the same projection of it
(`CanonSessionProjectorEngine.ProjectIncremental` in `dash/server/KyberDash.Application/CanonSessionProjectorEngine.cs`).
`CanonSessionProjectorEngine` is the sole full projection: it rebuilds dirty derived `session`,
`session_turn`, `run`, `execution`, `harness_rollup`, and `finding` rows via `CanonRollupsEngine` and
`CanonFindings`. Nothing else derives sessions — a second derivation or a second database is the
divergence this seam exists to prevent, and the manual `kyberdash kyber build` command runs the
exact same projection.

An update costs what the changed sessions cost, not what the store holds:

- A pass reads the records of the sessions it rebuilds, and of the few that hold no evidence and so
  have no stored projection. It finds them through the session index, never by scanning `record`.
- `run` and `execution` rows are written only for the runs that changed.
- `CanonRollupsEngine` keeps each session's token and tool totals between passes and reads again only
  the sessions the pass changed. The kept totals stand for one watermark, the record write marker and
  the detector version. A pass that did not start from that watermark empties them. When another process
  finishes a pass while the rollups are being written, they are projected again from the records, up to
  three times. If every attempt is overtaken, the stored rollups can be stale until the next request to
  the same process, which projects them again. If that process ends first, they can be stale until a
  later pass changes a session. The first rollup after a start reads every session.
- When a request, a maintenance job, a refresh or `kyber build` runs a pass and its rollups as one update,
  no other pass of that process starts until those rollups are written. One pass can wait for that;
  any other that arrives meanwhile is refused, and a request then answers from the stored projection.
- Rollups projected on their own, as cleaning does, do not hold back a pass. One that finishes meanwhile
  counts like another process's, so they are projected again.
- A session too large for a request to rebuild waits for the maintenance pass, and its new records join
  the rollups with it at the latest.
- A store fault while the rollups are projected does not fail the request, and the next request projects
  them again.
- A write that moves a record from one session to another marks both sessions dirty.

`ProjectionQueryBudgetTests` fails when an update runs more statements on a larger store, or when a
one-session read scans every record.

Inside the running `kyberdash web` server, `OtlpCollectorService` accepts span/log/metric batches into
`BoundedIngestWriter` (which enforces 64 MiB request / 256 MiB pending bounds and 64 KiB
UTF-8-safe content truncation via `CanonValidation`), notifies `JobSchedulerService` / `DashEndpointMappings` on
updates, and relies on `JobSchedulerService` (coordinated via `JobsLease` on `jobs.lock`) and incremental
dirty-key projection rather than recomputing the whole corpus on every incoming OTLP request.

The incremental projection rests on three tables, with no other bookkeeping: `store_write_marker`
(`records_write_seq`, a counter that rises by exactly 1 per record-changing write; an absent row reads 0),
`projection_dirty_range` (`from_seq`, `to_seq`: the writes since `from_seq`, up to `to_seq`) and
`projection_dirty_session` (the session keys those writes touched). A maintenance pass is skipped when
`projection_state.records_marker` equals the write marker, `projection_state.projection_schema_version` equals
`RelationalStoreVersions.SchemaVersion`, `store_state.detector_version` equals `RelationalStoreVersions.DetectorVersion`,
no dirty state names work (a stored dirty range that is wildcard or lists any session key, such as a session a read
pass deferred, keeps the pass running), and the store either has no records or holds at least one session projection.
A read-path pass is skipped on the marker and schema version alone. A new store stamps the current detector version and only a full maintenance pass restamps it (opening a
store or a budget-bounded read pass never does), so bumping the constant makes the next maintenance pass run in
full; unchanged session/run/execution rows also avoid redundant writes.

- **Which writes move the marker.** Only `IRelationalStoreWriter.WriteBatch` (when it carries at least one
  session or record), `IRelationalStoreWriter.ReplaceSource` (when the replacement batch carries at least one
  session or record, or when the replaced source already held at least one record),
  `IRelationalStoreWriter.DeleteSource`, `IRelationalStoreWriter.ClearEstimatedRecordTokens` (when
  `estimated != EstimatedRecordTokens.None`), `IRequestContentStore.ReplaceRequestContent` (when the target
  record exists), and `IOperationalStore.AdvanceWriteMarker`. Problems, quarantine, provenance, metrics,
  checkpoints, settings and every projector output write leave it alone, so a projection pass never
  invalidates itself. For a record write, the marker and the dirty range move in its own
  transaction (`RecordWriter`, `RequestContentStore`, and `InMemoryRelationalStore` in its lock), so a
  rejected write moves nothing and a caller cannot forget the bump. `AdvanceWriteMarker` alone writes no
  record and moves only the marker.
- **Which keys a write marks dirty.** `WriteBatch` marks the union of its session keys, its records'
  session keys, and any prior session that owned a span the write took over. `ReplaceSource` marks the
  union of the sessions the replaced source held before the write, the replacement batch's session keys and
  records' session keys, and any prior owner of a span the replacement took over. `ReplaceRequestContent`
  marks the target record's session key. A record with no session key (in `WriteBatch` or `ReplaceSource`, in
  the replaced source before `ReplaceSource`, or as the target of `ReplaceRequestContent`), every
  `DeleteSource` (the cascade removes records of sessions the call does not name), and every marker-advancing
  `ClearEstimatedRecordTokens` make the write a wildcard: a range with no `projection_dirty_session` rows,
  meaning every session. `AdvanceWriteMarker` moves the marker without updating `projection_dirty_range`,
  forcing a full pass.
- **Merge rules.** A write continues the stored range when its `to_seq` equals the marker before the write:
  `from_seq` stays, `to_seq` becomes the new marker, a keyed write adds its keys (duplicates ignored) and a
  wildcard write drops the key rows. A keyed write never adds keys to a wildcard range. When the stored
  range is absent or its `to_seq` differs from the marker, the range restarts at the marker before the write.
  The projector rebuilds only the keys of a range that ends at the current marker and starts at the marker it
  last projected; any other combination is a full pass.
- **A write during a pass is never lost.** When the marker moved while a pass ran, the pass stamps
  `records_marker` with the marker it read, not the newer one, and keeps the new writes dirty (range from the
  marker it read to the newer marker, keys stored plus deferred or failed; wildcard stays wildcard; anything else
  clears), so the next pass rebuilds them. Every race in this path degrades to a full pass, never to a
  skipped session.

The C# canonical engine under `dash/server/` owns the relational SQLite layout:
- **Storage & transport (`CanonDbPath`, `RelationalSchemaCatalog`, `SchemaDdlGenerator`, `StoreLifecycle`, `SqliteStoreDatabase`)**:
  reads and writes `canon.db` in process through `Microsoft.Data.Sqlite.Core` over the system SQLite
  (avoiding the native `SQLitePCLRaw.lib.e_sqlite3` package) under `CanonDbPath.Resolve`. On Windows
  that library is `winsqlite3.dll`, which ships with the operating system, and nothing on the path
  named `sqlite3.dll` is loaded. The engine refuses to start on a system SQLite older than 3.25 or
  without the JSON functions.
- **Ingestion & normalization (`CanonicalRecord`, `CanonValidation`, `CanonAdapters`, `CanonIngestPipeline`, `OtlpCollector`, `BoundedIngestWriter`)**:
  decodes OTLP JSON and Protobuf wires, validates token invariants, runs eight harness adapters,
  and routes unmatched traffic to quarantine.
- **Pricing, analysis, and projection (`CanonPricing`, `CachedTokenCounter`, `CanonContextAnalysis`, `CanonFindings`, `CanonRollupsEngine`, `CanonSessionProjectorEngine`)**:
  applies embedded pricing snapshots and overrides, token memoization, context composition,
  D5/D6/D8 findings, run/execution rollups, twin-turn deduplication, and `session_turn` rows
  (`IProjectionStore.ReplaceSessionTurns`).
- **Server & job hosting (`MapDashApiEndpoints`, `OtlpCollectorService`, `SettingsService`, `CleanService`, `JobSchedulerService`, `KyberBridgeEngine`, `DashEndpointMappings`)**:
  serves `/api/kyber/*`, `/api/events` SSE, and embedded web UI assets (`KyberDash.Api.web.json`)
  while keeping `JobSchedulerService` and `OtlpCollectorService` in-process under `JobsLease` and `EngineOwner`.
- **Fallback synthesis & checkpointed refresh (`CanonSynth`, `CanonSynthDedup`, `TranscriptReaderRepository`, `CanonRefreshEngine`)**:
  synthesizes provider transcripts, enforces OTLP precedence with `DEDUP_DISAGREEMENT` audit
  problems, and tracks `UpsertSourceCheckpoint` checkpoints. `PurgeExpiredContent` (`TranscriptIngestionService`) deletes old text when the operator turned that on.
Raw `records` are never synthesized into sessions for reporting: until the
projection has turned accepted spans into derived rows, a record-only group is not a session
and appears on no report surface or selector inventory.

A record group with no model-call turn is not a session, but a **recognized model call is a
session even when it carries no counters and no content**. Recognition is the adapter's
attribution, not the presence of a measurable field: `buildSessions` treats an `llm.invoke`
non-roll-up record as a turn (`turnsOf`), so a group holding one is projected as a visible
session whose absent dimensions are stated rather than fabricated. `analyzeContext` answers
`measurable: false` with a reason — `no_message_structure` when no *measured* turn supplied
parts — each content bucket the records cannot supply is `not_measurable` with a reason, and
`buildSessionRow` counts the turns it could not chart as `unmeasuredTurns`. No recognized
model call is skipped silently: an unattributed-only group with no evidence still increments
`skipped`, and a markerless boundary or context span quarantines with no session diagnostic. A turn
that carries no counters projects instead of being dropped. A turn
whose harness normalizes to `unattributed` keeps the older evidence test: the legacy collector
stamped `llm.invoke` on spans no adapter claimed, so a bare unattributed turn with no counters
and no content is still ambient telemetry, while an unattributed turn that carries counters
still builds. `turnsOf` is unchanged, so HTTP and other structural spans still cannot become
turns and the ambient-telemetry protection holds.

A counter-less turn's captured content is not charted today. `buildSessionRow` passes only
turns with a measured input to `analyzeContext`, because a content-bearing turn with no input
counter would produce a negative residual and a pressure figure computed from the absent
counter rather than from the model's context. Projecting that content needs an analysis-layer
contract that separates the buckets from the missing counter; until then such a turn shows no prompt
content in the composition chart. OpenCode steps carry usage whenever OpenCode reports it, so
OpenCode sessions are not in this case.

The one harness-scoped exception to that derivation is Factory's: a session both capture sources
observed is **split** between them — the plugin rows are its turns, the file rows are its
counters and, where the transcript has them, its tool calls and duration — and the rule that splits
it is in
[the Factory source-precedence rule](#the-factory-source-precedence-rule).

### Run-outcome step memory bound

`CanonRollupsEngine.ProjectRunsAndHarnesses` (`dash/server/KyberDash.Application/CanonRollupsEngine.cs`) derives each execution's outcome from its records via `CanonFindings.DeriveOutcome`. It reads each record's content and parts and releases them cleanly so outcome derivation scales cleanly.

Session projection (`CanonSessionProjectorEngine.ProjectIncremental`) collapses duplicate twin turns per session and writes normalized `session` and compressed `session_turn` rows.

## Relational store and schema catalog (schema 30)

The live store is the normalized relational schema at schema 30.
`RelationalSchemaCatalog` (`dash/server/KyberDash.Domain/Schema/RelationalSchemaCatalog.cs`) is the
single static source of every table, column, key, foreign key, check, and index;
`SchemaDdlGenerator` emits the deterministic `CREATE TABLE` DDL from it, and the stored-fields
view and catalog tests read it directly. The [store components](#store-components) implement the
store seams against `canon.db` (`CanonDbPath.Resolve`), stamped at `SchemaVersion = 30`. The versions since 25 added the `total` token
class (26, a session figure a harness reports with no input/output split), the `record_response_id` and `record_request_id`
children (27, the ids the twin join reads), `content_part_withheld_tokenizer` (28), `session_context_turn_tokenizer` plus
`tool_definition_tokenizer` (29, the tokenizer label beside each text-derived count) and `record_skill_listing` (30, the
skill names a harness listed to the agent on a record). `record_reported_context_window` is the one table added since
without a bump ([ADR 0101](../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md)). Each bump follows the rebuild-and-re-ingest pattern, so no stored
figure survives without the label or id it now needs, and every source is mapped again by the current mappers.

```mermaid
flowchart LR
    CAT["RelationalSchemaCatalog<br/>single static source"]
    DDL["SchemaDdlGenerator<br/>deterministic DDL"]
    COL["Collector DTOs<br/>CollectedBatch"]
    W["IRelationalStoreWriter<br/>WriteBatch"]
    DB[("canon.db<br/>schema 30")]
    R["IRelationalStoreReader<br/>read-time aggregates"]
    P["IProjectionStore<br/>sessions / runs / findings"]
    O["IOperationalStore<br/>settings / quarantine / problems"]
    CAT --> DDL --> DB
    COL --> W --> DB
    DB --> R
    DB --> P
    DB --> O
```

Catalog rules, enforced by `RelationalSchemaCatalogTests`:

- Every column is `NOT NULL` and typed only `INTEGER`, `REAL`, or `TEXT` (booleans are
  `INTEGER CHECK (x IN (0, 1))`, timestamps are ISO-8601 UTC `TEXT`, enums are `TEXT CHECK`).
  There are no `BLOB`, `*_json`, `payload`, `raw`, or EAV columns.
- Optional values live in 0..1 child tables keyed to the parent: a missing row means
  "not reported", never `""`, `0`, `NULL`, or a status flag.
- Every foreign key is `ON DELETE CASCADE`. Ordered multi-item children carry a non-null
  `position` (`IsRepeatedItem`); non-repeated composite keys are allow-listed instead.
- Projection tables store only non-derivable outputs. Turn counts, token totals, durations,
  models, costs, cache ratios, tool counts, coverage, problems, and reconciliation are computed
  at read time (DD-13) by the purpose-named figures reads — `IRelationalStoreReader.SessionListFigures`,
  `SessionSummaryFigures`, `SessionTurnFigures`, `TurnFigures` — and never stored.
- Mutually exclusive verdicts use exclusive pairs: `session_context` vs
  `session_context_unmeasurable`, `session_schema` vs `session_schema_unmeasurable`, and
  `content_part_text` vs `content_part_withheld`.
- `LegacyTableReplacementMap`
  (`dash/server/KyberDash.Domain/Schema/LegacyTableReplacementMap.cs`) maps all 22 v24
  retired v24 tables to typed replacement tables or documented removals (OTLP raw log tables
  removed, priced cost read at read time, measurability maps dropped).

### Store components

Each store contract has its own class in `dash/server/KyberDash.Data/Repositories/`. A component
receives what it needs through its constructor and no component inherits from another
([ADR 0098](../adr/0098-kyberdash-store-is-composed-from-single-owner-components.md)).

| Component | Contract | Owns |
|---|---|---|
| `SqliteStoreDatabase` | `IStoreDatabase` | Connections, statement execution and the circuit breaker |
| `StoreLifecycle` | `IStoreTransactions`, `IStoreMaintenance` | Creating, checking and rebuilding the file, the one write lock and the one initialized flag |
| `RecordWriter` | `IRelationalStoreWriter` | Writing collected records, sources and problems |
| `RequestContentStore` | `IRequestContentStore` | Replacing the content of a stored request |
| `ProjectionStore` | `IProjectionStore` | The precomputed sessions, runs, rollups, findings and predictions |
| `SessionProjectionReader` | `ISessionProjectionReads` | Reading whole precomputed sessions, for `ProjectionStore` and the readers |
| `OperationalStore` | `IOperationalStore` | Settings, checkpoints, quarantine, problems and store state |
| `SessionRecordReader` | `ISessionRecordReader` | Loading sessions and their records |
| `RecordDetailReader` | `IRecordDetailReader` | One kind of record detail at a time |
| `StoredFieldsReader` | `IStoredFieldsReader` | The stored-fields inventory and table pages |
| `SessionSectionReader` | `ISessionSectionReader` | One page of a session section |
| `SessionToolReader` | `ISessionToolReader` | Tool and skill use |
| `SessionFigureReader` | `ISessionFigureReader` | List, summary, report and turn figures |
| `ModelUsageReader` | `IModelUsageReader` | The models that ran without a size from the tool, and the sessions they ran in |

`IRelationalStoreReader` is the sum of the seven reader contracts; `RelationalStoreReader` passes each
call to the reader that owns it. A new consumer takes the smallest contract that serves it.
`IStoreDatabase` resolves through `StoreLifecycle`, so no component can reach a store that has not
been opened. `StoreCompositionTests` fails when a store class inherits from another product class.

`IStoreDatabase` takes statements, not SQL text. A statement is a sealed type in `Repositories/Statements/`:
its SQL is a constant in the `StoreSql` attribute and its values are checked properties bound as parameters
([ADR 0100](../adr/0100-a-kyberdash-store-statement-is-a-type-with-fixed-sql.md)). `CreateTablesStatement` and
`StoredTableStatement` name tables, so they take the schema catalog's definitions and refuse any other.
A read of record details has one statement for every scope: `RecordScope` names some sessions, a span, or a span of a
session, and its subquery yields their span ids without scanning a table. The number of sessions read does not change the
statement or how many run.
A read of whole precomputed sessions reads their headers first, and then each detail table once by the list of their ids.
A statement refuses an empty id, so a caller turns a blank filter into no filter first.
A write is one list of statements that runs in one transaction. `RecordWriter` puts the list together with a static helper
for each area: `RecordContentSql`, `RecordToolSql`, `IngestProblemSql` and `StoreWriteMarker`. `ProjectionStore` does so
with `ProjectionWriteSql`, and `OperationalStore` with `OperationalWriteSql`.
No method takes SQL text. `StoreStatementContractTests` lists the files that set a command's text and fails when another
one does.

`AddDashDataServices` registers these components, the data-layer repositories that sit on
them, and every harness mapper; the live read path (`KyberBridgeEngine`, projection, rollups,
refresh) runs on the relational seams above.
`LegacyTableReplacementMap` records how the retired v24 tables map to the relational tables.

## Collector boundary and mapping pipeline

Harness formats never reach SQLite directly. They are normalized into static collector DTOs
(`CollectedTypes.cs` in `dash/server/KyberDash.Domain/Collector/`, kept under
`namespace KyberDash.Data.Collector` so `KyberDash.Contracts` can reference them without
depending on `KyberDash.Data`):

- Enums `RecordOp` (`llm.invoke` / `tool.invoke` / `agent.invoke` / `unspecified`),
  `RecordKind`, `RecordStatus`, `TokenClass`, `SourceKind` (`file` / `otlp`), and
  `ContentBucket` map 1:1 to `record` / `record_token_count` / `source` / `content_part` columns.
- `CollectedSource(HarnessId, Kind, Locator)` feeds `source`;
  `CollectedSession(SessionKey, HarnessId, NativeSessionId, Workspace, Title, ReportedUsage)`
  feeds `session` plus `session_title` / `session_workspace` / `session_repository` /
  `session_branch` / `session_model_usage`; `CollectedRecord` fans out to `record` and its
  `record_*`, `content_part*`, `tool_definition*`, `tool_call*`, and `agent_invocation*`
  children; `CollectedProblem` feeds `ingest_problem` and its optional child tables.

The pipeline seam lives in `dash/server/KyberDash.Data/Collector/Sources/`:
`IHarnessSourceReader` discovers native units over the `IHarnessFileSystem` seam (symlink-safe,
test-scriptable), `IHarnessMapper` maps one `NativeSourceUnit` to one `CollectedBatch` without
touching the filesystem or clock, and `HarnessSourceRegistry` owns registration through the
consumer-facing `IHarnessSourceRegistry` contract — BL-2 harness
coverage, `CanonPricing.NormalizeHarnessName` alias folding (`claude-desktop -> claude-code`,
`cursor-agent -> cursor`), the `antigravity-cli` statusline cache, BL-3 exclusions (`windsurf`,
`aider`), and the `SOURCE_FORMAT_UNEVIDENCED` verdict for `zcode` and other unevidenced formats.
`IRelationalStoreWriter.WriteBatch` persists one batch (`source`, `session`, `record`,
`ingest_problem` rows and children) atomically; `DeleteSource` cascades by `ON DELETE CASCADE`;
`WriteProblem` persists a single diagnostic and `DeleteProblem` removes one by key. A file re-import uses
`ReplaceSource`, which deletes the file's stored source and writes its new batch in one transaction, so a
refused write keeps the rows it had, spans shared with another file included.

- **One span, more than one source.** A forked or resumed Claude Code transcript copies its parent's lines,
  the parent's session id and message ids included, so the parent file and the fork map to the same span ids.
  `WriteBatch` deletes a record already stored under a span id before inserting it, so the latest write owns
  the span and its child rows go with the delete; a span id repeated inside one batch is still refused with
  `STORE_CONSTRAINT_VIOLATED`. A token or cost figure is never counted once per copy. Every file that wrote a
  span keeps a row in `record_source_claim`; deleting or re-importing the owning file first hands each span
  another file still claims to that file, so a span goes only when no file claims it. The table is additive:
  `CREATE TABLE IF NOT EXISTS` adds it to an existing store at start-up with no schema version change. Just
  before it does, the store marks every folder checkpoint `invalidated`, so the next folder import, whenever it
  runs, re-reads every file and records its claims; that step imports nothing by itself.
- **A failure clears on the next success.** A unit whose import fails records the problem
  `source-unreadable:<harness>:<source key>` (`CanonRefreshEngine.SourceUnreadableProblemKey`). The unit's next
  import attempt deletes it before writing, in both `CanonRefreshEngine` and `TranscriptIngestionService`, and a
  failure records it again, so a committed import never keeps a stale failure. Only a store row refusal
  (`STORE_CONSTRAINT_VIOLATED`, `STORE_JSON_TEXT_REFUSED`, or SQLite constraint code 19) fails just its unit; any
  other validation error fails the pass.

### Unreported OTLP counters, start times and durations

The live OTLP receiver queues decoded traces through `BoundedIngestWriter` into `CanonIngestPipeline`, which
normalizes with `CanonAdapters`. That path, not the file-refresh span mappers, is what a running dashboard
stores. Token rows follow the selected adapter's parsed and validated measurement, including that adapter's
alias precedence. A writer does not re-read a generic alias the adapter ignored. A counter-less Claude
`claude.model` span is accepted as `llm.invoke` and writes no token rows. A partial Droid `factory.turn`
writes a row only for a class the Droid adapter parsed. A cache-read-only Droid turn keeps the cache row and
does not invent or subtract a missing input count.

Every OTLP span mapper (`ClaudeSpanMapper`, `DroidSpanMapper`, `CodexSpanMapper`, `CopilotSpanMapper`,
`PiSpanMapper`, `OpenCodeSpanMapper`, `AntigravitySpanMapper`) returns no usage when the span sent no token
counters, including an `llm.invoke` span. `OtlpSpanMapperCore.AppendReportedTokenRows` writes a
`record_token_count` row only for a class that mapper parsed. Shared key presence and a generic alias the
mapper does not read are not measurements. A malformed OpenCode cache-read beside a valid input writes no
cache-read zero. Antigravity does not write a cache-creation row from the generic cache-creation alias.
Cache-only Codex keeps the cache row and invents no input row. When Codex input is present, cache greater
than reported input is rejected and is not reinterpreted as exclusive. OpenCode rejects a negative reasoning
counter even when output is absent; positive or zero OpenCode reasoning without output writes no reasoning row,
because OpenCode adds the two counters up. If that sum does not fit in a 64-bit counter, output is not measured. The
other mappers keep a reasoning row whose output was not reported. An omitted sibling class stays omitted. A reported
zero stays a zero row, including a reasoning zero. Collectors do not clamp a negative counter to zero, and a negative
fraction rounds down: `MapSpans` records a `TOKEN_NEGATIVE_*` problem, or `TOKEN_REASONING_EXCEEDS_OUTPUT` for the
reasoning counter, and writes no record. Droid and Antigravity read the reasoning counter, including a measured zero.

A span with no token counter and no operation name is a model call only when its name is one a harness uses for
nothing else (`CanonAdapters.IsModelCallName`); containing `llm` or ending in `.response` is not enough. Hydration
marks each token class measured when the record has a row for it and not measurable when it has none.

`OtlpLogMapper.ToCollectedRecord` follows the same per-class rule. It writes a token row only for a class the
selected adapter marked measured. A present but malformed value, or an alias the adapter does not read, is not
a measurement. Codex reasoning uses the adapter order `codex.usage.reasoning_output_tokens` then
`gen_ai.usage.reasoning_tokens`. It does not copy the adapter's default zeros for a missing key.

The repository's accepted Codex model-span fixture is named `codex.response`. A counter-less span with that
name is `llm.invoke`. The production exported name of Codex `handle_responses` remains an owner-capture gate
in the telemetry inventory.

The live JSON and protobuf decoders reject a span that lacks `startTimeUnixNano` or `endTimeUnixNano` before
mapping; they do not persist a span with a null timestamp. A span without a usable start records
`OTLP_SPAN_INVALID_TIMESTAMP` and writes no record. `SpanTiming` decides which timestamps are usable: one that cannot be
parsed, or that is `0` (an unset protobuf field), is not. The batch span mapper then also accepts a positive
`StartTimeUnixNano`. Collectors on this path do not stamp `1970-01-01`. `SpanTiming` decides durations too. A duration that is
missing, non-finite, negative or ends past the last calendar date stays `ReportedDurationMs = null` and writes no
`record_reported_duration` row; the rest of the span is kept. The timeline API serializes that missing duration as null. File-side import-time
timestamp fallbacks, invented prices, default model ids and nested identity redaction stay on their own issues.

### The SQLite source reader

Kilo (`kilo.db`), Warp (`warp.sqlite`), Cursor (`state.vscdb`) and Devin (`sessions.db`) keep their history in SQLite
stores, and one shared reader, `SqliteHarnessSourceReader`, turns them into the row exports the mappers already parse
(`dash/server/KyberDash.Data/Collector/`). Each harness supplies an `ISqliteConversationSource` that lists its
conversations and writes one conversation's export; the reader owns discovery, the open rule, the limits and the problems.

- **One unit per conversation.** The `SourceKey` is `<database full path>#<conversation id>`, the revision token is per
  conversation (a changed token makes the stored checkpoint stale), and the source-root label is the database
  file name. A whole-database export would put gigabytes in one string. Kilo's unit is a root session with its non-archived
  subagent sessions; Cursor's is one composer; Warp's and Devin's are one conversation and one session.
- **Parser contract.** Every unit of `kilo-sqlite`, `warp-sqlite` and `devin-sqlite` is stamped "4"
  (`HarnessSourceRegistry.SqliteRowExportParserContractVersion`), and every unit of `cursor-vscdb` "5"
  (`CursorMessageModelParserContractVersion`), so the next import reads again what an older build imported.
- **Read-only open with fallbacks.** The database opens `Mode=ReadOnly` with a 1000 ms busy timeout. When the directory is
  read-only or the file is locked, the reader reopens it as an immutable URI when no non-empty `-wal` exists; otherwise it
  copies the database and its `-wal` into `<state directory>/sqlite-ro` (beside `canon.db`, so `KYBER_CANON_DB` keeps test
  copies out of the home folder), refuses a copy whose source changed during the copy, and opens the copy read-only. A
  missing file or a permission denial is not retried. The decision is the pure `SqliteSourceOpenPolicy`; the
  `MicrosoftDataSqliteHarnessSource` adapter (over `Microsoft.Data.Sqlite.Core` and the system SQLite) only executes it.
- **Fixed queries.** Each query is a sealed type that implements `IHarnessQuery`, in the `<harness>Queries.cs` file of its
  harness. The two that read a database's own schema are in `HarnessSchemaQueries.cs`. Its SQL is a constant in the
  `HarnessSql` attribute and its values are bound as parameters. Unlike in the [store](#store-components), a value is not
  checked first. `HarnessQueryContractTests` runs each one on a database with only the columns the readers require and
  the table of a Cursor workspace.
- **Limits.** `HarnessSqliteLimits`: 128 MiB per export, 4 GiB per database copy, a 30 s command timeout, a 1000 ms busy
  timeout. A hit is a recorded problem; a conversation over the export cap is refused, never truncated.
- **Problems, never silence.** Discovery failures are `CollectedProblem` warnings keyed
  `sqlite-source:<code>:<harness>:<path>`: `SQLITE_SOURCE_UNREADABLE` (the database cannot be opened or read) and
  `SQLITE_SOURCE_SCHEMA_MISSING` (a required table or column is absent, so the database is refused rather than half read).
  They go once the database lists without them ([when](#local-harness-source-refresh)).
  Read failures fail only their unit with `SQLITE_EXPORT_CAP_EXCEEDED` or `SQLITE_COPY_CAP_EXCEEDED`. An Antigravity `.pb`
  file, whose format has no schema here, records `ANTIGRAVITY_PB_UNREADABLE` instead of an empty batch. See the
  [runbook](runbook.md) for the operator's response.
- **Time window.** Discovery skips a conversation last active before the import's start (Kilo's newest session in the
  tree, Warp `last_modified_at`, Devin `last_activity_at`). A conversation without that time is read, however old: a Kilo
  session with no messages, a Devin session with an empty time, a Warp conversation whose time is empty or not a date. In
  Kilo and Devin a time that is not usable is a recorded problem instead, and the conversation is not read. Cursor lists
  every composer from the bubble keys, because the table has no activity column and discovery does not read the messages.
- **What each harness reports.** A Cursor turn is one user bubble plus the assistant bubbles that follow it in time;
  assistant bubbles before any user bubble form one leading turn. Its model comes from the user's message, or from an
  answer when the message gives none, and its context size from Cursor's context meter only
  ([rules](field-register.md#cursor)). The meter is part of the revision token, because Cursor can move it after the last
  message. A Cursor workspace with no `composer.composerData` row stays silent. Kilo's reported input is fresh plus cache-read plus
  cache-write tokens. Warp exports one total per model, so there is no input/output split, and its blocks are read once per
  database per discovery pass. Devin `total_time_ms` becomes the record's reported duration. A value the harness did not
  report is stored as not measured, never estimated (see the [field register](field-register.md)).

## Analytics read path, error envelope, and stored-fields surface

`KyberBridgeEngine` (`dash/server/KyberDash.Application/KyberBridgeEngine.cs`) reads only the
relational seams: session aggregates and records from `IRelationalStoreReader`, runs,
executions, harness rollups, findings, and predictions from `IProjectionStore`, and settings,
quarantine, problems, and audit rows from `IOperationalStore`, with published pricing supplied
as the read-time `IModelPricingLookup`. A session whose read fails is isolated: the answer
carries `projection_status = "PROJECTION_FAILED"` while the remaining sessions answer normally,
and the fault is surfaced through `GetCoverage`. Harness-reported and read-time published costs
stay separate (`cost_reported` vs `cost`, plus a `cost_basis_mismatch` verdict) and are never
blended.

Analytics computation stays in the shared engine service (`ExecuteAnalytics`); the HTTP routes
under `/api/kyber/analytics/*` and the MCP stdio adapter (`McpStdioHost`, eight additive
loopback routes) share the same schemas, results, and errors. The MCP adapter never opens
SQLite and never derives a domain figure. The versioned envelope (`contractVersion: 1`) carries
`scope`, `data` (a measured empty result is distinct from unavailable data), `measurement`,
`coverage`, `freshness` (engine instance and store/projection generation — request time is
never substituted), `evidence`, `pagination`, and `error` (stable code, safe message, hint —
never raw DB payloads). Status follows the envelope error: 200 when `error` is null; 400 for
`invalid_request` / `unsupported_query`; 404 for `not_found`; 409 for `stale_cursor`; 413 for
`budget_exceeded`; 503 for `ANALYTICS_STORE_UNAVAILABLE` / `incompatible_engine` / `cancelled`;
500 for `internal_error`. Operations are `status`, `catalog`, `query`, `search-sessions`,
`inspect`, `findings`, `compare`, and `outcomes`.

The stored-fields inspection surface is two routes under
`GET /api/kyber/session/{sessionKey}/stored-fields` (never `/api/sessions/...`),
mapped in `DashEndpointMappings.StoredFieldsInventoryAsync` and
`DashEndpointMappings.StoredFieldRowsAsync` and served via
`IDashboardQueryService` from `KyberBridgeEngine.GetStoredFieldsInventory` and
`KyberBridgeEngine.GetStoredFieldsRows`. The inventory route answers the
content-free inventory alone — a `StoredFieldsInventoryView(SessionKey, Tables)` of
`StoredTableFields` entries (`tableName`, `columnNames`, `rows`, `missingParentKeys`)
walked from `RelationalSchemaCatalog` in catalog order by
`IRelationalStoreReader.StoredFieldsInventory`. A table's rows load only when the
viewer opens that table, one page of 25 at a time, through
`IRelationalStoreReader.StoredFieldsRows(sessionKey, table, page, limit)`, which
reads that table's rows in SQL; `table` must be one the inventory lists (a
catalog-table allowlist), else the route answers 404. Every reachable catalog
column is labeled `table.column`; a parent key with no row in an optional child table is listed
in `missingParentKeys` and rendered as "not reported" (never `0` or `""`). An unknown session
answers HTTP 404.

## Read-path invariants and the read-model register

A read is shaped by its consumer. Every dashboard read answers from one purpose-named store
method whose result **is** the page's shape, so a page cannot over-fetch by accident and a new
page gets a new named read instead of borrowing a broad one. On a small store this is invisible;
on a store where one session holds half a gigabyte of captured text it is the difference between
a page that paints and a request that materializes the corpus before discarding most of it.

The contract lives in the seven reader interfaces `IRelationalStoreReader` combines
(`dash/server/KyberDash.Contracts/Repositories/`), whose XML docs state
each read's scope and content policy. Three invariants hold over it:

- **Selecting a session never materializes its content.** The list, summary, section and turn
  reads carry figures computed from record scalars only.
- **Selecting a turn never materializes the session.** `TurnFigures` is scoped to one turn index.
- **Content text is read by coordinate, not by session.** `TurnContentParts` reads
  `(session_key, span, position)`, so the content view pays for the parts it renders.

The broad reads this replaced — `Records`, `GetRecord`, `ContentParts`, `GetSessionAggregate`,
`ListSessionAggregates`, `SessionTurnSummaries` — are retired from the interface and from all four
implementers. `StoreInterfaceShapeTests.TheReaderInterfaceCarriesNoBroadReads` fails if one comes
back.

### The read-model register

| Endpoint(s) | Read model (scoping key) | Content text |
|---|---|---|
| `GET /api/kyber/sessions` (and the `/session` alias) | `SessionHeaderPage(harness?, search?, page, limit)` — projection header columns only, with root resolution, the harness filter, the `q` substring match and `LIMIT/OFFSET` in SQL plus a `COUNT(*)` total — then `SessionChildPreview(pageKeys, 25)` (one window-function statement for the page's first-25 subagent rows plus each root's child total) and the keyed `SessionListFigures(keys)` for the page's figures only. `limit` defaults to 100 roots (clamp 1..100); roots carry their first 25 subagents and a `subagentTotal` | No |
| `GET /api/kyber/session/{id}` | **Retired** — answers 404. One route per section below replaced the monolithic payload; the report moved to `SessionReportFigures` and the run page to `SessionTurnFigures` ([ADR 0092](../adr/0092-dashboard-views-load-by-section-and-page.md)) | — |
| `GET /api/kyber/session/{id}/summary` | `SessionSummaryFigures(sessionKey)` — the widened summary the header strip, banners and overview strip render: `span_count`, `request_count`, cost blocks by basis and model, reconciliation totals, `problems_count`, tool counts (`offered`, `invoked`, `unused`), `skills_count` (plus `summary.skills_invoked` when skills were invoked, and `summary.skills_listed` — the distinct listed names in listing order, absent when the session stored no listing), aux-call fields and schema waste fields | No |
| `GET /api/kyber/session/{id}/charts` | `SessionTurnFigures(sessionKey)` plus the stored context projection — returns whole-session `turns` for the spend curve alongside `context`, where `context.turns` is paged (`25`/`50`/`100`, default `25`) and sorted (`desc`/`asc`, default `desc`) on the server (`total`, `page`, `limit`, `offset`, `order` emitted at top level on both measurable and unmeasurable responses; 1-based `index = turn.Position + 1` preserved) while whole-session context aggregates (`first`, `last`, `flaggedTurns`, `residualTotal`, `measuredInputTotal`, `maxBucketTokens`, `observedBuckets`, `observedServers`, `missingBuckets`, `residualReasons`, and tokenizer labels) are computed over unpaged `ctx.Turns` before slicing ([ADR 0092](../adr/0092-dashboard-views-load-by-section-and-page.md)) | No |
| `GET /api/kyber/session/{id}/tools` | `SessionToolFigures(sessionKey)` — ranked rows (never-invoked included) sorted server-side (`TotalSchemaCost` then `Invocations` `DESC`/`ASC`, tiebreak `name ASC`) and paged (`25`/`50`/`100`, default `25`, `order` `desc`/`asc`), plus the page-independent `aggregate` priced over every row before paging (`measurable`/`reason`, `maxCost`, `residentCostTotal`, `invocationCount`, `unusedCount`, `unusedRange`, `byServer`, `definitionsSpanId`) | No |
| `GET /api/kyber/session/{id}/servers` | `SessionToolFigures(sessionKey)` — the same read's server rollups, sorted (`UnusedCost`, `total_schema_cost`, `invocations` `DESC`/`ASC`, tiebreak `server ASC`) and paged (`25`/`50`/`100`, default `25`) | No |
| `GET /api/kyber/session/{id}/skills` | `SessionSkillFigures(sessionKey)` and `SessionSkillListings(sessionKey)` — skill rows sorted (`invocations` `DESC`/`ASC`, tiebreak `name ASC`) and paged (`25`/`50`/`100`, default `25`) with the session total, plus the whole-list `listed_count` and `listed_uninvoked_count` computed over the unpaged list (both absent when the session stored no listing) | No |
| `GET /api/kyber/session/{id}/kw-skills` | `SessionKwSkillLoads(sessionKey, page, limit, order)` — the session's candidate `load_skill` tool calls, read from `tool_call`, its MCP split, the first 1,024 characters of its reply and its record's start time (`started_at_utc, tc.rowid` `DESC`/`ASC`, default `desc`); paging (`25`/`50`/`100`, default `25`) is applied over the recognized loads. The call's input is never joined ([KW skill loads](#kw-skill-loads)) | No — only a reply's first 1,024 characters |
| `GET /api/kyber/session/{id}/requests` | `SessionRequestFigures(sessionKey, page, limit, order)` plus `RequestPromptPreviews(sessionKey, requestSpanIds)` — the page's request rows (`position` `DESC`/`ASC`, default `desc`, `limit` `25`/`50`/`100`), with prompt previews for the page's spans only | **Yes — the page's prompt previews only, fetched because the rows on screen show them** |
| `GET /api/kyber/session/{id}/reconciliation` | `SessionReconciliationFigures(sessionKey, page, limit, order)` — reconciliation rows sorted by `position` (`DESC`/`ASC`, default `desc`) and paged (`25`/`50`/`100`, default `25`) | No |
| `GET /api/kyber/session/{id}/problems` | `SessionProblems(sessionKey, page, limit, order)` — problem rows joining `ingest_problem_timestamp` (non-null timestamps first ordered `DESC`/`ASC`, then null timestamps, tiebreak `problem_id DESC`/`ASC`) and paged (`25`/`50`/`100`, default `25`) | No |
| `GET /api/kyber/session/{id}/subagents` | `SessionChildHeaderPage(parentId, page, limit)` plus the keyed `SessionListFigures(keys)` — one root's subagent rows, 25 per page | No |
| `GET /api/kyber/session/{id}/turn/{index}` | `TurnFigures(sessionKey, turnIndex)` plus the stored context turn — one turn's spans, tool calls, token and cost facts with that turn's `context` buckets | No |
| `GET /api/kyber/timeline` | `SessionRecordsContentFree(sessionKey)` — linked records with token counts, models, timestamps, signals, tool-call metadata and tool definitions, and no content part, tool input text or tool result text. The global timeline is unchanged; the session view reads its own paged level route above | No |
| `GET /api/kyber/session/{id}/timeline` | `SessionTimelineRecords(sessionKey)` — the record-header columns the timeline tree's nodes read (span, parent, harness, timestamp, duration, kind, op, name, status, cost, model, declared and reported window), hydrated into the `BuildTimeline` tree once per page with each level sorted by `StartMs DESC/ASC, SpanId ASC` and paged (`25`/`50`/`100`, default `25`); the per-request cost is the session's metadata tree, never its content | No |
| `GET /api/kyber/span/{id}/attributes` | `RecordContentFree(spanId)` — one record's metadata — plus `SpanPromptText(spanId)`: the one span's consent-allowed captured prompt, so the inspector the viewer opened shows what the stall fix lost. A record with no token rows returns `tokens: null`. | **Yes — one span's prompt, only for the inspector the viewer opened** |
| `GET /api/kyber/session/{id}/turn/{index}/content`, `GET /api/kyber/session/{id}/content` | `TurnContentParts(sessionKey, turnIndex?, spanId?, part?, budget, full)` — parts by `(session_key, span, position)`, honouring the response budget and the `full` flag; the turn route adds `TurnContentPartCount(sessionKey, turnIndex?, spanId?, part?)`, a content-free `COUNT(*)` that decides its `truncated` flag, and `SessionTurnSkillFigure(sessionKey, turnIndex)` for the turn's `skills` entry. When the session route is asked for one `span`, it also reads `ToolCalls(spanId, sessionKey)` and appends that call's stored input and result text as `tool_call_input` and `tool_result_content` entries after the capture's parts, skipping the result when a captured `tool_result_content` part already answered it; `part=tool_call_input` or `part=tool_result_content` serves that stored text, and a turn index that resolved to a span appends none | **Yes — the one request-path content read, scoped to that turn or request, plus that span's stored tool text** |
| `GET /api/kyber/session/{sessionKey}/stored-fields` | `StoredFieldsInventory(sessionKey)` — catalog-driven inventory of the named session's stored columns, row counts and missing parent keys. No row values, no content read | No |
| `GET /api/kyber/session/{sessionKey}/stored-fields/{table}` | `StoredFieldsRows(sessionKey, table, page, limit)` — that catalog table's rows, limited in SQL to one page of 25; `table` outside the inventory answers 404 | **Yes — one table's page, only when the viewer opens it** |
| `GET /api/kyber/coverage` | `SourceRecordCounts()` and `Sources()` — every source count is answered in the store rather than by materializing records — plus the projection store's harness rollups and the operational store's refresh runs, ingest log, checkpoints, quarantine rows and settings | No |
| `GET /api/kyber/harnesses`, `/harness/{id}` | `Sessions()` for the per-harness session counts, plus the projection store's harness rollups, runs and findings and the operational store's checkpoints | No |
| `GET /api/kyber/report` | `Sessions(harnessId?)` for the session count, one keyed `SessionReportFigures(keys)` read for every session in the report's scope and window, and `SessionTurnFigures` once for the latest session's turns, plus the projection store's findings and harness rollups; no per-session read loop | No |
| `GET /api/kyber/analytics/*` | `Sessions(harnessId?)` for the grouped, search and outcome answers, `CountRecords()` and `Harnesses()` for `status` and `catalog`, `SessionSummaryFigures` for `inspect`, and the projection store's findings and harness comparison; the list, section and turn figures are not read | No |
| `/api/kyber/runs`, `/run/{id}` | `SessionListFigures` for the per-session figures those views price, `SessionTurnFigures` for a run's turn list, plus the projection store's runs, executions, findings and scorecard | No |
| `/api/kyber/findings`, `/finding/{id}`, `/meta` | `Sessions()` for the `/findings` harness filter and the `/meta` session count, `CountRecords()` on `/meta`, and the projection store's findings | No |
| `/api/kyber/compare*`, `/problems`, `/quarantine*`, `/jobs`, `/settings`, `/version`, `/capture`, `/predictions`, `/calibration`, `/review*`, `/api/events` | The projection store, the operational store or the model pricing repository only — no relational-reader read. `/model-catalog` reads `IModelWindowService` alone. `/api/events` reads no store: it forwards the collector's store-changed event | No |

**How the boundary is held.** `AnalyticsReadPathTests.EveryOtherPathLeavesContentUnread` sweeps
29 request paths over an instrumented fake and fails on the first materialized content byte — a path
test measured 1,048,607 bytes before the list, detail and summary reads were shaped, and zero
after. The sweep also pins the two sanctioned scoped content reads to the paths that display
them: `SpanPromptText` only on the span-attributes path and `RequestPromptPreviews` only on the
requests path. `AnalyticsReadPathTests.TurnContentReadsOnlyTheRequestedTurnsParts` pins the scoped read's
budget, `full` flag and coordinate scoping; the `StoredFieldsRows*` tests pin the rows route to one
SQL-limited page of the named table scoped to the session, with 404 for a table outside the
catalog. Every section route carries the same pin in `SessionSectionEndpointsTests`
(`The<Section>Section...` — zero content bytes and a read log naming only its own reads).
The checkable rules that keep a new read in this shape are
`KW-STD-SQL-001..003` and `KW-STD-TEST-001..002` in the
[SQLite standard](../standards/sqlite/sqlite.standards.md) and the
[test standard](../standards/test/test.standards.md); the register above is their worked example.

### The maintenance-read boundary

Whole-store reads exist, are off the request path, and are named so they cannot be mistaken for a
page read:

- `AllSessionRecordsForMaintenance()` — every stored record and child row in one query. No production
  code calls it any more; the store parity tests still use it. The projector stopped using it because,
  on a real store with every Claude Code transcript imported, the query's output passed the 2^31
  characters a .NET string can hold, and every maintenance pass failed.
- `SessionRecordsForRebuild(sessionKey)` — full records, content included, for the one session a
  projection pass rebuilds (token counting, timeline, findings and previews need the part text).
  Every pass, maintenance included, reads each session this way when it builds it, so only one
  session's records are in memory at a time.
- `SessionAttributions()` — distinct `(session key, harness)` pairs with record counts from one
  grouped query over `record` joined to `record_session_link`. It feeds the pass's identities,
  skip decisions and per-session record budgets without materializing a record. Its ordering
  (session key, then harness) is load-bearing: attribution-driven id claiming must assign the
  same session ids as sorted-key record iteration, or every stored projection's id churns.

`ArchitectureBoundaryTests.RequestPathsCannotReachMaintenanceReads` scans `dash/server` and fails,
naming the file, when anything outside the contract, the SQLite adapter, `CanonSessionProjectorEngine.cs`,
the CLI `Program.cs` and `DoctorService.cs` names the maintenance read. `Sessions`, `Sources`,
`CountRecords` and `SessionModelUsages` stay because each is already
purpose-named, cheap and scoped; the child-table query members (`TokenCounts`, `ReportedTotals`,
`ReportedCosts`, `SkillsInvoked`, `ToolCalls`, `ToolDefinitions`, `AgentInvocations`,
`RecordSignals`) stay where a named maintenance consumer remains.

### Read-path deferral and single-flight

`CanonSessionProjectorEngine` has two entries, and which one a caller uses is the whole contract:

```mermaid
flowchart LR
    DASH["dashboard GET<br/>KyberBridgeEngine.EnsureProjected"] --> READS["ProjectIncrementalForReads()"]
    READS --> ATTRIB["SessionAttributions()<br/>identities, skips, budgets"]
    ATTRIB --> SMALL["dirty session under the record budget<br/>SessionRecordsForRebuild(key)"]
    ATTRIB --> BIG["dirty session over the budget<br/>(default 2,000 records)"]
    BIG --> DEFER["deferred: left dirty,<br/>reported in deferredSessions"]
    JOBS["maintenance tick, kyber build,<br/>refresh, clean"] --> FULL["ProjectIncremental()<br/>never defers"]
    FULL --> ALL["SessionRecordsForRebuild(key)<br/>one session at a time"]
    DEFER --> JOBS
```

- `ProjectIncremental()` is the maintenance entry: the scheduler's tick, CLI `kyber build`, refresh
  and clean. It never defers.
- `ProjectIncrementalForReads()` is the request path. It defers a dirty session whose record count
  exceeds the budget (default 2,000, constructor-injectable), writes the key back as still dirty so
  the next pass retries it, and reports it. It never stamps the detector version, and a key it left
  dirty keeps `IsProjectionCurrent` false, so the next maintenance pass rebuilds it. The bounded GET latency is a property of the deferral,
  not of the store being small.
- A single-flight guard inside the projector pass entry makes a concurrent caller return a skipped
  report and serve the current projections instead of stacking a second pass; waiting would make
  the second GET as slow as the first, and the polling UI already tolerates slightly stale
  projections.
- `KyberBridgeEngine.BuildProjectionHealth` reports `deferredSessions` from the dirty state while
  `status` stays `"ok"`: deferral is expected behaviour, not a fault. The list also holds sessions that
  [could not be derived](#a-derivation-error-skips-one-session), which are listed under Problems. The same object already
  reports `failedSessions` and `lastError`, and it is the `projection` block of
  `GET /api/kyber/coverage`.

What an operator sees when a session is deferred — and what each section shows while its
page loads — is in the [runbook](runbook.md#11-slow-dashboard-responses-on-a-large-store).

### Sanctioned exceptions

Three reads stay heavier than the page they serve, each named so a reader does not mistake it for
a defect:

- **The section-scoped content reads** answer only the screen that shows them: the request
  prompt previews of the shown requests page (`RequestPromptPreviews`, through the `/requests`
  route), the one consent-allowed prompt of the inspected span (`SpanPromptText`, through the
  span-attributes route), and the rows of the one stored table the viewer opened
  (`StoredFieldsRows`, through the per-table route, one SQL-limited page of 25). Scoping them to
  the displayed page is the contract; pre-reading them would change what they cost.
- **The maintenance reads above** are whole-store or whole-session by definition and are reachable
  only from the paths `RequestPathsCannotReachMaintenanceReads` allows.
- **The projection rebuild** reads content for the dirty sessions it rebuilds, because token
  counting, timeline derivation and findings consume the part text.

Nothing else on a request path may read a content-text column. A new page adds a read model to the
register above; it does not widen an existing one.

## Normalization layer


```mermaid
flowchart LR
    RAW["raw span"] --> SCORE["per-adapter fingerprint score"]
    SCORE --> VOTE["vote per (source, trace) group"]
    VOTE -->|"confidence above threshold"| CLAIM["adapter claims"]
    VOTE -->|"below threshold"| INHERIT["source inheritance<br/>from a confident group"]
    INHERIT -->|"resolved"| CLAIM
    INHERIT -->|"unresolved"| QUAR["quarantine — observed namespaces only"]
    CLAIM --> NORM["normalize — convert token convention"]
    NORM --> VAL["CanonValidation.ValidateTokens — disjoint classes"]
    VAL -->|"pass"| STORE["RecordWriter"]
    VAL -->|"fail"| PROB["problem record"]
```

Every `IHarnessAdapter` (`dash/server/KyberDash.Domain/CanonAdapters.cs`) implements the same interface:
`Name`, `Namespaces`, `Detect`, `Normalize`, and `Validate`. The normalization seam converts each
harness's inclusive or exclusive token counts cleanly into canonical disjoint fields and declares what
the harness does not export, turning missing telemetry into a stated limitation rather than a zero (R7.6, R8.5, R10.2).

Attribution is a two-pass vote in `AdapterRegistry`: a fingerprint vote per `(source, trace)` group,
then source inheritance for still-undecided spans belonging to a source already confidently mapped
(R6.2). `harness` is voted, never read from the telemetry source name — the source carries
per-instance suffixes, does not track content, and is not stable across reconfiguration
(the rationale is in [KyberDash measurable rationale](../reference/kyberdash-rationale.md)). Records no adapter claims with sufficient confidence are
**quarantined** with their observed attribute namespaces and never guessed at (R6.1).

- **Antigravity OTLP attribution (issue #195):** `AntigravityAdapter` (`CanonAdapters.cs`) claims OTLP spans asserting `gen_ai.agent.name === 'antigravity'`, mapping them to canonical harness `antigravity`. When that fingerprint is present, `GeminiAdapter` yields to Antigravity so valid Antigravity telemetry is never quarantined under Gemini's dev-harness exclusion. The file-side `kyberdash kyber antigravity-statusline` recorder appends to `antigravity-statusline.jsonl` and attributes to harness `antigravity-cli`; it is distinct from OTLP `antigravity`. Spans are not attributed to Antigravity merely because the source is named `agy`.
- **Copilot Chat attribution (issue #192):** `copilot_chat/gen_ai` spans are claimed and attributed to harness `copilot` rather than falling through to `excluded_harness` quarantine.

### The status rule at the normalization seam

A record's outcome, once the adapter has determined one, is **never downgraded** by the later
timing step. Ingest timing (`CanonIngestPipeline.IngestBatch` in `dash/server/KyberDash.Application/CanonIngestPipeline.cs`)
applies receiver timestamps while preserving adapter-assigned error status (such as `droid`
spans carrying `error.type`) rather than overwriting `'error'` with the exporter status code.
Every other adapter emits default status `'unspecified'` unless an error attribute applies, so its
stored status preserves the exporter's status code.

### Provider call extraction contracts

Provider readers and synthesizers (`CanonSynth` and `TranscriptReaderRepository`) produce `ParsedProviderCall`
turns with finite numeric validation, substantive markdown/text retention on zero-token turns, and
transcript-paired activity:

- **Antigravity.** Tool calls and `SKILL.md` reads come from conversation transcript steps paired by `last_step_index` (`agy-step:<lsi>`). See the [telemetry inventory](telemetry-inventory.md#antigravity-transcript-pairing).
- **Copilot CLI.** The reader yields one turn per journal `assistant.message`, keyed by `messageId`, with the latest `system.message` attached. See [Copilot CLI journal](telemetry-inventory.md#copilot-cli-journal-and-system-prompt).

Declared limits that a reader can measure on some records only are lifted per record, as described
in [per-record lift](#per-record-lift-child-records-and-non-resident-parts).

## Canonical model

The canonical record, `TokenUsage`, `CostBlock`, `Measurability`, `Problem` and the canonical
content keys are defined on `CanonicalRecord` in `dash/server/KyberDash.Domain/CanonModels.cs`. Field names follow the Python
pipeline's contract so the parity gate can compare like with like.

### `TokenUsage` and the disjoint-class invariant

| Field | Meaning |
|---|---|
| `freshInput` | Input neither read from nor written to cache |
| `cacheRead` | Input served from cache |
| `cacheCreation` | Input written to cache |
| `output` | Generated tokens |
| `reasoning` | A subset of `output`, never an addition to it |
| `reportedInput`, `reportedOutput` | What the harness itself claimed |

The invariant is `freshInput + cacheRead + cacheCreation === reportedInput`, checked by
`validateTokens` on **every** record, orphans included (R4.3). Storing the classes disjointly
is what makes the invariant checkable at all; a model that stored "input" as one number could
not detect the pi/Copilot convention inversion of R4.2 — the same `gen_ai.usage.input_tokens`
attribute key with opposite meanings across harnesses. Adapters convert each harness's
convention on the way in. When inclusive subtraction is impossible — cache exceeds the
input that supposedly contains it — the counters are exclusive-shaped and convert that
way rather than being stored as negative fresh or clamped to zero. File-side exclusive
reasoning (Antigravity-cli thinking counted separately from response) is folded into
`output` so the subset invariant holds; Copilot rows that carry reasoning with output
absent stay unfolded so that absence stays visible. Copilot shutdown rollups carry output 0
by design (excluded to prevent double-counting per-turn calls) while reasoning rides alongside;
these rows declare `output` as `not_measurable` on `measurability`, allowing `validateTokens`
to surface measured reasoning without manufacturing output or failing the subset invariant
(issue #241). A decomposition that is still negative, or that does not reconcile to the reported
total, rejects the record and writes a problem rather than storing it (R4.4).
A class the source omitted has no `record_token_count` row; a reported zero is a stored zero
([Unreported token counters stay unreported](#unreported-token-counters-stay-unreported)).

### `CostBlock` and cost basis

A cost figure travels with its `basis` — a published table, or the harness's own arithmetic —
and figures of different bases are never blended into one total without saying so (R5.1). A
harness-reported figure is carried verbatim in preference to a derived one (R5.2). `status`
separates `no_rate` from `not_billed` from `out_of_scope` (R5.4, R5.5), and tier resolution
selects context tiers by measured input size (R5.6). The scoping failure this prevents — a
table pricing a harness it does not name — is in the [rationale](../reference/kyberdash-rationale.md).

**Repricing at projection time.** Ingest freezes a turn's cost as it arrived, often
`{unknown, no_rate}`. `buildSessions` reprices every turn record whose block is not
`basis:'harness'` and writes changed `cost_json` back in the same pass, so the session list, the
cost tile and the report path (`costContributionsForSessions`) share one answer. The pricing
architecture required no schema bump (leaving the store schema version unchanged at introduction);
existing stores and later `priceOverrides` / `modelAliases` changes take effect on the next projection.

The write-back is the one exception to "every derived table is a cache over `records`". Each
session's changed blocks go through `IProjectionStore` replacements in **one transaction** (`BEGIN`/`COMMIT`,
rolled back whole on failure; an empty list is a no-op), so a failing session cannot leave a
half-repriced one. `records.cost_json` is the derived, re-derivable cost cache: the report path
reads it, the next projection reprices it, and a re-ingest overwrite self-heals on that next
projection. Reprojecting a correct store writes nothing, and `harness` blocks are never touched.
`CanonPricing.IsCopilotHarness` (`dash/server/KyberDash.Domain/CanonPricing.cs`) is the single Copilot-family predicate used to route a turn
to the credits table.

**Published-path rules.**

- An absent model is `{published, no_rate}` from `pricePublishedTurn`, not `unknown`: mixing
  `unknown` with `published` turns makes `sumCosts` refuse the total (`COST_BASIS_MISMATCH`).
- Cache writes: an absent cache-write rate is billed at the input rate. `gpt-6-luna` has no
  published cache-write rate, so cache creation is billed as input on both the LiteLLM path and the
  Copilot credits table (base $0.10, long-context $0.20 per 1M).
  `claude-sonnet-5-5` keeps its explicit $2.50/M.
- `gpt-6-luna` long-context tier: one shared `GPT_6_LUNA_PROMPT_TOKEN_THRESHOLD` (272,000,
  `pricing/models.ts`). Both paths choose the tier by measured input (fresh + cacheRead +
  cacheCreation); 272,000 stays on the base tier and 272,001 is long.
- The Copilot reader sets `costHarnessReported` only when `cost_usd` is a finite number. Copilot
  without the marker defaults to `published`, so a parser that forgets the flag is repriced from the
  credits table instead of keeping a LiteLLM-derived figure at API list rates.
- `claude-sonnet-5-5` and `gpt-6-luna` also live in the embedded pricing snapshots
  (`KyberDash.Data.Pricing.litellm-snapshot.json` at `dash/server/KyberDash.Data/Pricing/litellm-snapshot.json` and
  `KyberDash.Data.Pricing.pricing-fallback.json` at `dash/server/KyberDash.Data/Pricing/pricing-fallback.json`),
  which `CanonPricing` loads at runtime into `kyberdash` single-file builds with no runtime
  network fetch. See the [runbook](runbook.md#build-workflow). The fallback
  file (`pricing-fallback.json`) shrank from
  ~205 to 52 keys after the 2026-10-01 primary refresh absorbed most former fallback rows; it
  remains a last-resort backstop, not a broad catalog.

| Harness (normalized) | Priced from | Notes |
|---|---|---|
| `claude-code` (`claude-cli`, `claude-desktop`), `codex` (`codex-*`) | The embedded published table: `KyberDash.Data.Pricing.litellm-snapshot.json` plus `KyberDash.Data.Pricing.pricing-fallback.json`, through `CanonPricing.PricePublishedTurn` (`dash/server/KyberDash.Domain/CanonPricing.cs`) | Cache-aware. `claude-sonnet-5-5` and `gpt-6-luna` (with its >272K tier) are included with cited sources. `priceOverrides`, `modelAliases` and `flatRateModels` act on this path. |
| `copilot` (`copilot-*`) | The Copilot credits table (`CanonPricing.PriceCopilotTurn` in `dash/server/KyberDash.Domain/CanonPricing.cs`; 1 credit = $0.01; GitHub models-and-pricing) | Per-class rates (input, cached input, cache write, output) and input-size tiers. Where the table says cache write is "Not applicable" (`gpt-6-luna`), the input rate is used. A model the table omits is `{published, no_rate}`; overrides and aliases do not reach this path. |
| Any harness outside the two above | Unchanged: the upstream parser's figure | Additive scope; a harness the LiteLLM table does not name is `out_of_scope` for it (R5.3). |

A genuine harness-reported figure is never repriced (R5.2). For Copilot, only the genuine
reader's `cost_usd` (marked `costHarnessReported` in `synth/readers/copilot.ts`) is `harness`;
figures the Copilot parser derives through LiteLLM are `published` and are repriced from the
credits table. `costBlockFor` returns `{published, no_rate}` for a zero or non-finite figure from
a published-rate source (`costIsCalculated === true`, which marks a cost calculated from published rates, not an estimate), and `unknown` only where no pricing was
attempted.

**Devin rate (issue #197).** `devin.acuUsdRate` in `~/.kyberdash/config.json` prices Devin ACU
usage; it does not gate discovery or parsing. A missing, non-positive, or non-finite rate
(including a JSON literal such as `1e400` that parses as `Infinity`) still emits sessions and
token fields. `costUSD` is then `0` with `costIsCalculated: true` — unknown, never a measured
zero — and doctor appends `costs unpriced — set devin.acuUsdRate in ~/.kyberdash/config.json`
rather than reporting `sessions.db` as holding no sessions. Set a finite positive rate to
price; do not invent one.

**Session totals.** `buildSessionRow` sums only turn records; a non-turn span makes no cost
claim. A session with some unpriced published turns totals `partial` with the priced share. A
genuine mix of `harness` and `published` turns records `COST_BASIS_MISMATCH` in the payload's
`problems` (where the cost tile reads it) instead of silently becoming `no_rate`.

**Display.** `KyberBridgeEngine.GetSessions` maps the canonical `CostBlock` (basis, status, value,
currency) onto each row as `cost`; `cost_usd` is the block's value only when `status` is `priced`
and the currency is USD. `AgentSessionRow` renders the cost tile's formatter text ("partially
priced", "no published rate", "not billed", "out of scope", or the formatted figure); `—` appears
only when the server sent no cost. The Sessions list has one column header row (Session, Title,
Harness, Turns, Cost, Started) above the rows, shown only when at least one row is listed; its
cells share the width classes of the row cells beneath them (`SESSION_LIST_COLUMNS`). The header
and every row end in the same fixed-width trailing slot (`SESSION_LIST_TRAILING`), so columns align
on every row; a subagent row holds its parent link there and other rows leave it empty. A word-status cost cell's hover text
reads `Cost basis: <basis> — <explanation>`, where the explanation is the plain-language sentence
(`STATUS_EXPLANATIONS`) the cost tile shows for the same status; "out of scope" explains itself
as "No KyberDash price table covers this harness, so its cost is not estimated."

**Rate metadata.** `getMeta().rates` keeps its flat Copilot-credits fields and adds `tables`
(`published` and `copilot_credits`), each with `source`, `retrieved` and `applies_to`.

**Measured session payload and scorecard contracts (issues #183, #185, #187).**
- *Cache metric derivation:* `buildSessionRow` is the single writer for `cache_hit_ratio` and `cache_creation_coverage`. `cache_hit_ratio` is computed as `totals.cacheRead / summaryTotalInput`, where `summaryTotalInput` is the measured total (`fresh + cache_read + cache_creation`); payload `total_input` already includes the cache components, so no additional adding is performed. `cache_creation_coverage` is the count of turns with `cache_creation > 0`. When total input is unmeasurable, both fields are omitted or marked unavailable rather than emitted as misleading zeros.
- *Measured residual and reported_input:* Context composition charts and heatmaps compute residual context as `reported_input - sum(bucketed_tokens)`. The engine emits `reported_input` on serialized context turns (`KyberContextTurn`) to convey the measured input basis. A fully bucketed turn has a measured residual of 0.0%; not-measurable treatment applies only when no measured input basis exists.
- *Run turns and scorecard:* `KyberBridgeEngine.ExtractRunTurns` serves per-turn rows (`RunTurnRow` with measured model, tokens, pressure, `cacheHitRatio`, timestamp, and per-turn `costUsd`) from `SessionTurnFigures` per execution, and `CanonRollupsEngine.BuildScorecard` derives the run-scoped scorecard by aggregating the run's sessions through the shared harness rollup and dimension calculation machinery.

### Skills view contract

The Sessions page shows which skills a session, and each of its turns, had access to (listed)
and which were actually invoked. Listed and invoked are joined per skill, the way offered and
invoked tools are. In C#, `CanonSynth` stamps `kyber.skills.listed` (`SkillsListedKey`) and
`kyber.skills.invoked` (`SkillsInvokedKey`), `CanonFindings` detects inactive skill references
(`DetectInactiveSkillReference`), and `CanonSessionProjectorEngine` (`dash/server/KyberDash.Application/CanonSessionProjectorEngine.cs`) projects the skills view into the stored session projection. All of this lives in
`dash/server/`; the web renders the served values only ([ADR 0033](../adr/0033-kyberdash-surfaces-are-display-layers.md)),
and no value is counted in the browser.

Skills share the `instruction_context` content bucket. `CANONICAL_CONTENT_KEYS` is unchanged, and skill identity comes from raw attributes and part text, not from bucket membership.

There is no `canon.db` schema change. The session payload is a JSON blob that is rebuilt on
projection, so a session row stored before this change has no `skills` key and renders
"not yet projected" until it is rebuilt ([runbook §2g](runbook.md#2g-skills-view-rebuild-and-capture-fixtures)).

In the C# engine, `CanonIngestPipeline.ToCollectedRecord` (`dash/server/KyberDash.Application/CanonIngestPipeline.cs`) and `OtlpLogMapper.ToCollectedRecord` (`dash/server/KyberDash.Data/Harnesses/Otlp/OtlpLogMapper.cs`) populate `SkillsInvoked` from `gen_ai.skill.name`, `skill.name`, `skill_name`, `kyber.skills.invoked`, and `Skill`/`skill` tool call arguments. The Claude Code transcript mapper (`ClaudeTranscriptMapper`) fills `SkillsInvoked` on the turn record from each `Skill` tool call's `input.skill` and from each user slash command (`<command-name>/name</command-name>`) that names a skill the transcript listed, and `SkillsListed` from each `skill_listing` attachment (its `names` array, or the `- name: description` lines of its `content` on older transcripts), stored as names only in `record_skill_listing` (schema 30); the listing's descriptions are not stored. A turn carries the listing that arrived before its model call. `KyberBridgeEngine.BuildSkillsPayload` projects `{ measurable: true, rows }`: one row per invoked skill in invocation order, then one per listed skill never invoked, in listing order. When the session has a stored listing, each row's `listed` is a boolean and `turns_listed` names the projected turns that carried it; without one, `listed` is `{ availability: 'not_measurable', reason }`. When neither side is recorded, the whole block is `{ availability: 'not_measurable', reason }`. The listing's `description` and `derived_tokens` are not served by the C# route.

**Measurability.** Listing and invocation are measured separately, and an unmeasured side is
never reported as zero. It is declared in one of two ways: a key is absent (the summary's
`skills_invoked` array), or it carries `{availability: 'not_measurable', reason}` (the whole
`skills` view, and each row's `listed`). `[]` is a measured none. Per-harness sources are in the [telemetry inventory](telemetry-inventory.md#skill-availability-by-harness).

**Skills section** (`GET /api/kyber/session/:id/skills`, additive). The route serves one page of
the session's skill rows with the page envelope (`{ rows, total, page, limit, offset, order }`),
retaining that envelope (with `rows: []`, `total: 0`) alongside the whole-block
`{availability: 'not_measurable', reason}` verdict when the harness measured neither side. The
summary carries `skills_count` (always served), `summary.skills_invoked` (emitted when
`distinctSkills.Count > 0`), and `summary.skills_listed` — the distinct listed names in listing
order, emitted when the session stored a listing and absent otherwise. The skills page carries the
whole-list `listed_count` and `listed_uninvoked_count`, computed over the unpaged list before the
route pages its rows, so a page smaller than the list serves the same figures; both are absent when
the session stored no listing. Because `parseSessionSummarySection` preserves `raw.summary` and
`parseSessionSkillsPage` keeps the two served counts, `summary.skills_listed` populates the
**Skills listed** tile, `summary.skills_invoked` the **Skills invoked** tile, and
`listed_uninvoked_count` / `listed_count` the headline ("N of M listed skills had no observed
invocation"). An absent count still reads `"not measurable"`: the browser never counts rows to
manufacture one.

- Top-level `rows` (`measurable: true`) is built by `KyberBridgeEngine.BuildSkillsPayload` (invoked
  skills in invocation order, then listed-never-invoked skills in listing order) and then sorted
  (`invocations` `DESC` by default, or `ASC`, tiebreak `name` ascending) and paged (`page`, `limit`,
  `offset`, `total`, `order`) by `KyberBridgeEngine.GetSessionSkills`. Each row emitted by
  `KyberBridgeEngine.BuildSkillsPayload` is `{ name, listed, invocations, turns_listed }`:
    - `listed` is a boolean when the session recorded at least one `record_skill_listing` row
      (`true` when the listing named the skill on at least one turn, `false` for a skill that was
      only invoked), or a `NotMeasurableBlock` (`{ availability: 'not_measurable', reason }`) when
      the session has no stored listing.
    - `invocations` is always an integer (`skillCounts.GetValueOrDefault(skillName)`, with `0`
      representing a listed skill with no observed invocation). Object-valued `invocations` and
      `invocationsCoverage` from the retired monolithic payload are not emitted by the C# route.
    - `turns_listed` holds 0-based turn indices (`[]` when the skill was listed on no turn).
    - `description` and `derived_tokens` from the retired monolithic payload are not emitted by
      `KyberBridgeEngine.BuildSkillsPayload` (the listing's descriptions are not stored or served
      by the C# route; the web type keeps them optional only for compatibility).
- When neither invocations nor listed skills were recorded for the session,
  `KyberBridgeEngine.BuildSkillsPayload` returns `NotMeasurableBlock`
  (`{ availability: 'not_measurable', reason }`), and `KyberBridgeEngine.GetSessionSkills` attaches
  the empty page envelope (`{ rows: [], total: 0, page, limit, offset, order }`) alongside that
  top-level `NotMeasurableBlock` instead of a nested `measurability.skills` property (retired).

**Turn content** (`GET /api/kyber/session/:id/turn/:index/content`). The restored C# route serves
the byte-budgeted parts plus a `skills` entry from the turn-scoped `SessionTurnSkillFigure` read:
`skills: { listed: [{ name }], invoked: [name] }`, where either side, or the whole entry, can be
`{ availability: 'not_measurable', reason }`, and `[]` is a measured none on this turn. Blank and
repeated names are dropped, as in the skills section. The route loads the content parts of one turn
only, but the skill figure is computed from session-level reads: the session's content-free records,
its turns, and its skill listings and invocations. One listing on an unprojected record therefore
affects every turn of the session. The per-turn rules:

- A turn's `listed` is the listing that arrived on that turn's own record — it is not carried
  forward to later turns, and the UI must not imply "skills available". The store keeps a listing
  only on the turn it precedes.
- The whole entry is not measurable when the session stored no listing and no invocation, or when
  the turn's skill read failed; a failed read leaves the rest of the turn served (`D6`).
- `listed` is not measurable when the session stored no listing, or when some listing sits on a
  record that is not one of the session's projected turns.
- `invoked` is not measurable when some invocation sits on a record that is not a projected turn
  that is either a model call (which the projection may have merged away) or names a skill no
  projected turn carries. An off-turn invocation that merely repeats a projected turn's skill is a
  second sighting and does not block — blocking on every such record would blank `invoked` for
  most Claude sessions, whose transcripts repeat skill names on non-turn telemetry records. A
  session with listings but no invocations answers `invoked: []`.
- One known limit remains. When a telemetry twin replaces a transcript turn that carried skills,
  the served turn is the telemetry record, so its per-turn entry reads not measurable for every
  turn in that session even though the summary still lists the stored names. Fixing it means
  storing which turn replaced which record, a projection change outside this work
  ([follow-up](../todo/kyberdash-skills-view-follow-ups.md)).

The turn page renders this entry through `TurnSkillsPanel`: the names, a plain "none on this turn"
for a measured-empty side, the served reason for a not-measurable side, and nothing when the route
served no entry. `SessionTurnSkillFigure(sessionKey, turnIndex)` reads one turn's own listed and
invoked names and the session-level facts the rules above judge — whether a listing sits on an
unprojected record, the off-turn invocations with each owning record's op, and the distinct names
the projected turns invoked.

**Known limits.**

- A listing read from a Claude request body (`system`-role message) is used only when the record has no
  transcript listing, and never from a body cut at the sender's size limit, which does not parse. Records
  enriched before the role field existed carry no role and show no body listing until re-enriched.
- Claude skill listing descriptions are not stored in `record_skill_listing` or served by
  `KyberBridgeEngine.BuildSkillsPayload` and no raw attributes are kept. Copilot
  descriptions are read from the stored system-prompt parts, so they are absent when that text is, for
  example after the deletion of old text ([ADR 0018](../adr/0018-kyberdash-content-retention-purge.md)).
- Antigravity descriptions are read from each skill's `SKILL.md` when the session payload is built.
  The cache is keyed by file path and valid while the file's mtime and size are unchanged, so an
  edited description shows at the next payload build without a restart, and an absent file is never
  cached. A skill that no Antigravity root holds has no description
  ([telemetry inventory](telemetry-inventory.md#antigravity-skill-descriptions)).
- The skills section route serves the whole-list `listed_count` and `listed_uninvoked_count` (so
  the headline states them), but not the token-bearing whole-list `aggregate.maxTokens`: the
  token bars still scale to the loaded page, and the harness-reported aggregate and the coverage
  note stay hidden even though `SkillsPanel` accepts `aggregate.maxTokens`. Serving the
  `maxTokens` aggregate from `SessionSkillFigures` (the way the tools section serves its own) and
  forwarding it through `SessionSkillsSection` is the named follow-up.

**Analysis inputs.** The `inactive-skill-reference` finding takes its listed and invoked sets from
the raw attributes `kyber.skills.listed` and `kyber.skills.invoked` on the records it is given (see [Pure Signals and Findings Engine](#pure-signals-and-findings-engine-canonfindings)).
On the relational path the projector rebuilds a session from `SessionRecordsForRebuild`, whose records carry
`SkillsInvoked` (`record_skill_invocation`) and `SkillsListed` (`record_skill_listing`, in listing position order;
`null` when the record has no listing rows, since the store cannot tell an empty listing from none).
`CanonRecordHydration.Hydrate` writes `kyber.skills.invoked` as the distinct invoked names and `kyber.skills.listed`
as `{ skills: [{ name }] }`, each only when the record carries at least one name. The listing has no `isInitial`
and no descriptions, because the store keeps neither; the detector reads `isInitial` only to reject a non-boolean
value and unions every listing it sees. When `DedupeTwinTurns` keeps an OTLP turn over the transcript turn that
carried the listing, the kept turn takes the absorbed turn's listing when it has none of its own and the union of
both turns' invoked names. An absorbed turn that carries skill attributes hands them over even when it has no
content left (after its old text was deleted), so a Claude Code session with both sources still raises the finding. The content-free and timeline reads do not carry
`SkillsListed`; nothing on those paths runs the detector.
The `skillUtilisation` scorecard dimension is not fed by these inputs: `CanonRollupsEngine.BuildScorecardDimensions`
reports it as not measurable for every harness, and making it measurable needs a rollup metric that does not exist yet.
On a partly covered Antigravity session the invoked set is the names read on the covered turns,
since an uncovered turn carries no key. The finding does not state that coverage.
Finding detail follows ADR 0013 D15/D16: the wording is "listed with N recorded turns and 0
invocations", with no deletion or waste claim.

**Detector version.** `RelationalStoreVersions.DetectorVersion` is `9` (`dash/server/KyberDash.Data/Repositories/RelationalStoreVersions.cs`). Stores stamped with
an older generation (for example `6`, `7` or `8`) report their findings as outdated; `CanonSessionProjectorEngine`
re-projects them to the current generation on maintenance/build. Generation 6 restored record source identity
(see [Records keep their source](#records-keep-their-source)); generation 7 hydrates the stored skill listing and
invocations into the detector's inputs (see **Analysis inputs** above); generation 8 rebuilds projections for Claude
Code v2 transcript hydration (streaming `message.id` coalescence, `tool_use` parts, tail-only overflow measurement,
`claude:compact_boundary` hydration, and `#agent-` subagent isolation); generation 9 hydrates each stored tool
input's fingerprint into the duplicate-tool-call detector. Every projection built under an older
generation is rebuilt on the first start or tick after the upgrade, so no stale projection survives, and v2
projections are invalidated cleanly on rollback to generation 7.

**Web.** The Sessions page section **4 · Skills** renders one page of skill rows with the
shared pager (`SessionSkillsSection`, one query per the
[data-loading contract](#web-dashboard-data-loading-by-section-and-page)). Each row shows the
skill name, listed and invoked badges, and any unmeasured reason without `turns_listed` or
per-row `derived_tokens` (`KyberBridgeEngine.BuildSkillsPayload` omits `derived_tokens` and
`description`, and `turns_listed` on the wire holds 0-based turn indices). The tiles and
headline read whole-list figures: the tiles read the summary's `skills_listed` / `skills_invoked`
arrays and the headline reads the block's `listed_uninvoked_count` / `listed_count`, which
`SessionSkillsSection` forwards from the skills page into `SkillsPanel`. Because
`parseSessionSummarySection` preserves `raw.summary` and `parseSessionSkillsPage` keeps the two
served counts, `summary.skills_listed` populates the **Skills listed** tile, `summary.skills_invoked`
the **Skills invoked** tile, and the served `listed_uninvoked_count` / `listed_count` the headline.
An absent count still reads `"not measurable"` — the browser never counts rows. The harness-reported
token aggregate stays hidden (its named follow-up remains). The turn page shows the turn's own
`skills` entry through `TurnSkillsPanel` (listed and invoked names, "none on this turn" for a
measured-empty side, or the served reason). Token bars do not render for C#
`/skills` rows because `derived_tokens` is omitted (if `derived_tokens` were present without
`aggregate.maxTokens`, bars would scale to the loaded page). Clicking a row opens an inspector
drawer showing the listed-turn count (`Listed turns: N`), invocation count, raw skill payload,
and the listing text for the first listed turn, fetched through the turn-content route
(`/api/kyber/session/:id/turn/:index/content?full=true` using the 0-based `turns_listed[0]`) —
never from a session-wide payload. The unit tests render these states in a simulated DOM and the
bundle builds. The states have not yet been checked against a live dashboard session.

### KW skill loads

A **KW skill** is on-demand Kyber-Weave guidance an agent reads by calling the kw-docs `load_skill` tool
([the tool](../docgraph/mcp-runbook.md#load_skillname-projectpath--null)). It is not a harness skill, so it never
enters the Skills view above, which is built from harness `Skill` tool calls and listings alone
(`SkillExtraction.ExtractInvoked`). KyberDash records a load from the tool calls it already stores, with no schema
change and the JSON-withholding rule untouched ([ADR 0093](../adr/0093-kw-skills-load-on-demand-through-kw-docs.md)).

- **What is a load.** A `tool_call` whose `tool_call_mcp.server_name`, normalized (lower case, `_` to `-`), is
  `kw-docs` or `kyber-weave` (the server's retired key, which machines installed before the rename still register)
  and whose `server_tool_name` is `load_skill`; or, where the harness does not split the name, whose `tool_name` is
  one of `mcp__kw-docs__load_skill`, `mcp__kw_docs__load_skill`, `kw-docs_load_skill`, `kw-docs__load_skill`,
  `kw-docs/load_skill`, or the `mcp__<server>__load_skill` form of the retired key in its hyphen or underscore
  spelling. Another server's `load_skill` is not a load. A harness that
  records the call under a spelling not listed here is under-counted; nothing else is affected.
- **Which skill.** The input is never read: a JSON tool input is stored as size and fingerprint only
  (`STORE_JSON_TEXT_REFUSED` guards the text column), but the reply is plain text and is kept. The skill is the first
  `skill: <name>` line before the first blank line of the reply's first 1,024 characters
  (`tool_call_result_text.text`), accepted only if it matches `^[a-z0-9]+(-[a-z0-9]+)*$` and is at most 64
  characters; otherwise it is null and the web shows "not recorded". An unknown name, a malformed skill or a harness
  that stores no result text therefore still shows the load, with the skill not recorded. This couples to the reply
  header `load_skill` writes: keep `skill:` on the reply's second line.
- **Agent and time.** The agent is the session's `agent_name` and the time is the record's `started_at_utc`.
- **The route and the section.** `GET /api/kyber/session/{id}/kw-skills?page=&limit=` (default 25) as in the table
  above, one read per section like [ADR 0092](../adr/0092-dashboard-views-load-by-section-and-page.md)'s routes. The
  web's `SessionKwSkillsSection` renders it as its own section after Skills, with skill, agent, session and time
  columns and the usual loading, error and empty states ("No KW skills were loaded in this session."); it carries no
  section number, so the numbering of the other sections is unchanged. A global, cross-session KW skills view is not
  built.

### Message role on content parts

`ContentPart` carries an optional `role` (`'system' | 'user' | 'assistant'`). `parseClaudeApiRequestBody`
sets it on parts derived from a request-body message, and only when that message carries one of those
three roles. Parts from top-level fields (`system`, `tools`) and parts from role-less messages carry no
role. The field is additive: it does not change any bucket, the compressed `parts_json` gains one
optional key, and readers that predate it ignore it. The skills reader is the consumer: it trusts a
listing only in a `system`-role message, so quoted text in a user or assistant message is not read as
a listing. The rule is in the [telemetry inventory](telemetry-inventory.md#tool-definitions-and-skill-listings-from-request-bodies).

### `Measurability` and honest unobservability

Each source declares per-metric availability independent of value (R10.1). A metric a source
cannot report renders as "not measurable" (`null` with a machine- and human-readable `reason`),
never as zero — rendering an unreported metric as `0` would make the harness that reports least look
most efficient. A stored record with no token rows hydrates as `token_usage` not measurable, and
`GET /api/kyber/span/{id}/attributes` returns `tokens: null` rather than zeros. The same rule applies at discovery: a missing Devin price rate is unpriced
cost, not "no sessions"; an unreadable Warp database is permission denied, not "tool not
installed" and not an empty history. Content readers (such as `copilotVscodeReader` and `cursorReader`) map native evidence
into input-side `ReaderTurn` snapshots without attributing current response text to input context or
inventing unobserved prefix history. Where total tokens and context window are known, pressure is
measured independently from whether individual composition buckets are available.

### Per-record lift, child records, and non-resident parts

- **Per-record lift (D8).** A key a reader declares not measurable (`READER_UNMEASURABLE`) is lifted
  to `measured` on a record only where that record's paired reader turn carries parts of the key.
  This applies to `copilot-cli`, `antigravity`, `antigravity-cli` and `antigravity-ide`
  (`CanonSessionProjectorEngine` / `CanonSynth` in `dash/server/`). A
  sibling turn the reader did not pair keeps the declared reason. Copilot CLI lifts only
  `system_prompt`; `tool_definitions` is never lifted. Other readers keep their declaration whole.
- **Child records (D29).** A `tool.invoke` child is not a paired reader turn, so it does not inherit
  its parent's lifted state. For a harness in the per-record lift set, `measurabilityForChild` gives
  each child the declared reason for every key it does not carry itself. `tool_result_content` is
  measured on a child only when the tool result it was handed carries a `content` value. Other
  harnesses copy the parent's map unchanged.
- **Stored text can be gone.** Measurability is stamped at ingest and not re-derived, so a record
  can read as measured while no text is stored for it: clearing a store
  ([the runbook's clean section](runbook.md#2b-database-clean-kyber-clean)) leaves `measurability_json` as it was.
  Text deletion, when the operator turned it on ([ADR 0018](../adr/0018-kyberdash-content-retention-purge.md)),
  replaces each deleted part by its size in tokens (`content_part_withheld`) and leaves the
  measurability as it was ([runbook](runbook.md#4-content-retention-policy)).
- **Non-resident parts.** `ContentPart.resident: false` marks a tool definition the turn was offered
  but did not keep resident. It adds no tokens to the context composition (`CanonContextAnalysis.AnalyzeContext`),
  is counted in `TurnPressure.nonResidentToolDefinitions`, and stays on the part for the turn-content
  route. The session inspector labels such a catalogue entry `offered (MCP catalogue)`.

### Store


The [store components](#store-components) (`dash/server/KyberDash.Data/Repositories/`) persist `canon.db`
in process through `Microsoft.Data.Sqlite.Core` over the system SQLite, avoiding the native `SQLitePCLRaw.lib.e_sqlite3`
dependency (`GHSA-2m69-gcr7-jv3q`). The schema is the relational catalog at `RelationalStoreVersions.SchemaVersion`
(`30`): `RelationalSchemaCatalog` (`dash/server/KyberDash.Domain/Schema/RelationalSchemaCatalog.cs`) is the
single static source of every table, column, key, and index, and `SchemaDdlGenerator` emits the deterministic
DDL. The store implements `IRelationalStoreWriter` (`WriteBatch`, `ReplaceSource`, `DeleteSource`, `WriteProblem`, `DeleteProblem`),
`IRelationalStoreReader` (`SessionListFigures`, `SessionSummaryFigures`, `SessionTurnFigures`,
`TurnFigures`, `SessionRequestFigures`, `SessionToolFigures`, `SessionSkillFigures`,
`SessionRecordsContentFree`, `RecordContentFree`, `TurnContentParts`, `StoredFieldsInventory`,
`StoredFieldsRows` — the
[read-model register](#the-read-model-register) names each read's scope and content policy),
`IProjectionStore` (sessions, runs, executions, findings, predictions), and `IOperationalStore` (settings,
checkpoints, quarantine, problems, ingest log). `LegacyTableReplacementMap`
(`dash/server/KyberDash.Domain/Schema/LegacyTableReplacementMap.cs`) records how the retired v24 document
tables map to the relational tables. History before the relational cutover (schemas 11-24, including the
retired schema-21 materialized columns and the schema-22 turn split) is retired with that layout; the upgrade
path for pre-relational stores is a rebuild, and behavioral detail lives in
[ADR 0016](../adr/0016-kyberdash-harness-source-refresh.md) and the runbook.

Writes are atomic batches: `IRelationalStoreWriter.WriteBatch` persists one `CollectedBatch` (source, session,
record, and content-part children) with its provenance, and `IOperationalStore.UpsertSourceCheckpoint` /
`UpsertRefreshRun` record the unit checkpoint and coverage window. Reads are read-time aggregates over the
relational tables; priced cost is read at read time and measurability is stamped at ingest, never stored as
a parallel document.


#### Subagent session hierarchy and read-time spend rollups (ADR 0038)

Subagent executions dispatched by orchestrators are projected during session build (`CanonSessionProjectorEngine` in `dash/server/KyberDash.Application/CanonSessionProjectorEngine.cs`) into first-class derived session rows with stable, deterministic identities ([ADR 0038](../adr/0038-post-run-transcript-sync-subagent-hierarchy.md)):
- **Identity format**: Claude Code subagents are assigned the deterministic session ID `<parentSessionId>#agent-<agentId>` (e.g. `claude-sess-001#agent-researcher-001`, not doubling an `agent-` prefix already on attributes such as `agent_id` or `subagent_id`), scoped by the parent so two parents reusing an agent id keep separate rows. The session key is the only carrier of the parent link: the projector derives `ParentSessionId` and `IsSubagent` from the `#agent-` marker. Each Claude subagent turn also reports `AgentInstanceId = agent-<agentId>` (null on main-thread turns). Copilot subagent invocations receive `<parentSessionId>#<invoke_agent_span_id>` (e.g. `copilot-sess-001#invoke-agent-span-1`).
- **Database representation**: Subagent rows in `session` record `is_subagent = 1`, `parent_session = <parentSessionId>` (pointing to the root session), and `agent_name = <agentName>`. Subagent records are reparented under the root invoke span (`parentSpanId = null` for the root invoke span, child spans reparented beneath it), ensuring a clean single-root execution tree in the ASAD payload.
- **Dual spend accounting and read-time payloads**: Stored session rows persist only their own granular, unaggregated counters (`turn_count`, `request_count`, `total_input`, `total_output`, `cost_usd`) in `payload.summary`, and a projected subagent row built from a subset of its parent's records is marked `payload.summary.included_in_parent` (`session_projection_included_in_parent`). On read (`KyberBridgeEngine.GetSessionPage` in `dash/server/KyberDash.Application/KyberBridgeEngine.cs`), child subagent sessions whose parent exists in the store are omitted from the top-level list, and each root carries up to its first 25 child rows in `subagents` alongside `subagent_total` (while `KyberBridgeEngine.GetSubagentPage` pages all children for a root on `/api/kyber/session/:id/subagents`). Neither `/api/kyber/sessions`, `/api/kyber/session/:id/subagents`, `/api/kyber/session/:id/summary`, nor the per-section session routes emit a `rollup` key: each parent and child row carries its own direct session figures. Orphan subagent sessions (whose parent session is absent from the store) remain visible at the top level with their own direct figures.
- **Honest session title synthesis (`CanonPricing.FormatSessionTitle`)**: Titles follow a deterministic precedence ladder: `<agent name> · <task summary>`, `<agent name> · <human label>`, `<agent name> · session`, `<task summary>`, `<human label>`, falling back to `<harness> session` or a shortened session ID. Machine labels (`CanonPricing.IsMachineLabel`) are rejected so synthetic span labels never clutter user-facing titles.

### Canonical Run and AgentExecution Entities (ADR 0012)

Single-session views obscure multi-agent collaboration overhead (tokens and latency spent
handing off tasks to subagents). KyberDash introduces two first-class derived entities in
`canon.db` (`CanonRollupsEngine` in `dash/server/KyberDash.Application/CanonRollupsEngine.cs`):

- **`Run` (`RunRow`)**: Represents a single user-initiated task or unit of work. It aggregates
  all executions participating in that task, recording token totals, duration,
  and outcome signals (`exit_code`, `test_status_delta`, `outcome_status`).
- **`AgentExecution` (`ExecutionRow`)**: Represents an individual agent invocation within a
  run, tracking `parent_execution_id` and execution role (`root`, `child`, `delegated`).

#### Derived Run Identity (Decision D13)

When a harness natively emits a run or task identifier, that identity is preserved directly.
Where run identity is absent, `CanonRollupsEngine.DeriveRunIdentity` computes a **derived grouping** based on
working-directory affinity and bounded inter-session time gaps (`grouping_basis = 'derived'`).
Rebuilding via `kyberdash kyber build` re-projects both tables deterministically from retained records.

`KyberBridgeEngine` (`dash/server/KyberDash.Application/KyberBridgeEngine.cs`) reads `canon.db` through `IRelationalStoreReader` / `IProjectionStore` / `IOperationalStore`
and serves derived sessions, runs, harness rollups, findings, and unclipped content without opening
any legacy `sessions.db` ([ADR 0008](../adr/0008-kyberdash-single-canonical-store.md)). Derived
session queries serve only projected sessions — record-only groups are excluded until projected.

The session projection emits the ASAD payload directly ([ADR 0011](../adr/0011-asad-only-context-view-and-payload-contract.md)).
It preserves per-bucket measurability and reasons, so a source that cannot supply content, schemas,
structure, or counters produces `not_measurable` rather than a misleading zero.

Token counts of text (R4.6) come from `CachedTokenCounter` (`dash/server/KyberDash.Application/CachedTokenCounter.cs`),
backed by `token_cache` in `canon.db`. They are local tokenizer counts, never an API call, and each carries a label naming the
tokenizer used and whether it is the model's own; the `o200k_base` stand-in is labelled as a stand-in when the model publishes no tokenizer.

### Part-text boundary rule (`ContentPart.Text` is a string at derivation)

`ContentPart.Text` (`dash/server/KyberDash.Domain/CanonModels.cs`) is a non-null string by contract.

### A derivation error skips one session

`CanonSessionProjectorEngine` isolates sessions from each other. An exception while one is derived is recorded by
`SessionProjectionProblems` as an `ingest_problem` with the code `SESSION_PROJECTION_FAILED`, and the pass goes on
([runbook §2a.1](runbook.md#2a1-when-a-session-cannot-be-derived)). A session that failed is treated like one a page
request deferred: it stays marked dirty and keeps its stored projection, so the next maintenance pass tries only that
session again, not the whole store. `ProjectionPassReport.FailedKeys` names it. The problem is deleted by the first pass
that tries the session and succeeds, or once the session is no longer stored. A session's projection and findings are written
together (`IProjectionStore.ReplaceSessionsWithFindings`), so a session that fails at any step keeps its last version whole.
Harness totals leave out a session whose records cannot be read.

An error of the store ends the pass, because it would fail every session: a SQLite error other than a refused or oversized
row (`SQLITE_CONSTRAINT`, `SQLITE_TOOBIG`), an open circuit breaker, an I/O error or a timeout. That pass does not move the
projection watermark. `JobSchedulerService` reports a job that ends with any error as `failed`, and its timer goes on.
A batch or source failure is separate: `TranscriptIngestionService.RefreshHarnessSources` records it on the
`RefreshReport`.

## Diagnostic Spine and Progressive Disclosure (ADR 0012)

KyberDash structures agent context analysis into a six-level progressive-disclosure hierarchy:

```
Level 1: All Harnesses (Context Doctor)
   └── Level 2: Harness
          └── Level 3: Run
                 └── Level 4: AgentExecution (Session)
                        └── Level 5: Turn
                                └── Level 6: ContextItem (Block / Part)
```

The web app lands on Context Doctor (`App` default `initialPage` / `spineReducer` stack
`{ level: 'context-doctor' }`). Top navigation (`NAV_TABS`) carries **Context Doctor**,
**Sessions**, **Compare**, **Quarantine** and **Problems**, and it is the whole navigation:
the entire left rail and the mobile hamburger/toggle that opened it are gone, so no second
navigation surface can drift from the tabs and main content takes the full width of the shell.
There is no Context tab: session browsing is the **Sessions** top-navigation destination
wrapping `ContextExplorer` / `AgentSessionDashboard` (D17). Compare is a top-navigation peer
that mounts `CompareRuns` (D20). Density tokens live in the dashboard `@theme` (D22). The single shell harness strip
(`data-testid="harness-selector"`) changes the shared scope of Context Doctor and Sessions in
place and clears the selected session when the harness changes. It does not navigate to harness
detail. Explicit harness drill-down routes remain separate: they push `{ level: 'harness',
harnessId }` and load `runs?harness=`. Gemini may appear as a selector **label**; canonical rows
and rollups do not use harness id `gemini`.

Live gates G1–G7 and G4a have passed on a local host against a real store: drill the six
levels, one diagnostic harness selector, canonical ids (including Claude Code), no
decision-id copy, empty charts marked empty rather than plotted as zero, layout inside the
shell. Findings-first Context Doctor, Turn inspector, and live Compare are
reachable through the spine. Derived runs show a labelled grouping basis (`derived run` / `explicit run`,
`data-testid="run-grouping-basis"`) and are never silent clusters (D19). Calibration is
wired on Finding detail (`CalibrationSummary`). The text of sessions idle for the days the operator chose is
deleted after a refresh if they turned that on ([ADR 0018](../adr/0018-kyberdash-content-retention-purge.md)). Scorecard cells use
`formatDimensionDisplay`: unmeasurable or absent values render as `—`
with a reason, never as a fabricated `0`. A genuine measured zero is still `0`.

1. **All Harnesses (`ContextDoctor.tsx`)**: Cross-harness landing view ranking harnesses by
   aggregate context pressure, cache invalidation volume, and top telemetry-grounded findings.
2. **Harness (`HarnessDetail.tsx`)**: Deep dive into a single agent harness (e.g. Claude Code,
   Copilot, Cursor) showing harness rollups, coverage percentages, and run inventory.
3. **Run (`RunDetail.tsx`)**: Task-level view showing the hierarchical execution tree,
   delegation overhead, phase breakdown, run scorecard, and ranked run findings.
4. **AgentExecution (`AgentSessionDashboard.tsx`)**: The full single-session ASAD view,
   visualizing per-turn token spend, context composition, and tool schema cost. The view loads
   by section and by page ([web dashboard data loading by section and page](#web-dashboard-data-loading-by-section-and-page)):
   header, banners and overview render from `/summary` while every other section fetches its
   own endpoint and pages its own lists.
5. **Turn (`SessionSpendCharts`, `ContextPressureStrip`)**: Granular turn breakdown exposing
   composition bands, fresh input spikes (cache invalidation), and schema residency.
6. **ContextItem (`ContextInspector.tsx`)**: Full unclipped plain-text inspection per semantic
   bucket, subdivided by part, with whole-turn and per-block copy out ([ADR 0014](../adr/0014-unclipped-turn-inspection-and-copy-out-protocol.md)).
   The inspector is reachable from Turn on the spine.

### Web dashboard data loading by section and page

The sessions list and the session view load in small, independent pieces
([ADR 0092](../adr/0092-dashboard-views-load-by-section-and-page.md)). No view waits on a
monolithic payload: the retired `GET /api/kyber/session/:id` answers 404, and no component outside `lib/kyberApi.ts` calls `fetch`.

```mermaid
flowchart LR
    MOUNT["view mounts"] --> S1["/summary"]
    MOUNT --> S2["/charts"]
    MOUNT --> S3["/tools, /servers, /skills"]
    MOUNT --> S4["/timeline top level"]
    MOUNT --> S5["/requests, /reconciliation, /problems"]
    MOUNT --> S6["/stored-fields inventory"]
    S1 --> HDR["header, banners, overview"]
    S4 --> EXP["expand a node: that level's page"]
    S6 --> TBL["open a table: that table's rows, 25 at a time"]
    EXP --> INS["inspector: /turn/:index, then content"]
```

- **One section, one query.** Every paged section of the session view reads through the shared
  `useSectionPage` hook (`dash/web/src/components/session/useSectionPage.ts`): the active `page`,
  `limit` (`25 | 50 | 100`, persisted per section in browser `sessionStorage` under
  `kyberdash:session-section:limit:${section}` with default `25`), and `order` (`'desc' | 'asc'`,
  default `'desc'`) included in `kyberSessionSectionQueryKey`, with the previous page held on
  screen while the next loads. Changing `limit` or `order` resets `page` to `1`. Each section
  component owns its query and renders its own loading, error, empty and data states, so a slow
  section never blanks another. The header, subagent notice, reconciliation badge, harness notes,
  requests banner, aux banner, overview strip (`SessionSummarySection`), and cost breakdown
  (`SessionCostSection`) contain no pageable lists and render from `/summary` alone.
- **Issued in page order, served in parallel.** All section queries mount with the view and are
  issued in the order the sections appear — summary, charts, tools, servers, skills, kw-skills,
  timeline top level, cost (from the summary, no query), requests, reconciliation, problems,
  stored-fields inventory — so the top of the page arrives first. The store serves the reads in
  parallel (WAL journal mode, a connection per read, no read lock). Connections are pooled. A newer
  build deletes and recreates an older store file, usually from another process, and a pooled
  connection would go on using the deleted one, so before each operation, and before each retry of one,
  `SqliteStoreDatabase` checks the file's creation time. When it has changed, or when this process is about to delete the file, it
  raises `FileReplaced`, and the handler empties the pool. On Windows connections are not pooled,
  because Windows refuses to delete a file that an idle connection still holds open. The browser's
  per-origin connection limit queues the overflow in issue order, which is page order.
- **Every list pages and sorts on the server.** The sessions list pages at 100 roots (`page`,
  `limit`, `harness`, `q` on the query string; roots carry their first 25 subagents and a
  `subagentTotal`, further pages through `/session/:id/subagents`). Every session detail list
  section — `charts` (`context.turns` in both Stacked Bars and Heatmap Matrix views via
  `SessionChartsSection` / `SessionSpendCharts`), `tools` (`SchemaCostRanking` renders server
  order directly without client `.sort`), `servers`, `skills` (`SkillsPanel`), `kw-skills`,
  `requests`, `reconciliation`, `problems`, and `timeline` (shared across Call Tree and Duration
  Timeline, passing `limit`/`order` to child level `useQueries` and resetting both `levelPages`
  and `expandedIds` on `sessionId`, root `page`, `limit`, or `order` changes) — pages at `25`,
  `50`, or `100` rows and sorts `Newest first` (`desc`) / `Oldest first` (`asc`) through the
  shared `Pager` (`dash/web/src/components/ui/Pager.tsx`). `Pager` stays visible (`list-pager`)
  whenever `total > 0` and `onLimitChange` or `onOrderChange` is provided so the page-size
  selector and sort toggle remain reachable on single-page lists, while bare legacy callers keep
  hiding single-page lists. On `/charts`, `ContextCompositionChart` builds legends and scale from
  whole-session `observedBuckets`, `observedServers`, `measuredInputTotal`, and
  `maxBucketTokens` so switching pages or sort order preserves chart scale and attribution.
  `StoredFieldsPanel` retains 25-row SQL paging per opened table.
- **Content only on display.** Opening a session issues no content route and no stored-fields
  rows request. Conversation text arrives when the viewer asks for it: the inspector drawer
  resolves a turn through `/turn/:index` (widened with that turn's context) and only then its
  content; a tool opens its definitions through the tools `aggregate.definitionsSpanId`; a
  skill through its row's `turns_listed`; a span from the loaded timeline node or
  `/span/:id/attributes` (with the consent-allowed prompt). Request rows carry the prompt
  previews of the shown page only; a stored-fields table's rows load when the viewer opens it.
- **Paging envelope.** Session section routes validate parameters strictly in
  `DashEndpointMappings.ReadSectionPageWindow` (`DashHttp.TrySectionLimit` and
  `DashHttp.TrySortOrder`): `limit` must be `25`, `50`, or `100` (default `25`), `order` must be
  trimmed case-insensitive `"desc"` or `"asc"` (default `"desc"`), and invalid values return HTTP
  `400` (`DashHttp.Error` `{"error": "..."}`) rather than silently clamping. Responses carry
  `{ total, page, limit, offset, order }` alongside the section-named list key and `data`
  (`{ tools, data }`, `{ servers, data }`, `{ requests, data }`, `{ reconciliation, data }`,
  `{ problems, data }`) or section-specific payload keys (`rows`, `nodes`, or `turns` + `context`
  on `/charts`). A page past the end answers an empty list with the true `total`. A 404 check
  reads the projection header row only,
  never turns or content. Under live capture a new session can shift the sessions list by one
  row between pages; accepted for a monitoring view.

### Independent Dimension Vectors — No Composite Score (Decision D3)

KyberDash explicitly rejects composite efficiency scores, letter grades, or single-number
indexes. Agent performance is evaluated across six orthogonal dimensions:
- **Context Hygiene**: Proportion of context occupied by active instructions vs redundant history.
- **Cache Efficiency**: Cache read ratio, prefix stability, and cache breakpoint invalidation.
- **Tool Yield**: Ratio of tool invocations producing utilized results vs resident schema weight.
- **Skill Utilisation**: Empirical invocation frequency of declared capabilities. Listed and invoked skills are measured per harness; where either side is not measurable the dimension says so rather than reporting zero ([skills view contract](#skills-view-contract)).
- **Delegation Overhead**: Tokens and latency dedicated strictly to orchestrating child handoffs.
- **Continuity**: Turn-over-turn context stability and retention across compaction events.

A dimension lacking telemetry renders as a dash (`—`) with an explicit reason, never as zero
and never as a passing grade.

### Display families and source display names

Split client surfaces stay distinct in stored data — and, except for the two
evidenced twin front-ends below, in rollup keys and API filters.
`CanonPricing.HarnessFamily` (`dash/server/KyberDash.Domain/CanonPricing.cs`) is a display-level grouping only:
`claude-cli`, `claude-desktop`, and `claude-code` share the `claude-code` family label
while each canonical id and its per-origin count stays visible beside it, so grouping
never fabricates an aggregate. Twin front-ends fold one step earlier, at the
derived layer (issue #182): `claude-desktop` onto `claude-code` and `cursor-agent`
onto `cursor`, so those two surfaces share one canonical id, one rollup row, and one
API filter namespace. Derived rows persist canonical ids: rolling back the fold
after a rebuild requires rebuilding derived tables again under the reverted code.
Reads normalise too, because
[upgrading the binary does not rebuild derived tables](runbook.md#2-derived-projection-rebuilding-kyber-build):
a rollup row written before the fold still carries its raw front-end id, so the
per-harness checkpoint join on `/api/kyber/harnesses` is canonical on both sides
and such a row still reports its own coverage counts until a rebuild rewrites it.
That normalisation is what makes a miss after it a measured zero — the read
succeeded and this harness recorded no units — rather than an unknown, which is
reserved for an unreadable `source_checkpoint` table
([honest unobservability](../rules/honest-unobservability.md)).
Unmapped ids render verbatim.

Stored source names keep their namespace (`codeburn/<provider>` for file-sourced rows,
OTLP names verbatim, legacy `unattributed` rows retained). Surfaces render them through
`sourceDisplayName`, which strips the `codeburn/` prefix, labels the kind
(`local-file`, `otlp`, `legacy-unattributed` — the last displayed as
"unattributed (legacy)"), and keeps the raw value alongside the display value for
auditability. Raw `codeburn/` names never reach a user-facing surface.

## Analysis Layer

The analysis layer contains pure C# analysis modules under `dash/server/KyberDash.Domain/` that operate over canonical records:

| Analysis | C# Module | Realizes |
|---|---|---|
| Context bucketing, residual, pressure, cache-invalidation flag | `CanonContextAnalysis.AnalyzeContext` | R7 |
| Schema-cost ranking, never-invoked cost, bounded unused range | `CanonContextAnalysis.RankSchemas` | R8 |
| Hierarchical timeline, subagent and auxiliary separation | `CanonContextAnalysis.BuildTimeline` | R9 |
| Cross-harness metric table, run comparison & calibration | `KyberBridgeEngine` | R10, ADR 0012 |
| Telemetry-grounded finding engine & waste ranking | `CanonFindings.DetectFindings` | ADR 0013 (D5, D6, D8) |
| Context & token counting helpers (local tokenizer, labelled) | `CachedTokenCounter`, `CanonPricing` | ADR 0012, R4.6 |

### Pure Signals and Findings Engine (`CanonFindings`)

`CanonFindings` (`dash/server/KyberDash.Domain/CanonFindings.cs`) computes deterministic finding detectors
(`DetectDormantToolSchema`, `DetectDuplicateToolCall`, `DetectOversizedToolResult`,
`DetectPrefixCacheBreak`, `DetectCompactionHazard`, `DetectUnboundedDelegation`, and
`DetectInactiveSkillReference`) with explicit unobservability rules:
- `duplicate-tool-call`: two calls in one session are compared only when each carries recorded
  arguments or a stored input fingerprint. The stored fingerprint (`tool_call_input_fingerprint`)
  is hydrated into `gen_ai.tool.arguments_hash`; an input that was never captured is not evidence
  and never takes part in a duplicate finding, while a captured empty input such as `{}` still
  compares. This is generation 9 of `RelationalStoreVersions.DetectorVersion`.
- `inactive-skill-reference`: a listed skill with no observed invocation is ranked last per D16,
  worded as "listed with N recorded turns and 0 invocations", and suppressed whenever either listed or
  invoked skills are unmeasured (for instance OpenCode without content consent). See the
  [skills view contract](#skills-view-contract).

### Context-Item Classification (Decision D15)

Context items are classified strictly by empirical observability rather than value judgements:
`evidence of use: strong / weak / none / unobserved`.
- `unobserved` indicates the harness does not emit sufficient telemetry to determine whether the
  block was read, and is never merged with `none`.
- Unattributed residuals (difference between reported usage tokens and reconstructed parts) form
  an isolated block, never distributed across other buckets.

### Context size per turn

A tool can report the size of its own context window for a turn (`CollectedContextWindow`: a positive size and a
non-empty source). The store keeps it, one optional row per record, with the name of the tool's field, in
`record_reported_context_window`
([ADR 0101](../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md)). It reaches the analysis as
`reported`, ahead of a declared size, and only runs that arrive after the change carry one. The fields each tool is
read from are in the [field register](field-register.md) and the [telemetry inventory](telemetry-inventory.md#where-each-tool-gets-its-context-size).

- **Telemetry.** `OtlpSpanNative.ReportedContextWindowKeys` lists the attribute keys. The first usable key wins and
  its name is the stored source. `OtlpSpanNative.ReadReportedContextWindow` is the one reader: live ingest
  (`CanonIngestPipeline`) and the span mappers both call it. Only a model call keeps a size.
- **Each turn has its own size.** A turn's `Headroom` and `Pressure` use the size stored on that turn
  (`ContextTurn.ContextLimit`). A turn with none takes the one size its model reported elsewhere in the same
  session; a model that reported two sizes gives none, and the turn uses the session's.
- **The session shows its fullest turn's size.** `CanonPricing.ContextLimitOf` returns the size in force on the turn
  that filled most of its own, so `contextLimit` never names a size that no turn had. The report's latest-turn
  window is that turn's own size.
- **The compaction warning picks the fullest turn,** the highest share of its own size, not the most tokens, and
  states that turn's percentage against its size.
- **LM Studio gives a local turn its loaded size.** Before anything of a live OpenCode batch is written,
  `NormalizedSpanBatch.WriteTo` applies `LoadedContextWindows`. For each model call whose `opencode.model.provider` is
  `lmstudio` or `lm-studio`, in any letter case, it asks `ILoadedModelSizes.Find(modelId, usedAt)`
  ([ADR 0102](../adr/0102-kyberdash-reads-the-loaded-context-size-from-lm-studio-at-ingest.md)), where `usedAt` is the
  turn's end, or its start when it has no end. The adapter, `LmStudioLoadedModels`, gives no size for a turn dated more
  than five minutes from now, in either direction. A size it returns is stored as the turn's reported size and replaces
  one the tool sent.
  `TranscriptIngestionService.IngestSpans` normalizes first, so normalization stays without a network. Any failure is
  no size, and the turn keeps what the tool sent. The endpoints and fields read are in the
  [telemetry inventory](telemetry-inventory.md#where-each-tool-gets-its-context-size); the address is in the
  [runbook](runbook.md#lm-studio-address).
- **A merge carries the size.** When a file copy of a turn merges into its telemetry copy, the telemetry copy takes
  the size and the declared size when it has none of its own (`TwinDeduplicator.WithDonorSkills`). Some tools write their size
  only to their own files. The merge happens only for a tool stored under one name from both sources; see
  [sessions seen under two names](#sessions-seen-under-two-names).
- **A tool that reports none may get a looked-up size.** The order is reported, declared, looked up, unknown
  ([ADR 0103](../adr/0103-kyberdash-looks-up-a-context-size-last-in-a-public-model-list.md) holds the rules and the
  reasons). An unknown size gives no fullness in the report or on the page, and no compaction warning. The stored turns
  and the charts answer still hold figures worked out from the default of 200,000, next to
  `contextLimitSource: default`, so a reader must check the source before it shows them. The parts are below.

#### Looked-up size

| Part | What it does |
|---|---|
| `SessionContextWindows` (`dash/server/KyberDash.Domain/SessionContextWindows.cs`) | The one place a session's size, its source and each turn's size come from. The projection (`CanonSessionProjectorEngine`) and the compaction finding (`CanonFindings`) call it, and the rollups read the size and source the projection stored, so one session gets one size everywhere. With any reported or declared size it answers with those; otherwise it asks the lookup for every turn that sent input, and gives the fullest turn's size with the source `catalog` only when every turn has one. |
| `ModelWindowLookup` (`dash/server/KyberDash.Domain/ModelWindowLookup.cs`) | Answers the size for a tool and a model, or unknown. It maps the tool to its services (Claude Code to `anthropic`; Codex to `openai` and `chatgpt`; every other tool, Copilot included, to none), and matches a name after upper-casing, reading `.` between digits as `-` and dropping a prefix equal to one of the services. A tool with two services gets a size only when both have the model and agree. It is built from the list's rows and keeps no state. |
| `ModelWindowList` (`dash/server/KyberDash.Domain/ModelWindowList.cs`) | Parses and checks a list document: a JSON object, each row with a service (`litellm_provider`) and a positive `max_input_tokens`, plain names only, sizes up to `LargestWindow`, and between `MinimumEntries` and `MaximumEntries` usable rows. The shipped copy has the upstream format cut down to those two fields, so one parser reads both. |
| `IModelWindowSource`, `LiteLlmModelWindowSource` (`dash/server/KyberDash.Data/Pricing/LiteLlmModelWindowSource.cs`) | The network seam. `FetchAsync` asks `ListAddress` only, follows no redirect, and ends at `DownloadTimeout` or after `MaxDocumentBytes`. It returns the rows or one failure code: `Unreachable`, `TimedOut`, `TooLarge` or `Unusable`. |
| `IModelWindowRepository`, `ModelWindowRepository` (`dash/server/KyberDash.Data/Repositories/ModelWindowRepository.cs`) | Keeps the downloaded list in the existing `model_context_window_catalog` tables (the list is one unit named `litellm`; each row keeps its service in `vendor`; no table changed). `Load` returns the newer of the shipped copy (`BundledAt`) and the stored list. The shipped copy is the embedded resource `litellm-model-windows.json`. |
| `ModelWindowService` (`dash/server/KyberDash.Application/Services/ModelWindowService.cs`) | `GetStatus` returns the list in use and the models without a size. `RefreshAsync` first asks `IJobSchedulerService.RunAlone` whether a job may run, so a refused refresh downloads nothing. After the download it runs as the only job: `ICanonProjectionService.RebuildSessions` holds the projection back, queues the sessions that used a model whose looked-up size changed, stores the list and rebuilds them. Telemetry keeps arriving meanwhile, and a stop part-way leaves the queued sessions for the next pass. The unchanged-list case rebuilds nothing. |

A session whose captured text was deleted and that gets no new records is not rebuilt by a refresh.

The harness answer (`/api/kyber/harnesses`, `/api/kyber/harness/:id`) carries `lookedUpWindowSessions`, the count of its
sessions with a looked-up size, and the page shows it next to fullness. The stored basis stays `measured` or `derived`,
because `derived` also covers locally counted text and cannot say "looked up"; a looked-up size is derived through
`CanonPricing.IsDerivedContextWindow`.

### Telemetry-Grounded Finding Contracts and Waste Ranking (ADR 0013)

Every diagnostic finding satisfies the strict **Finding Contract (Decision D5)**:
1. **Mechanism prose**: Explains the technical cause and impact of the observed pattern.
2. **Evidence rows (≥2)**: Every finding links to at least two concrete telemetry records with IDs.
3. **Measurement class**: Declared as `deterministic`, `inferred`, or `coverage-gap`.
4. **Stated confidence basis**: Written justification for assigned confidence and what would raise it.
5. **Recommendation**: Actionable guidance adhering to **Relocation Over Deletion (Decision D8)**.
6. **Expected improvement**: The measured token or latency quantity the recommendation acts on, stated from reported values. No error bar is shown: a band the harness did not report is an invented figure, so it is not measured.
7. **Outcome-risk caveat**: Mandatory disclosure of potential execution risks.

Findings are ordered by the **Waste Ranking Formula (Decision D6)**:
$$\text{Rank Score} = \text{Measured Recoverable Waste} \times \text{Outcome Risk} \times \text{Confidence}$$
An inferred finding can never outrank a deterministic finding of comparable size. Recoverable
waste is the measured quantity tied to a specific recommended action; a finding whose waste cannot be measured from reported values ranks as not measured and carries no heuristic floor.

Two honest-measurement contracts govern what the engine will not claim. The compaction-hazard
detector fires only against a reported or declared context window: an unnamed window suppresses the
finding (pressure surfaces as unmeasurable instead), and a single-turn peak above the window is downgraded to inferred with an aggregate-attribution caveat rather than printed as a
deterministic percentage. Twin front-end collectors (`claude-desktop` onto `claude-code`,
`cursor-agent` onto `cursor`) fold onto one canonical harness id, and same-turn observations
with byte-identical counters collapse per ADR 0009 source precedence (OTLP counters win; values are never
summed across sources for the same turn) instead of double-counting one conversation.
After that fold and exact-counter collapse, overlapping twin observations whose counters
differ but stand in a complementary or subset relation within `TWIN_TURN_MAX_SKEW_MS`
join inside `dedupeTwinTurns` (issue #231): the merge takes the per-dimension max and
prefers the fuller row as keeper, and joined counters are never summed. File+file twin
pairs under the folded `cursor` share are admitted, not only OTel+file. Raw ingest rows
remain provenance; the join applies when derived tables rebuild.

**File-synthesized turn deduplication (issue #232).** For file-synthesized turns (such as Claude Desktop where request and response halves produce twin lines for one turn), `TranscriptReaderRepository` and `CanonSynth` group contiguous request/response blocks into a single `ReaderTurn` / `llm.invoke` record, and `CanonSessionProjectorEngine.DedupeTwinTurns` (`dash/server/KyberDash.Application/CanonSessionProjectorEngine.cs`) collapses same-turn duplicate rows even when no OTLP mate exists while preserving distinct part buckets. Incremental refresh invalidates checkpoints cleanly via source parser contract versions (`CanonRefreshEngine`).

#### Sessions seen under two names

Copilot CLI (`copilot` and `copilot-cli`), VS Code Copilot (`copilot` and `copilot-vscode`), Codex (`codex` and
`codex-cli`) and Antigravity (`antigravity` and `antigravity-cli`) are stored under a different name per source. A session seen by both gets one id per name
(`SessionIdentities`), and no session row exists under either, so `ProjectGroups` skips it and its last calculated
version stays as it was, also when new turns arrive. Its turns are therefore never merged, and a size that only the file holds does not reach the
telemetry copy. This was so before the context size was stored. Joining the two needs its own design.

A Copilot CLI session known only from its file has sizes but no fullness: the importer does not read the prompt
tokens of `session.usage_record`.

Copilot OTLP sessions are excluded from the `tool_yield` digest deliberately. No Copilot
producer path can yet vouch that tool-call telemetry is complete, so an absent
`tools_invoked` is not a measured zero — the session stays out of the denominator rather than
reporting yield `0` ([honest unobservability](../rules/honest-unobservability.md)).
Re-inclusion requires both of the following; either alone would fabricate a measurement:

1. A Copilot producer path that can vouch for completeness declares `tool_calls: 'measured'`
   on its records. `buildSessionRow` then emits `tools_invoked: []` for span-less sessions and
   the digest counts a measured zero.
2. Tool spans (`execute_tool` / `tool.invoke`) must join the conversation's session key. Today
   those spans lack session-identity attributes, so they key by `trace_id` while chat spans key
   by conversation id — different session rows. Declaring `tool_calls: 'measured'` without
   fixing that attribution would report `toolYield 0` for sessions that invoked tools.

Findings are materialized in `canon.db` at session/run build time with a `detector_version` schema
stamp (Decision D17): an informational mark of which detector semantics built the rows, so
tooling and operators can tell a stale finding table from a fresh one. Recomputation itself
comes from the authoritative rebuild, which rewrites derived rows and prunes what detectors no
longer emit.

### Run Comparison and Phase Alignment (Decision D11)

Comparing runs across prompt revisions or harness configurations requires phase alignment.
`alignByPhase` aligns runs by logical task phase (exploration, implementation, verification,
resolution) rather than chronological turn index. The comparison loader must read the same
canonical share that created each execution — the same rule `buildRuns` and `buildFindings`
already follow — not join a derived execution's persisted `sessionId` directly to
`records.session_id` when a split native key stores rows under their native id while the
derived row carries a qualified id such as `cursor:<native-key>`.

`KyberBridgeEngine` (`dash/server/KyberDash.Application/KyberBridgeEngine.cs`) resolves each
execution's session once per run and reads its turns through the content-free read models:
`SessionTurnFigures` for the per-turn token and cost figures, and `SessionRecordsContentFree`
for the reported totals and the tool names each turn invoked. It hands the turns to
`CanonRunComparison.Compare` (`dash/server/KyberDash.Application/CanonRunComparison.cs`), which
infers each turn's phase from its tool names (verification, resolution, implementation,
exploration, then turn position), aligns the two runs phase by phase, and answers every figure
the page renders: each turn's canonical total `tokens.all` (measured input plus measured output,
or withheld with a not-measurable reason, never a zero), per-pair deltas, signals and readings,
per-phase summaries and run totals. The web page and `TurnAlignedDiff` render those values and
compute none of them. Per-phase
`phaseSummaries` token fields follow the totals rule: a phase with any unmeasurable turn omits
`tokensA`/`tokensB`/`tokenDelta` and carries the first coverage gap as `tokensUnavailableReason`.

**Current-pair measurement vs recommendation history.** Token totals, per-run turn counts, and
phase-aligned pairs describe the two runs the user selected now. They are independent of
recommendation-history sufficiency: the n ≥ 5 completed-pair guard in Decision D11 applies
only when a trusted caller supplies an explicitly measured `completedPairCount` (internal
analysis and unit tests). The public `GET /api/kyber/compare/runs` route does not accept a
caller-supplied historical count as measured fact; when no store-backed history exists the
verdict omits `completedPairCount`, sets `historyAvailability: 'unavailable'`, and keeps
`canPromote: false` so the pair stays manual-only. Absent comparable turns or token coverage
returns a first-class unavailable state with a reason — never a fabricated zero turn count,
token delta, or `0 / 5` history display ([honest unobservability](../rules/honest-unobservability.md)).
Diagnostic predictions are logged and scored via `IProjectionStore.ReplacePrediction` (`prediction` table family) and `KyberBridgeEngine.GetCalibration` (`dash/server/KyberDash.Application/KyberBridgeEngine.cs`).

### Opt-In LLM Context Review Seam (ADR 0015)

When developers request subjective analysis of prompt quality, the LLM review seam provides
an on-demand second opinion:
- **Strictly Opt-In (Decision D10)**: No prompt text leaves the machine without a discrete user action.
- **Configurable Providers**: Supports Anthropic, OpenAI-compatible (including local Ollama / vLLM), and `NullProvider`.
- **System Prompt Guardrails**: Strictly enforces separation of measurement from inference, forbids calling unobserved context waste, enforces relocation over deletion (D8), and requires outcome risk statements.
- **Finding Isolation**: LLM review output is ephemeral and is never written into the canonical `finding` table.

## Surface Layer

> **THE TRAY AND THE WEB DASHBOARD ARE DISPLAY LAYERS. NEITHER CONTAINS ISOLATED FEATURE
> LOGIC, SCHEDULERS OR JOBS. ALL LOGIC AND JOBS (REFRESH SCHEDULING, CLEAN, IMPORT, PAUSE)
> LIVE IN THE SHARED KYBERDASH APPLICATION (THE CLI ENGINE AND THE `kyberdash web` SERVER
> BUILT FROM IT) THAT BOTH SURFACES SHARE. BOTH SURFACES USE ONE DATASTORE (canon.db,
> resolved by `CanonDbPath.Resolve` in `dash/server/KyberDash.Domain/CanonDbPath.cs`) AND ONE API LAYER
> (/api/kyber/*). NO AGENT OR DESIGN MAY VIOLATE THIS.**

The governing rule document is
[`rules/kyberdash-display-layer`](../rules/kyberdash-display-layer.md); the decision is
[ADR 0033](../adr/0033-kyberdash-surfaces-are-display-layers.md); display-layer and
reachability boundaries are enforced by `tests/KyberWeave.RepoPolicy.Tests` and
`dash/scripts/unreachable.mjs`.

Every reporting surface consumes one versioned `ContextReport` produced by `KyberBridgeEngine.GetReport`
(`dash/server/KyberDash.Application/KyberBridgeEngine.cs`). The CLI prints it (`kyberdash report`), the REST API
serves it at `GET /api/kyber/report`, and the tray renders the same document fetched over
loopback — report, API and tray agree because they share one builder, not because a test
compares three implementations (design D2, Requirement 11.14;
`dash/server.tests/KyberDash.Presentation.Tests/MinimalApiEndpointTests.cs` verifies report/server parity).

The builder reads only what the shared projection derived. The latest-session section reads
the materialized columns (`summary_json` and the columns the report consumes) instead of
the payload blob — the report response is unchanged, and the tray's `/api/kyber/report`
endpoint no longer reaches a full payload read — so a measurable session shows
measured latest-turn context while a truly absent context keeps the honest
"harness exported no message structure" reason rather than a fabricated figure.
`coverage.harnesses` is selector/navigation metadata required by Requirement 8.8: the
canonical harnesses that have a derived session inside the report's active day window, with
unscoped window counts, stable under harness selection. Findings, dimensions, latest session,
and cost remain scoped to the selected harness and window — the inventory is how you
navigate, not a second analytic report.

In a release, `DashEndpointMappings` (`dash/server/KyberDash.Api/Endpoints/DashEndpointMappings.cs`) serves the SPA from the
`KyberDash.Api.web.json` embedded resource (`dash/dist-sea/web.json`, packed from `dash/dist/dash`
by `dash/scripts/pack-sea-web.mjs`); in a source checkout it serves `dash/dist/dash` when present.
`KYBERDASH_DASH_DIR` overrides either source.

`KyberBridgeEngine` (`dash/server/KyberDash.Application/KyberBridgeEngine.cs`) serves `/api/kyber/*` queries over
the relational store (`~/.kyberdash/canon.db`, resolved by `CanonDbPath.Resolve`), checking projection currency
(`CanonSessionProjectorEngine.IsProjectionCurrentForReads`, the write marker and schema version only) before
reading derived summaries. A fixed store
instance (such as from `kyberdash report` or an in-memory store in tests) shares that instance directly.

### Jobs and shared settings (ADR 0033)

The `kyberdash web` server hosts the background work in-process (`dash/server/`). `JobSchedulerService`
(`dash/server/KyberDash.Application/Services/JobSchedulerService.cs`) runs scheduled maintenance (incremental projection, then
the deletion of old text if the operator turned it on) and manual refresh/import/clean triggers, while `OtlpCollectorService`
(`dash/server/KyberDash.Application/Services/OtlpCollectorService.cs`) serves the local OTLP listener unless
`kyberdash web` was started with `--no-otlp`. The `settings.receiverHosted` setting changes only the receiver status that is shown. Exactly one host schedules: `JobsLease` (`~/.kyberdash/jobs.lock`) prevents concurrent
scheduled maintenance across engine instances, reporting `running-elsewhere` if the lock is already held.

**Folder import is opt-in and shared.** `settings.folder_import.scheduled` — off by
default — decides whether a *scheduled* web or tray maintenance pass imports folder sources
(`SettingsService.FolderImportScheduledKey` in `dash/server/KyberDash.Application/Services/SettingsService.cs`). With it on, the tick runs the full
harness-source refresh before the projection; with it off, a tick reads only the plugin-captured
Droid counter pass (see [Where the Factory file rows come from](#where-the-factory-file-rows-come-from)), then runs the
incremental projection. Either way the tick ends with the deletion of old text, if that is turned on. A paused install reads no files on the timer in either case.
The first tick after a deploy also re-reads, once and however old they are, the already-imported sources of the harnesses whose stored rows came from
estimated tokens (`droid`, `cursor` and `warp`, whose registrations carry a bumped parser contract version so their old checkpoints are refused), so the replacement needs no manual
import. A droid, cursor or warp checkpoint at contract "1" whose source key discovery no longer returns (a deleted file, a folder that cannot be listed, or a unit re-keyed to a new key) cannot be re-read, so the re-read instead clears only the token values that version stored as estimates; they read "not measured". Sessions, records, text and harness-reported values stay. A completion marker (the refresh run keyed `kyberdash.no_estimate_reread`) is written only when no source unit failed, so a failed
pass retries on the next tick. A pass in which source units failed is reported as `partial` with `failedUnits`, never as a
clean success: a store constraint failure on one source unit is that unit's problem, and the rest of the import still lands. `POST /api/kyber/import-history`
and `kyberdash kyber import-history` always import, because a person asked for their own history back; they
never read or change the setting.

The seven shared settings live in the `operator_setting_*` tables of `canon.db`
(`SettingsService` in `dash/server/KyberDash.Application/Services/SettingsService.cs`), so all surfaces see one answer: a setting
that was never saved, or a stored number outside its range, reads as its default, a stored value that cannot be read is an error, writes refuse an unrecognised one, and a
wipe-all leaves them alone because they describe how the operator wants the tool to behave,
not the captured data. **Pause** (`settings.jobs.paused`) stops the timer reading harness files and makes the host decline
`POST /api/kyber/refresh`. Import and clean, the receiver's continued ingest, and the deletion of old
text (if turned on) all continue.

**Deleting old text is the operator's choice.** `textDeletionEnabled` (default off) and
`textRetentionDays` (1 to 3650, default `14`) are one row, `operator_setting_text_retention`, saved
together so a pass never sees a new switch with old days. `TextRetentionStore`
(`dash/server/KyberDash.Data/Repositories/TextRetentionStore.cs`) deletes one session at a time, each in
one transaction. Its first statement marks every record in `record_text_deletion`, but only if the session still has
no record since the cutoff and the write marker is still the one the projection was checked against. The other
statements store each part's size and tokenizer and delete text of marked records only, so without marks nothing goes.
Text is read and measured 100 records at a time before that transaction. Records outside any session have no
projection to protect, so their text goes in transactions of up to 500 records.
`PurgeExpiredContent` reads the setting again before every one of these and stops when it changed. It records its
cutoff only when the store lists no idle session and no old record outside a session that still holds text. The write that
records it checks again, inside its own transaction, that the setting still stands and that no record was stored since.

**A session without its text keeps its projection.** Findings and context figures are worked out from the text.
`BuildProjectionPlan` therefore skips a session whose records are all marked, also in a pass that rebuilds every
other session. Each mark keeps how many records the session had, so a session that lost a record since is not skipped.
`ClearEstimatedRecordTokens` raises that number, so sessions whose estimates were removed are not skipped either.
`RebuildPlannedSessions` reads the marks again after the records, because another process can delete text after the
pass was planned. The mark goes with its record, so an import that replaces the records makes the session rebuild from
the restored text. When a session with marks does rebuild, `TextDeletion.JoinFindings` keeps its stored findings unless
their evidence left the session, a record shows the tool or skill in use, or the conversation names the tool. It adds new ones, except from
`dormant-tool-schema` and `inactive-skill-reference`. `compaction-hazard` and `unbounded-delegation` read only figures
that stay, so those are worked out again.

**The dashboard port is a persisted setting, not a fallback.** `settings.dashboard.port`
(default `4747`) is what `kyberdash web` binds unless that run passed an explicit `--port`
or has `KYBER_DASH_PORT` set. Either wins for the run only and is never stored. Saving the setting never rebinds the
running server; the next startup takes the persisted value. When the configured port is
taken, `kyberdash web` fails (`SocketException` on bind) and exits rather than sliding onto
a random port — a silent move would strand the tray, which attaches
by the configured URL, and every bookmark aimed at it. The bind, the `server.json` attach
point, and the listening line all happen only after a successful bind, so a refused start
publishes nothing for a tray to chase.

#### Post-run transcript synchronization and in-process maintenance (ADR 0038)

`JobSchedulerService` (`dash/server/KyberDash.Application/Services/JobSchedulerService.cs`) hosts scheduled maintenance inside
`kyberdash web` under an exclusive `JobsLease` (`jobs.lock`). Combined with `TranscriptReaderRepository`
(`ReadClaudeTurns`, `ReadCodexTurns`), it synchronizes on-disk transcript deltas against session
telemetry while yielding if another command holds the lease ([ADR 0033](../adr/0033-kyberdash-surfaces-are-display-layers.md)).

### Bounded process launches and spawn audit (ADR 0047)

With the C# cutover, `JobSchedulerService` (scheduled maintenance under `JobsLease`) and `OtlpCollectorService`
(loopback OTLP/HTTP receiver) run in-process inside `kyberdash web`, eliminating Node worker and
receiver child spawns ([ADR 0047](../adr/0047-kyberdash-self-spawns-through-one-guarded-chokepoint.md)).

- **Allow-listed C# spawns (`ProcessSpawnSitesTests`):** The remaining OS spawns — the browser
  opener (`Program.RunDetached`, 5 s timeout via `ProcessRunner.Run`), tray codesign/app helpers
  (`TrayMenubarInstaller`, bounded timeouts via `ProcessRunner.Run`), and detached engine handoff (`Program.TrySpawnDetachedEngine`,
  bounded to one instance by `EngineOwner` on `engine.sock`) — must all be declared with explicit
  bounds in `tests/KyberWeave.RepoPolicy.Tests/Fixtures/spawn-sites-allowlist.json`.
- **JS/Playwright isolation:** `dash/` UI and Playwright runs use
  `dash/playwright.isolated.config.ts` (`harness-collection.spec.ts`, `workers: 1`), and the spec
  boots and tears down its own C# engine.
- **No wrapper and no process cap any more:** `scripts/proc-guard.sh`, the absolute process-cap
  watchdog, and the JS process ledger it worked with (`dash/tests/setup/process-ledger.ts`) were
  retired with the Node engine, once nothing under `dash/server/` spawned recursive `job` or
  `receiver` children, and the retired engine is no longer kept in the tree. Commands run directly,
  and the static allow-list above is the bound on the process sites that remain. The retired guard's
  residuals are recorded at
  [the archived spawn-guard residuals todo](../archive/todo/kyberdash-spawn-guard-residuals.md).

**.NET side of the audit.** The .NET project runs the same kind of audit over the `tests/` projects,
`dash/server.tests`, `src/`, and `dash/server/`, and its product process starts carry their own timeouts. The bounds and the one
deliberate exception (`ProcessRunner.RunInteractive`, unbounded by design) are in the
[test standard](../standards/test/test.standards.md#tests-that-start-processes).

### Web Dashboard (dash/web/)

The React web dashboard provides progressive-disclosure views matching the 6-level spine.
Top navigation carries **Context Doctor**, **Sessions**, **Compare**, **Quarantine** and
**Problems**. It is the only navigation surface: the whole left rail and the mobile
hamburger/toggle that opened it were removed, so nothing duplicates a tab and the main
content column takes the full width of the shell.

The header's **Harness:** strip is the single main harness selector. It scopes **Sessions**
and **Context Doctor** together and narrows whichever of those two pages is open in place,
rather than navigating away from the page you are reading. Its entries are the harness
summaries the store reports (`GET /api/kyber/harnesses`) plus an **All Harnesses** all-scope
entry; a selected harness with no sessions keeps its selection and shows the scoped empty
state rather than falling back to All. **Compare** deliberately sits outside that scope and
keeps its own per-side harness filters, so narrowing a page's scope never touches the A/B
selectors.

The top-right **Status** and **Maintenance** buttons open mutually exclusive right-side
panels — opening one closes the other, so only one is on screen at a time. **Status** is
read-only: it renders the ingest coverage payload from `GET /api/kyber/coverage` (refresh
window, per-source ingest activity, per-reason quarantine counts, checkpoint statuses), with
close and retry controls that re-read the same route; it starts no job and writes nothing.
**Maintenance** holds every operator action, each an `/api/kyber/*` call: pause/resume,
manual refresh, folder import, the shared settings, the public model list
refresh, and the confirmed wipe with its optional import window. Neither coverage nor
maintenance is embedded in Context Doctor any more, and neither panel adds engine behaviour —
both ask the same routes the tray already asks
([ADR 0033](../adr/0033-kyberdash-surfaces-are-display-layers.md)).

The individual views:

- **`ContextDoctor.tsx`**: Findings and recommendations — the ranked headline findings and
  the full workspace findings browser. Scoped by the shared harness selector with optional
  session narrowing; drilling harness → run → execution → turn →
  context item, and into a finding, is unchanged.
- **`Sessions.tsx`**: Top-navigation destination wrapping `ContextExplorer` (ASAD +
  timeline); not a Context tab, and scoped by the same harness selector as Context Doctor.
  Its section **4 · Skills** shows listed and invoked skills per session and per row
  ([skills view contract](#skills-view-contract)); the Execution Timeline is section
  **5 · Execution Timeline**.
  A session row's title is `<agent> · <session name>` (`formatSessionTitle`,
  `dash/web/src/lib/labels.ts`). The agent is the recorded agent identity, omitted when it only
  repeats the harness. The session name is the stored label when it is a human title, else the
  session id when the harness chose a readable one. With neither part the title is
  `<Harness> session`. GenAI span names (`chat gpt-4o-mini`, `invoke_agent architect`,
  `execute_tool view`) are operations and are never shown as a title.
- **`HarnessDetail.tsx`**: Per-harness rollups, coverage indicators, labelled grouping basis, and run browser.
- **`RunDetail.tsx`**: Multi-agent run topology, execution tree, run scorecard, and grouping label.
- **`FindingDetail.tsx`**: In-depth finding view with evidence table, confidence basis, risk caveats, and calibration summary.
- **`CompareRuns.tsx`**: Phase-aligned run diffing with outcome regression guards, reached
  from the top navigation. Run A and Run B both begin at
  **Select a run** unless the route supplies explicit `a`/`b` deep-link ids; kyberdash fetches
  comparison data only after two distinct ids are chosen. Each selector carries an independent
  harness filter (`All harnesses` plus observed canonical ids), unaffected by the shared
  selector, that narrows the newest-first inventory without inferring subagent role from id,
  label, or size — harness filtering excludes a harness such as ZCode only when the user selects
  it, not because kyberdash classifies parent vs subagent runs. Options render
  as ISO date (or `date unknown`), harness, measured turn count (or `turns unknown`), then
  human label plus a shortened distinguishing id; the full run id remains the option value.
  Unavailable turn totals, token delta, and recommendation history render as `—` with the API
  reason, never as numeric zero or a threshold such as `0 / 5`.
- **`ContextInspector.tsx`**: Full unclipped context viewer with part tabs and copy-out protocol.
- **`ContextReviewPanel.tsx`**: Opt-in LLM review console with credential safety.
- **`ScorecardMatrix.tsx`**: Cross-harness six-dimension matrix on Context Doctor.
- **`SettingsDrawer.tsx`** (`dash/web/src/components/settings/`): Header **Settings** button opens a slide-out over the shared `SlideOutDrawer` shell. It lists each harness (`HarnessCollectionList.tsx`) with its collection state from `GET /api/kyber/capture`, previews every switch as a dry run before **Confirm**, and carries the OTLP receiver switch. Display only: every state shown is the server's report and every change is an `/api/kyber/*` call ([runbook](runbook.md#harness-opentelemetry-capture)).

The workspace findings browser pages on what the **server** served, not on what is painted:
the next offset is the extent of the contiguous run of the scope's stored pages that starts at
offset 0, walked in offset order, so a page whose first row repeats its predecessor's last row
does not re-request a row already fetched. A page stored beyond a gap is not counted until that
gap is refetched, and a page that serves zero rows ends the run — neither advances the offset, so
paging past them would skip rows the server never served. Each stored page keeps the envelope it
was served under, and a `total` that moves
invalidates the scope's pages and restarts the offset at 0 — a ranking that has been rebuilt
underneath rows already on screen cannot be re-ranked into place. Consequently a failed page
never rewrites a count: the heading, the detector chips and the suppression banner keep the last
successful envelope, the failure renders as an inline retryable banner above the retained rows
rather than the no-rows panel, and while the envelope is unavailable the suppression count is
stated in words as unknown, never as `0` ([honest unobservability](../rules/honest-unobservability.md)).

### Harness OpenTelemetry capture (ADR 0031)

Capture configuration and status routes run through `DashEndpointMappings` (`GET|POST /api/kyber/capture`)
and `kyberdash kyber capture` (`dash/server/KyberDash.Cli/Program.cs`), keeping `dash/web/` a pure display
layer over HTTP. Factory hook mapping (`FactoryHookMapper` / `FactoryKeys`) and OpenCode envelope
normalization (`CanonAdapters`) are tested in C# (`dash/server.tests/`). On the web UI
client side, `readHarness` (`dash/web/src/lib/kyberApi.ts`) falls back cleanly for unknown harness
modes without coupling UI rendering to backend capture internals.

**Kilo Code is not a key writer, by decision** (ADR 0031, 2026-10-21 amendments): its row is a
file plugin, switched from Settings or the CLI as above. Kilo
has no config key that turns on local telemetry export: `OTEL_EXPORTER_OTLP_ENDPOINT` is
environment-only and no config field sets it, while the one on/off key,
`experimental.openTelemetry`, gates Kilo's PostHog product analytics. Writing that key would breach
decision 1's "only the keys that enable telemetry export" and could re-enable vendor analytics for
an owner who opted out. Install detection probes three traces — the config directory
`<home>/.config/kilo`, the shared-runtime database `<home>/.local/share/kilo/kilo.db`, and the VS
Code Stable globalStorage directory `kilocode.kilo-code` (win32 under the application-data root,
darwin under `~/Library/Application Support`, linux under `~/.config`, through the same platform
seam Copilot's settings paths use) — and its single manual step, `kilo-folder-import`, carries no
`env` because a folder import is a setting or a command rather than a variable. Only those three
paths count as detected; VS Code Insiders, JetBrains and a Windows `%APPDATA%` Kilo config are not
probed. The `statusLines` are fixed facts and never echo text the owner wrote in `kilo.jsonc`.

### Turn inspection numbering and resolution contracts (issue #184)

The turn inspection drawer and turn-content endpoints follow explicit numbering and resolution conventions:
- **0-based transport and 1-based display:** URL routes, router state, and API payloads carry 0-based `turnIndex` (`/api/kyber/session/:id/turn/:index/content`), matching payload `turns[].index`. All user-facing interfaces render 1-based display labels (`Turn #N`), converted strictly at the presentation click boundary. Engine `TurnPressure.index` preserves its documented 1-based contract.
- **Strict resolver:** `KyberBridgeEngine.GetTurnContent` strictly resolves 0-based index or positional matches (and legacy `turn - 1` rows). Out-of-bounds indices return HTTP 404 rather than falling back to neighbouring turns.
- **Diagnosable empty state:** The turn content pane distinguishes an existing turn with no recorded content (`200 OK` with empty content parts, disclosing `spanId` and 0-based `turnIndex`) from an invalid or nonexistent turn (`404 Not Found`).
- **Measured inspector figures:** Turn inspector headers display measured per-turn token figures only, never figures derived from text length. Unmeasured values render honest not-measured treatments per [honest unobservability](../rules/honest-unobservability.md).

#### Ordered, API-seen turn context

Selecting a turn opens the whole-turn view over `GET /api/kyber/session/:id/turn/:index/content`,
whose explicit `?full=true` path is lossless: no default-budget truncation and no large-number
sentinel. The restored C# route serves the byte-budgeted parts alone — the web parser builds the
blocks, part labels, and assembled text from them, so the shared-context and recurrence handling
below stays ready for those optional type fields while the route serves neither. Blocks and parts
render in API order, every part included — unknown kinds and zero-token
blocks among them — with exact truncation notices when a budget applied.

- **Order is the API's, not the parser's.** `parseReadableXmlChunks` and the formatted view
  preserve every occurrence in source order with its exact inner bytes. Nothing is deduplicated,
  reordered, or re-serialized between the endpoint and the DOM.
- **Turn-indexed repeats stay repeated.** Shared context carries every captured occurrence, and
  `resolveSharedDisplay` suppresses only what the selected turn already renders in its own
  blocks. Overlap pairs off by source turn index **with multiplicity**, never by span id or text
  globally, so identical text from distinct earlier spans remains visible and copyable. An
  earlier-turn occurrence is a distinct API-seen occurrence even when it shares text and span id
  with the selected turn.
- **Session-scope prompts are distinguished.** Provenance comes from the server's `turnIndex`
  alone: a shared-context card reads `Turn N` when the part carries one and `Session scope` when
  it does not, never inferred from text or span id. Entries without a `turnIndex` are never
  suppressed — absent is not a turn and must not be guessed as one.
- **Formatted tag recognition preserves literal angle-bracket expressions.** A generic XML-like
  name counts as structural only with a matching open/close pair or as self-closing. An unclosed
  open folds only for the known Copilot/harness wrapper allowlist
  (`READABLE_XML_UNCLOSED_ALLOWLIST`, stored lowercase so unclosed camel/upper variants still
  fold), so any other unclosed name — `List<string>`, `<void>`, or an `if (a<b && c>d)`
  comparison whose `&&` is not a plausible attribute name — stays literal and cannot swallow a
  later real section. Stray `<`, `>`, `<>`, `< 3`, and denylisted HTML-active tags stay literal
  text, and whitespace-only inter-section chunks survive with every code point intact so section
  boundaries and order read truthfully.
- **Raw and Copy stay exact.** The formatted view is a display transform; the Raw toggle and
  every Copy path (Copy Turn covers shared context, all blocks, and orphaned parts) return the
  exact original source bytes. Nested JSON strings expand in the formatted view only, to a bounded
  10 layers, leaving the tail visible as an escaped string. No view claims cache attribution for
  an individual block: recurrence badges are text-labelled against earlier captured turns, and
  measured per-turn fresh/cache-read/cache-creation totals stay separate from the blocks.

### Backend REST API Contract (dash/server/KyberDash.Api/Endpoints/DashEndpointMappings.cs)

The web dashboard server wires HTTP requests directly to `KyberBridgeEngine`:

| Endpoint | Method | Response Schema | Description |
|---|---|---|---|
| `/api/kyber/harnesses` | `GET` | `{ harnesses: HarnessRollupRow[] }` | List harness rollups with 6-dimension availability. Each row carries its display-level `family`, the verbatim rollup `noDataReason` for zero-data harnesses, and a `source_checkpoint` summary (`ok` / `partial` / `failed` / `unavailable` counts). |
| `/api/kyber/harness/:id` | `GET` | `HarnessRollupRow` | Detail for a single harness including coverage metrics. |
| `/api/kyber/runs` | `GET` | `{ runs: RunRow[] }` | List runs newest-first; supports `?harness=`. Each row carries `started`, `harness`, measured `turnCount` when derivable, and optional `label` for Compare inventory labels. |
| `/api/kyber/run/:id` | `GET` | `{ run, executionTree, executions, findings, turns, scorecard }` | Complete run detail with parent/child execution tree, executions enriched with `turnCount` and `costUsd`, `turns` list (`RunTurnRow[]` with model, tokens, pressure, `cacheHitRatio`, timestamp, and per-turn `costUsd`), and run-scoped `scorecard` (`RunScorecard`). |
| `/api/kyber/sessions` | `GET` | `{ sessions: SessionSummary[], total, page, limit }` | Paged roots, 100 per page by default (`limit` clamp 1..100); supports `?page=`, `?limit=`, `?harness=` and `?q=` (case-insensitive substring over label and session id, with `%`, `_` and `\` matched literally). Each root carries its first 25 subagents and a `subagentTotal`. Root resolution, filtering, search, ordering (`started_at_utc` descending, then session id) and the `COUNT(*)` total run in SQL; only the page is priced. |
| `/api/kyber/session/:id` | `GET` | 404 | **Retired.** The monolithic session payload is gone; the session view reads one route per section (below). The report prices its window with one keyed batched read and the run page reads turn figures. |
| `/api/kyber/session/:id/summary` | `GET` | Widened bounded session summary | The header strip, banners and overview strip source: identity fields plus `span_count`, `request_count`, cost blocks by basis and model, `costBasisMismatch`, reconciliation totals, `problems_count`, tool counts (`tools_offered_count`, `tools_invoked_count`, `unused_tools_count`), `skills_count` (plus `summary.skills_invoked` when skills were invoked, and `summary.skills_listed` — the distinct listed names in listing order, absent when no listing was stored), aux-call fields and schema waste fields. 404 for an unknown id; no run or execution linkage, deliberately. |
| `/api/kyber/session/:id/charts` | `GET` | `{ sessionId, turns, context, total, limit, offset, page, order }` | Whole-session `turns` array for the spend curve plus `context` (`measurable`, `contextLimit` (the size of the fullest turn; each turn's `headroom` and `pressure` use that turn's own size), `contextLimitSource`, `residualTotal`, `measuredInputTotal`, `maxBucketTokens`, `freshJumpFactor`, `accumulationRate`, `observedBuckets`, `observedServers`, `derivedCounts`, `flaggedTurns`, `unmeasuredTurns`, `first`, `last`, tokenizer labels, `missingBuckets`/`residualReasons` from `CanonSynth.MeasurabilityFor`, and server-paged/sorted `context.turns` preserving 1-based `index = turn.Position + 1`). Accepts `?page=&limit=&order=` (`25`/`50`/`100`, `desc`/`asc`, defaults `25`, `desc`; HTTP `400` `{"error": "..."}` on invalid values) and emits top-level `total`, `limit`, `offset`, `page`, `order` on both measurable and unmeasurable responses. |
| `/api/kyber/session/:id/tools` | `GET` | `{ tools, data, total, page, limit, offset, order, aggregate }` | Ranked tool rows (never-invoked included and flagged), sorted by `TotalSchemaCost` then `Invocations` (`DESC`/`ASC`, tiebreak `name ASC`) and paged (`limit` `25`/`50`/`100`, default `25`; `order` `desc`/`asc`, default `desc`), with the page-independent `aggregate` (`measurable` / `reason`, `maxCost`, `residentCostTotal`, `invocationCount`, `unusedCount`, `unusedRange`, `byServer`, `definitionsSpanId`) priced over every row before paging. |
| `/api/kyber/session/:id/servers` | `GET` | `{ servers, data, total, page, limit, offset, order }` | Server rollup rows, sorted by `UnusedCost` then `total_schema_cost` then `invocations` (`DESC`/`ASC`, tiebreak `server ASC`) and paged (`25`/`50`/`100`, default `25`; `order` `desc`/`asc`, default `desc`). |
| `/api/kyber/session/:id/skills` | `GET` | `{ rows, total, page, limit, offset, order, listed_count?, listed_uninvoked_count? }` (plus `{ availability: 'not_measurable', reason }` when unmeasured, with `rows: []`, `total: 0`) | Skill rows, sorted by `invocations` (`DESC`/`ASC`, tiebreak `name ASC`) and paged (`25`/`50`/`100`, default `25`; `order` `desc`/`asc`, default `desc`); adds the whole-block `{availability: 'not_measurable', reason}` verdict with `rows: []`, `total: 0` when neither side is measured. `listed_count` and `listed_uninvoked_count` are whole-list figures over the unpaged list, absent when no listing was stored ([skills view contract](#skills-view-contract)). |
| `/api/kyber/session/:id/kw-skills` | `GET` | `{ rows, total, limit, offset, page, order }` | KW skill loads, sorted by `started_at_utc, tc.rowid` (`DESC`/`ASC`, default `desc`) and paged (`25`/`50`/`100`, default `25`); 404 for an unknown session. A row is `{ skill: string\|null, agent: string\|null, session_id, span_id, loaded_at: string\|null }`. The web shows it as its own `KW skills` section right after Skills, apart from harness skills ([KW skill loads](#kw-skill-loads)). |
| `/api/kyber/session/:id/requests` | `GET` | `{ requests, data, total, page, limit, offset, order }` | Request rows (`request`, `timestamp`, `turns`, `model`, `prompt` preview), sorted by `position` (`DESC`/`ASC`, default `desc`) and paged (`25`/`50`/`100`, default `25`). Prompt previews are read for the page's spans only. |
| `/api/kyber/session/:id/reconciliation` | `GET` | `{ reconciliation, data, total, page, limit, offset, order }` | Reconciliation rows (today's snake-case fields, null-match rows omitted as before), sorted by `position` (`DESC`/`ASC`, default `desc`) and paged (`25`/`50`/`100`, default `25`). |
| `/api/kyber/session/:id/problems` | `GET` | `{ problems, data, total, page, limit, offset, order }` | Problem rows joining `ingest_problem_timestamp`, sorting non-null timestamps first (`DESC`/`ASC`, default `desc`) then null timestamps (`problem_id` tiebreak) identically in SQLite and `InMemoryRelationalStore`, paged (`25`/`50`/`100`, default `25`). |
| `/api/kyber/session/:id/subagents` | `GET` | `{ subagents, data, total, page, limit, offset }` | One root's subagent rows, 25 per page. |
| `/api/kyber/session/:id/timeline` | `GET` | `{ nodes, total, page, limit, offset, order, bounds }` | One tree level's nodes (today's node fields without `children`, plus `childCount`), each carrying its record operation `op` (`llm.invoke`, `tool.invoke`, `agent.invoke`, `unspecified`; `null` on a synthetic container) alongside the OTLP span `kind`, sorted by `StartMs DESC/ASC, SpanId ASC` (default `desc`) and paged (`25`/`50`/`100`, default `25`), with the whole tree's `bounds`. `parent` omitted answers the top level; otherwise the URL-decoded node id — synthetic `(auxiliary)` and `(orphan:…)` ids included. |
| `/api/kyber/session/:id/turn/:index` | `GET` | Bounded per-turn figures with context | One turn's figures served from a single `session_turn` row — 404 for an unknown turn under the strict 0-based identity lookup — plus that turn's `context` buckets. The turn page's counters and the drawer drill-down read kilobytes here instead of the whole payload (up to 10,933 turns) they once fetched for one row's counters. |
| `/api/kyber/timeline` | `GET` | Session timeline | The global timeline, built from the session's content-free record metadata; unchanged by the section split. |
| `/api/kyber/session/:id/content` | `GET` | `SessionContent` | Full canonical content for an inspected session part. |
| `/api/kyber/session/{sessionKey}/stored-fields` | `GET` | `StoredFieldsInventoryView` (`sessionKey`, `tables[]` of `{ tableName, columnNames, rows, missingParentKeys }`) | Content-free inventory of every applicable `RelationalSchemaCatalog` table for one session: every reachable column labeled `table.column`, absent optional rows listed in `missingParentKeys` as not reported (never `0` or `""`); 404 when the session is unknown; never `/api/sessions/...`. No row values cross on this route ([analytics read path, error envelope, and stored-fields surface](#analytics-read-path-error-envelope-and-stored-fields-surface)). |
| `/api/kyber/session/{sessionKey}/stored-fields/{table}` | `GET` | `{ entries, data, total, page, limit }` | That catalog table's rows, one SQL-limited page of 25; `table` must be one the inventory lists, else 404. Rows load only when the viewer opens the table. |
| `/api/kyber/session/:id/turn/:index/content` | `GET` | `TurnContentResult` | Byte-budgeted turn content for a specific turn ([ADR 0014](../adr/0014-unclipped-turn-inspection-and-copy-out-protocol.md)). Uses 0-based `:index`; strict resolution returns 404 for out-of-bounds turn indices, and 200 with empty parts when the turn exists but recorded no content. `?full=true` is the explicit lossless path — no default-budget truncation, no large-number sentinel — backing the whole-turn inspector. The route serves the scoped parts alone — `{spanId, part, text, tokens?, server?, resident?, truncated?}` per part — plus `spanId`, `model?` (omitted when the turn recorded none), `rawPacket: { spanAttributesPath: /api/kyber/span/{spanId}/attributes }`, and the legacy `content`/`turn`/`budget`/`totalBytes` fields; `truncated` is true only when the budgeted parts read left at least one scoped part behind (decided by the content-free `TurnContentPartCount` read), never on `?full=true`. Blocks, part labels, and assembled text are built by the web parser from the served parts, so no text is duplicated on the wire ([ordered, API-seen turn context](#ordered-api-seen-turn-context)). The route also serves the turn's `skills` entry — `{ listed: [{ name }], invoked: [name] }`, with either side or the whole entry possibly `{ availability: 'not_measurable', reason }` and `[]` a measured none — from the turn-scoped `SessionTurnSkillFigure` read; the turn page renders it in `TurnSkillsPanel`. The retired TypeScript server's recurrence annotations, `sharedContext`, `parentSpanId`, and `interactionPath` are not restored: each stays optional in the web type and the views render without it ([skills view contract](#skills-view-contract)). |
| `/api/kyber/findings` | `GET` | `{ findings: Finding[], total, limit, offset, detectorCounts, unknownWindowSessions }` | Ranked findings; supports `?runId=`, `?sessionId=`, `?harness=`, `?detector=`, `?limit=`, `?offset=`. `total` describes the narrowed set; `detectorCounts` cover the run/session/harness scope ignoring paging and the detector filter so filter chips never evaporate; `unknownWindowSessions` counts sessions with an unreported context window in scope. |
| `/api/kyber/finding/:id` | `GET` | `Finding` | Single finding detail with evidence rows and risk caveats. |
| `/api/kyber/predictions` | `GET`, `POST` | `{ predictions: Prediction[] }` | Query or record prediction calibration entries. |
| `/api/kyber/calibration` | `GET` | `CalibrationSummary` | Calibration curve and scoring summary. |
| `/api/kyber/compare` | `GET` | `ComparisonTableResult` | Cross-harness comparison matrix. |
| `/api/kyber/compare/runs` | `GET` | `RunComparisonResult` | Phase-aligned comparison between two runs. Requires `?runA=` and `?runB=` (aliases `a`, `b`). Loads turns through canonical share resolution and `llm.invoke` dedupe as above. Response includes phase-aligned `pairs`, per-run sides with optional `availability`/`metricsReason`, aggregate `totals` with `availability: 'measured' \| 'unavailable'` (token delta exists only when both runs resolve comparable turns), and a `verdict` with `historyAvailability`, `canPromote`, and `completedPairCount` present only when history was explicitly measured. The public route never treats a query parameter as store-backed recommendation history. |
| `/api/kyber/review` | `POST` | `ReviewResponse` | Opt-in LLM context review invocation (D10). |
| `/api/kyber/review/status` | `GET` | `{ provider, isConfigured }` | Review provider configuration status. |
| `/api/kyber/quarantine` | `GET` | `{ entries: QuarantineRow[], data: QuarantineRow[], total, page, limit }` | Quarantined spans; supports `?limit=`, `?offset=`, `?page=`. Rows carry `source`, `name`, `timestamp`. The list stays light and never serves payloads. |
| `/api/kyber/quarantine/:spanId` | `GET` | `{ spanId, observedNamespaces, reason, source, name, timestamp, harness, rawPayload, evidenceAvailable }` | One quarantined span's audit row. The engine keeps no packet ([ADR 0035](../adr/0035-kyberdash-quarantine-raw-packet-evidence.md)). 200 for a known id; 404 with `{ error: 'Quarantine entry not found' }` for an unknown one; 404 `{ error: 'Not found' }` for a non-GET method. Every row answers `rawPayload: null, evidenceAvailable: false` — never an invented packet. |
| `/api/kyber/problems` | `GET` | `{ problems: ProblemRow[], data: ProblemRow[], total, page, limit }` | Recorded problems; supports `?limit=`, `?offset=`, `?page=`. Rows carry `session_id`, `harness`, `timestamp`. |
| `/api/kyber/meta` | `GET` | `MetaResult` | Tokenizer configuration, rates, span counts, and sources. |
| `/api/kyber/version` | `GET` | `{ version, apiVersion }` | The engine's version (`KyberDash.Core.DashVersion.Current`: the assembly informational version, from the single `Directory.Build.props` version that the release overrides with `-p:Version`) and the report schema version (`apiVersion`). Store-free on purpose: it never reads `canon.db`, so it stays fast while a projection runs, where `/api/kyber/meta` measured 23 s. The web Settings drawer reads it once on open, with no polling. The tray core fetches it on its existing poll and carries it as `ViewState.kyberdashVersion`, passed through unchanged, or `null` when the fetch fails, so the tray shows `unknown`. Non-GET methods answer 404. |
| `/api/kyber/coverage` | `GET` | `{ refresh, ingest, quarantineByReason, checkpoints }` | Ingest coverage: persisted refresh window (`history_weeks`, null = unknown), per-source ingest activity (`records` counts joined with `ingest_log` sums and `lastReceivedAt`; `{ status: 'unknown' }` when nothing is recorded), per-reason quarantine counts, and `source_checkpoint` statuses (`ok`, `failed`, or `invalidated` after a store upgrade) with the reason a source failed (`lastErrorCode`). |
| `/api/kyber/report` | `GET` | `ContextReport` | The versioned context report for the query scope (`harness`, `session`, `run`, `limit` 1..200 default `50`, `days` positive integer default `7`; HTTP 400 on invalid `days` or `limit`), excluding `gemini` and unprojected sessions and emitting `kyberdashVersion`, `scope`, `coverage` (`storePath`, `harnesses`, `refresh`, `quarantineCount`, `problemCount`, `hints`), `findings`, `harnesses[].dimensions`, `latestSession`, and non-blended `cost[]`; the same document `kyberdash report` prints. |
| `/api/kyber/settings` | `GET`, `PUT` | `SettingsView` | The seven shared settings as JSON booleans and numbers: `folderImportScheduled`, `jobsPaused`, `refreshCadenceMinutes`, `receiverHosted`, `dashboardPort`, `textDeletionEnabled`, `textRetentionDays` ([ADR 0033](../adr/0033-kyberdash-surfaces-are-display-layers.md)). A `PUT` is partial; an unknown key or a value of the wrong type is refused whole (400), leaving every setting as it was. |
| `/api/kyber/jobs` | `GET` | `{ refresh, paused, storeGeneration, hostedElsewhere }` | What the job host is actually doing — state, last success, last failure, next due, whether it is paused, and whether another process holds `jobs.lock`. The flat host status is mapped here once, so both surfaces read the same shape. |
| `/api/kyber/model-catalog` | `GET` | `{ rowCount, lastRefreshAt, unknownModels: [{ harness, model }] }` | The public model list in use ([looked-up size](#looked-up-size)): the models it has a size for, when it was downloaded (`null` while the shipped copy is the one in use, also when an older download is stored), and the models that ran without any known size. Read only; `cache-control: no-store`. |
| `/api/kyber/model-catalog/refresh` | `POST` | `200 { rowCount, lastRefreshAt, vendorsUpdated, vendorsFailed: [{ vendor, reason }], derivedRebuildCount, notRebuiltCount, unknownModels }` · `403 { error }` · `409 { outcome }` · `500 { outcome, reason }` | Downloads the list on request ([ADR 0103](../adr/0103-kyberdash-looks-up-a-context-size-last-in-a-public-model-list.md)). It takes no body. 200 also covers a download that failed: `vendorsFailed` names the list (`litellm`) and one reason (`unreachable`, `timed_out`, `too_large` or `unusable`), and the stored list is as it was. `derivedRebuildCount` is the sessions rebuilt; `notRebuiltCount` is the other changed sessions, which may still show the old size: they could not be rebuilt, their text was deleted, or two tools use their id. 403, before any work, for a request that [may not change anything](#who-may-change-something); 409, before the download, when a job is already running or another process hosts the jobs, and after it when a job started meanwhile (a pause of the jobs does not refuse it: a person asked for it); 500 with an `outcome` only when the job was cancelled. An error of the store answers a plain 500, as on every route, and its cause is in the log. The new list can then already be stored: `/api/kyber/model-catalog` says which one is in use, and the sessions it changes stay queued for the next pass. |
| `/api/kyber/capture` | `GET`, `POST` | `GET`: `{ ok, receiverHosted, jobsPaused, otlpEndpoint, contentCapture, platform, receiver: { hosted, liveness, detail }, harnesses, check, stateDirectory }` · `POST`: `{ ok, receiverHosted }` | Harness OpenTelemetry collection ([ADR 0031](../adr/0031-kyberdash-capture-command-owns-harness-telemetry-keys.md)). `GET` is read-only: per-harness state, install detection, files with expected and present keys, warnings and manual steps. It never probes the receiver: `liveness` is always `unknown`. `POST` takes a JSON object with the boolean `receiverHosted`, the boolean `contentCapture` (the Factory prompt-text consent), or both, and stores them; it ignores any other key and changes no harness config file. 200 result; 400 for an empty or malformed body, a body that names neither, or a value that is not a boolean; 403 for a request that [may not change anything](#who-may-change-something); 413 for a body over 1 MiB. The per-harness enable, disable and dry run that ADR 0031 describes are not in the C# engine: the web Settings drawer still sends `{ action, harness, dryRun }`, with `removeUnreceiptedKeys: true` when it turns a harness off, and then `expectedPreviewEvents` in the confirmed write. That request is answered with 400. |
| `/api/kyber/refresh` | `POST` | `200 { outcome, failedUnits }` · `403 { error }` · `409 { outcome }` · `500 { outcome, reason }` | Run a refresh: the plugin-captured counters, the projection and, if the operator turned it on, the deletion of old text ([§2a](runbook.md#2a-local-harness-source-refresh) of the runbook). It takes no body and imports no folder history. It answers when the refresh has finished: 200 with `succeeded` or `partial`; 403, before any work, for a request that [may not change anything](#who-may-change-something); 409 when the jobs are paused, a job is already running or another process hosts the jobs; 500 when the refresh failed. |
| `/api/kyber/clean` | `POST` | `CleanReport` | User-initiated database clean ([ADR 0032](../adr/0032-kyberdash-user-initiated-clean.md)). Body carries exactly one scope (`all: true` or a non-empty `harnesses` list), explicit `confirm: true`, and the optional `reingestWeeks` window (1–52; absent or null means no re-ingest, which is the default). 200 with the wipe counts and re-ingest summary, whose `failedUnits` counts the sources the import could not read; 400 invalid body/scope; 403 for a request that [may not change anything](#who-may-change-something); 404 non-POST; 409 while another job runs or another process hosts the jobs; 413 body over 1 MiB; 500 bounded failure. |
| `/api/kyber/import-history` | `POST` | `200 { outcome, failedUnits }` · `400 { error }` · `403 { error }` · `409 { outcome }` · `413 { error }` · `500 { outcome, reason }` | One-off folder history import ([§2c](../dash/runbook.md#2c-import-folder-history-kyber-import-history) of the runbook). The **request body** is `{ weeks?, harness? \| harnesses? }`: `weeks` is a whole number from 1 to 52 and defaults to 1, and the singular and plural harness keys are mutually exclusive (either may be omitted, meaning every readable harness). A family name stands for its members with local files. Never reads or changes `settings.folder_import.scheduled`. It answers when the import has finished: 200 with `succeeded` or `partial`; 400 for a payload it cannot read, a window out of range or a harness with no local history; 403, before the body is read, for a request that [may not change anything](#who-may-change-something); 409 when a job is already running or another process hosts the jobs; 413 for a body over 1 MiB; 500 when the import failed. |

All `/api/kyber/*` responses are JSON (`content-type: application/json; charset=utf-8`). Many also send `cache-control: no-store`: every answer built with `DashHttp.NoStoreJson`, which includes a refused or failed job and a failed analytics operation. The plain error envelope (`DashHttp.Error`) and the reads answered through `DashHttp.FromNullableJson`, such as quarantine detail, do not. Unrecognized `/api/kyber/*` routes return HTTP 404 JSON (guaranteed never to fall through to SPA HTML), and so does a method that a route does not serve. `GET /api/kyber/context` and `GET /api/kyber/schema` are gone — deleted with no live caller ([ADR 0041](../adr/0041-kyberdash-retire-legacy-context-schema-routes.md)) — and answer this generic 404 like any unknown path.

#### Who may change something

Every route that changes something, except the three that [receive telemetry](#telemetry-has-its-own-check), asks `DashHttp.IsAllowedMutation` first and answers 403 `{ error }` when one of these is not met:

1. The request comes from this machine.
2. Its `Host` header names this machine: `127.0.0.1`, `localhost` or `[::1]`, with any port. A website can point its own name at 127.0.0.1 (DNS rebinding); the browser then sends that name as the `Host`, and the request is refused.
3. It has no `Origin` header, or the `Origin` is exactly the address the request was sent to: the same scheme, name and port, `http://127.0.0.1:4747` for example. A browser adds `Origin` to every `POST` and `PUT` and names the address the page was loaded from, so a page passes only when it calls the address it came from. In an installed KyberDash that is the page this server serves. Another website, another port on this machine and the origin `null` are refused. The tray, `curl` and the other local programs send no `Origin`.

The routes are refresh, import, clean, capture, settings, predictions, review and the public model list refresh under `/api/kyber/`, and `/v1/admin/pause` and `/v1/admin/resume` on the collector. Pause and resume get no stricter rule of their own. The collector's port serves no page, so a browser can reach them only when the dashboard shares that port, and that page may already wipe the store. The analytics routes take a `POST` but only read, so they do not ask.

The Vite development server is the one other page that passes. It serves the page on port 5173 and hands the page's `/api` calls to this server with both headers as the browser sent them, so they name the same address, port 5173.

Reads are not checked: a `GET` is answered whatever its `Host` says.

##### Telemetry has its own check

`/v1/traces`, `/v1/logs` and `/v1/metrics` add records to the store. They ask `DashHttp.IsAllowedTelemetry` and answer 403 `{ error }` to a request from another machine and to one with an `Origin` header. A browser adds that header to every `POST`, so no page can add records, not even one of a website that points its own name at 127.0.0.1. A tool that exports telemetry sends no `Origin`.

The `Host` is not checked, on purpose: a tool may reach this machine under another name, such as `host.docker.internal` from a container, and a refusal would lose its records.

Two other things limit who can send:

- The server listens on 127.0.0.1 only, so another machine cannot connect.
- The routes accept only JSON and protobuf and answer 415 to anything else.

### Conversational analytics over MCP (`kyberdash mcp`)

**Setup and harness wiring** — client key `kw-dash`, repository `required-servers`, and
user-scope files for every harness — live on [KyberDash MCP (`kw-dash`)](mcp.md). This
section is the **tool contract**. It is not the Kyber-Weave documentation server
([`kw-docs`](../docgraph/mcp-runbook.md)).

An assistant can interrogate the same engine through a read-only MCP surface instead of
the dashboard. `kyberdash mcp` (`McpStdioHost` in `dash/server/KyberDash.Mcp/McpStdioHost.cs`)
speaks MCP stdio and reaches the running engine over
eight additive loopback routes under `/api/kyber/analytics/` (`DashEndpointMappings` in
`dash/server/KyberDash.Api/Endpoints/DashEndpointMappings.cs`). Computation stays in the shared engine service
(`KyberBridgeEngine.ExecuteAnalytics` in `dash/server/KyberDash.Application/KyberBridgeEngine.cs`); the MCP stdio
adapter never opens SQLite and never derives a domain figure. The HTTP routes and the MCP tools
share the same schemas, results, and errors, so identical scoped requests through either path
return identical domain data and measurement/coverage/evidence, apart from transport timing metadata.

The server registers in a client under the MCP configuration key `kw-dash`. Only that key
and the eight tool names changed: the executable and its argv stay `kyberdash mcp`, the
`serverInfo` name the adapter reports stays `kyberdash-analytics`, and the
`analyticsToolNames` symbol keeps its name. There is no alias map — an old tool name is an
unknown tool, not a redirect to its replacement.

| Tool | Route | What it answers |
|---|---|---|
| `dash_list_available_analytics_operations` | `GET /api/kyber/analytics/status` | Connection, analytics contract/catalog identity, available derived capabilities, recorded freshness, and coverage limitations. Callable with no corpus scan, and the only tool that reports `engine_unavailable` with startup guidance when no engine is attached. |
| `dash_list_queryable_metrics_dimensions_limits` | `GET /api/kyber/analytics/catalog` | The authoritative machine-readable vocabulary: entity grains, metric and dimension ids, filter operators, compatible combinations, units, aggregation operators, measurability rules, supported comparison forms, content/retention policy, and every limit below. A mismatched catalog version requires rediscovery. |
| `dash_query_session_cost_tokens_and_duration` | `POST /api/kyber/analytics/query` | Catalog-driven typed aggregates over the session grain with own-session figures (never sums of parent totals that include children). No SQL, expressions, arbitrary columns, filesystem paths, or script execution in inputs. |
| `dash_search_sessions_by_text_and_scope` | `POST /api/kyber/analytics/search-sessions` | Metadata-only search: matches label, agent name, repo, and branch against literal text (max 200 characters — no regex, SQL wildcards, embeddings, or transcript text). Never returns captured text. |
| `dash_read_captured_run_session_or_turn_context` | `POST /api/kyber/analytics/inspect` | One body shared with MCP: `mode: 'manifest' \| 'content'` plus an explicit `target` (`run` / `session` / `turn`); no `includeContent` flag and no extra approval. `manifest` discovers without text bodies — run executions with parent/child/session linkage and `isSubagent`, turn identities, part/block identities with `role` and `origin`; `content` returns `chunks` (`partId`, `blockId`, `sessionId`, `turnIndex`, `spanId`, `origin`, `text`, `byteOffset`, `complete`, `role`, `order`, `resident`) paged by `pagination.nextCursor` / `hasMore`, following continuations to reach all retained context. `limit` (manifest only; default 25, max 100) and `byteLimit` (content only; default and max 16384) bound a page and working memory, never the total retrievable transcript. `coverage.completeness` is `captured_only` with `coverage.gaps` naming what is missing; `representation: 'assembled_turn'` (turn targets only) is a labelled reconstruction, never the exact model input. `run` scope includes child/subagent sessions; `session` scope stays local. Cursors bind target, representation, limits, and projection generation: a reused, tampered, cross-target, or post-purge cursor answers `stale_cursor`; capacity answers `budget_exceeded`; cancellation answers `cancelled`. The historical `includeContent: true` turn/block form and the metadata-only session inspection are retained legacy forms, not the way to retrieve context. A field outside the recognized set for its form answers `invalid_request`, never a silent drop: the manifest/content form allows `mode`, `target`, `representation`, `cursor`, `limit`, `byteLimit`, `scope`; the legacy turn form allows `kind`, `includeContent`, `sessionId`, `turnIndex`, `blockId`, `byteLimit`, `cursor`, `scope`; the legacy session form allows `kind`, `id`, `scope`. Never silently returns a neighboring turn or dumps a whole payload. |
| `dash_list_detected_context_and_tool_problems` | `POST /api/kyber/analytics/findings` | The canonical ranked findings with mechanism, evidence rows, confidence basis, recommendations, risk, and expected improvement. `model_review` prose is never promoted into canonical findings. |
| `dash_compare_metrics_between_two_scopes` | `POST /api/kyber/analytics/compare` | Exactly two explicit run ids, or two query scopes using identical metrics, grain, units, and grouping, reusing run pairing where runs are compared. Reports per-side availability, sample sizes, grouping basis, and confounders. Relative deltas with a zero/missing denominator are unavailable, and no causal or automatic before/after-change claim is made. |
| `dash_get_run_success_or_failure_outcomes` | `POST /api/kyber/analytics/outcomes` | The existing observed outcome signals with status distribution including unavailable and inconclusive, observable denominators, and supporting ids. No success inferred from silence, cost, or speed, and regex corrections or a clean tool exit are never read as proof of task quality. |

Every response uses the versioned common envelope (`contractVersion: 1`): `scope` (echoed
filters, normalized UTC `[from,to)` interval, grouping timezone — unsupported filters are
rejected, never silently dropped), `data` (typed result or null; a measured empty result
is distinguishable from unavailable data), `measurement` (definitions, units,
numerator/denominator for ratios, measured/derived/inferred/unavailable classification,
cost basis and currency partitions — never blended across bases or currencies, no
composite score), `coverage` (candidate, included, and eligible counts, exclusion and
linkage reasons; unknown counts stay null with a reason), `freshness` (generated-at,
engine instance and store/projection generation, last ingest/projection timestamps when
recorded — request time is never substituted), `evidence` (stable session/run/execution/
turn/finding/span references; aggregates carry a bounded deterministic sample with a
contributor count, not an exhaustive claim), `pagination` (deterministic ordering, limit,
cursor or null, truncation flags; totals describe the whole admitted scope), and `error`
(stable code, safe message, hint; never raw DB payloads or credentials). Cursors bind the
contract/catalog version, normalized query, ordering key, engine instance, and projection
generation: a changed projection, replaced server, or changed query rejects the cursor
rather than continuing across a changed snapshot. The HTTP status follows the envelope
error code: 200 when `error` is null; 400 for `invalid_request` and `unsupported_query`;
404 for `not_found`; 409 for `stale_cursor`; 413 for `budget_exceeded`; 503 for
`engine_unavailable`, `incompatible_engine`, and `cancelled`; 500 for `internal_error`
and any code the route does not know.

Bounds are published in the catalog and enforced by schema and engine together — no
silent clamping, sampling, or partial totals. Scope defaults to the previous seven days
on an engine-injected clock; explicit windows run to 365 days. `windowDays` (an integer
from 1 to 365) is the MCP-surface convenience advertised by
`dash_query_session_cost_tokens_and_duration`, `dash_search_sessions_by_text_and_scope`,
`dash_list_detected_context_and_tool_problems`, and
`dash_get_run_success_or_failure_outcomes`: a valid value fills an
absent `scope.from`/`scope.to` pair with a window ending now while an explicit scope
range wins, the key is always stripped before the engine sees it, and a non-integer or
out-of-range value answers `invalid_request` instead of being silently dropped. Row limits default to 25
and cap at 100; at most 8 metrics and 2 grouping dimensions per query. At most 10,000
sessions are admitted per request (candidates are counted to 10,001 first), derived
summaries are scanned in batches of at most 100, a single decoded summary over 256 KiB
and cumulative decoded input over 16 MiB are refused, and budget failure returns no
partial total. The request body cap is 64 KiB, the encoded MCP reply cap is 64 KiB (an
oversized reply becomes a `budget_exceeded` envelope, not a truncation), and each content
page is at most 16 KiB UTF-8 — a page and working-memory bound, not a transcript total
(`byteLimit` caps content pages; `limit` caps manifest rows). Unknown session timestamps are excluded from time-scoped
results and counted, never assigned to today; missing counters exclude that row only
from that metric and appear in its denominator/coverage, and per-session ratios are
never averaged.

Attach-only lifecycle: the adapter discovers the running engine through the
`server.json` receipt in the standard configuration directory (or an explicit
`--server-url`, or `--state-dir` naming another directory holding an existing receipt)
and never launches or stops it — starting `web` can start jobs and a receiver, which a
read-only attachment must not do. Only literal loopback origins are contacted
(`http://127.0.0.1:<port>` or `http://[::1]:<port>`, no userinfo/query/fragment, no
redirects); the explicit URL wins over the receipt, and DNS names or a guessed port
fallback are refused. The analytics contract identity/version and the engine
instance/store-generation identity are verified before any data call; a missing or stale
receipt yields actionable `engine_unavailable` ("run `kyberdash web --no-open`"), and an
unknown analytics contract version yields `incompatible_engine`, never an empty corpus.
Client cancellation aborts active fetches; EOF/SIGTERM drains accepted requests within a
bounded deadline and exits without stopping the shared engine, and a client closing its
read end does not produce an unhandled EPIPE. Stdout carries only JSON-RPC once
connected; logs and diagnostics use stderr. The tool declarations carry
read-only/idempotent/non-destructive/closed-world hints, but allowlisting — not the
annotations — is the enforcement: the adapter can reach only its eight analytics routes
and never passes user-provided URLs or route names to fetch.

The content and outcome caveats of the engine apply unchanged: content coverage is
`captured_only` (retained evidence, never a claim that all provider input was
observed), `assembled_turn` is a labelled reconstruction rather than the exact model
input, deleted text
reads as absent/expired, conflicting or missing outcome signals stay explicit,
and every recommendation traces to stable evidence ids plus the limitations that qualify
it. Lower cost or fewer tokens alone never establish better work. Retrieval never
recaptures or manufactures absent text.

### User-initiated database clean (ADR 0032)

`CleanService.CleanDatabase` (`dash/server/KyberDash.Application/Services/CleanService.cs`) is the single implementation behind `kyberdash kyber clean` and `POST /api/kyber/clean`; a surface asks for it over the API and holds no clean logic of its own. One clean invokes the injected pause/resume ingestion callbacks around the wipe (`PauseForClean` and `ResumeAfterClean` of `OtlpCollectorService` in `dash/server/KyberDash.Application/Services/OtlpCollectorService.cs`), runs as the job host's only job through `IJobSchedulerService.RunAlone` (exit 3 / 409 while another job runs or another process holds `jobs.lock`), wipes the scope, under every name the store uses for its harnesses — records, provenance, and the derived sessions, runs, rollups and findings — re-ingests the scope **only when the caller asked for a window** (`--reingest-weeks <n>`, 1–52; absent means none, which is the default), projects the derived tables (`CanonSessionProjectorEngine.ProjectIncremental`, `CanonRollupsEngine.ProjectRunsAndHarnesses`), and ends its own pause in a `finally`. The collector keeps the clean's pause apart from a person's (`POST /v1/admin/pause` and `/v1/admin/resume`) and takes data only when neither is set, so a clean never ends a pause a person asked for, and a resume asked for during a clean takes effect when the clean ends. Kept in all cases: `ingest_log`, `refresh_run`, the shared settings (`operator_setting_*`), the store's own state (`store_state`, with the clean time in `store_clean_stamp`), `token_cache`, the import checkpoints (`source_checkpoint`), the quarantined spans, the ingest problems, the metric points (`metric_point`), each session's own row (id, title, working directory), and the model-window catalog. Without a clean, text is deleted only if the operator turned that on ([retention policy](runbook.md#4-content-retention-policy)). It stores no raw packet. No backup is taken, by design: the data is ephemeral point-in-time telemetry, re-derivable from source logs except OTLP-collected records, which both confirm surfaces disclose as permanently gone. Nothing re-imports after the clean on its own either: the next scheduled refresh reads folder sources only while `settings.folder_import.scheduled` is `on` ([ADR 0033](../adr/0033-kyberdash-surfaces-are-display-layers.md) decision 6). The deletion of old text never deletes a session or a record. A refresh or an import that reads a file again replaces that file's records with what the file holds now. Only the confirmed clean removes records without reading them back, and only an explicitly requested re-ingest repopulates from source logs.

Coverage after a wipe: `refresh_run` rows older than the last wipe are ignored when coverage is computed. They are audit history of runs whose records are gone, and counting them would claim coverage the store no longer has.

### Browser opener and route admission contracts

When launching the web dashboard (`kyberdash web`) or navigating to a specific view (`--view <path>`), the engine opens the default system browser via `Program.TryOpenBrowser` (`dash/server/KyberDash.Cli/Program.cs`). Defense in depth requires strict URL validation and `ProcessRunner` execution across platforms:

- **Platform browser opener (`ProcessRunner.Run`):** On macOS `TryOpenBrowser` launches `open`, on Linux `xdg-open`, and on Windows `cmd /c start "" <url>`, all with `UseShellExecute = false` and a 5-second timeout via `ProcessRunner.Run`.
- **Loopback origin and view route validation:** Before joining a `--view` path (`JoinViewUrl`) or launching a browser (`TryOpenBrowser`), `MatchesViewPath` and `Program` enforce loopback and route admission rules matching the Rust tray's `open_view_url` / `loopback_origin` (`dash/tray/src-tauri/src/ipc.rs` and `dash/tray/src-tauri/src/api.rs`):
  - HTTP hosts bind strictly to loopback (`127.0.0.1` / `localhost` / `[::1]`).
  - The relative view (`pathname?query`) must match a declared pattern in `Program.ViewPatterns` (`dash/web/src/lib/view-paths.json`) via `MatchesViewPath`.
  - `kyberdash web` refuses any `--view` route that fails `MatchesViewPath` without starting the server or invoking `TryOpenBrowser`.

### The KyberDash Tray (dash/tray/)

> **THE TRAY AND THE WEB DASHBOARD ARE DISPLAY LAYERS. NEITHER CONTAINS ISOLATED FEATURE
> LOGIC, SCHEDULERS OR JOBS. ALL LOGIC AND JOBS (REFRESH SCHEDULING, CLEAN, IMPORT, PAUSE)
> LIVE IN THE SHARED KYBERDASH APPLICATION (THE CLI ENGINE AND THE `kyberdash web` SERVER
> BUILT FROM IT) THAT BOTH SURFACES SHARE. BOTH SURFACES USE ONE DATASTORE (canon.db,
> resolved by `CanonDbPath.Resolve` in `dash/server/KyberDash.Domain/CanonDbPath.cs`) AND ONE API LAYER
> (/api/kyber/*). NO AGENT OR DESIGN MAY VIOLATE THIS.**

The tray is a Tauri 2 app: a Rust shell (`dash/tray/src-tauri/`) plus a React popover UI
(`dash/tray/ui/`). Like the web dashboard it is a display layer over the engine
([ADR 0033](../adr/0033-kyberdash-surfaces-are-display-layers.md)); the Rust core owns
pixels, lifecycle and loopback HTTP, and nothing else. It resolves the `kyberdash` binary
through a validated-path resolution and either **attaches to** the `kyberdash web` server
published in `~/.kyberdash/server.json` (`{ pid, url, apiVersion }`) or, when there is no
compatible one, launches exactly one `kyberdash web --no-open` child of its own
(`dash/tray/src-tauri/src/supervisor.rs`); only a server it launched is one it reaps. A
force-killed or crashed tray reaps nothing, so the tray names itself to that child in
`KYBERDASH_PARENT_PID` and the engine exits when that process does
(`dash/server/KyberDash.Api/ParentProcessWatch.cs`). It
polls the bounded loopback report and `/api/kyber/*` URLs to repaint the popover — a display
poll, not a job cadence — and publishes `ViewState` snapshots through `get_view_state` and
`view-state-changed`.

It holds no scheduler, no refresh worker, no cadence setting, no receiver, and no CLI job
argv: `JobSchedulerService` (`dash/server/KyberDash.Application/Services/JobSchedulerService.cs`) and `OtlpCollectorService`
(`dash/server/KyberDash.Application/Services/OtlpCollectorService.cs`) are hosted by the `kyberdash web` server, and at most one
host schedules because at most one holds `jobs.lock`
([`rules/kyberdash-display-layer`](../rules/kyberdash-display-layer.md)). Its registered
commands are capability-granted and one-for-one with a user gesture or a render request
(`get_view_state`, `refresh_now`, `open_view`, `set_settings`, `set_shared_settings`,
`clean_database`, `import_folder_history`, `quit`, `hide_popover`) alongside the narrow
`core:event:allow-listen`/`core:event:allow-unlisten` grants; the webview holds no network
permission and no analysis logic, and the tray/web TypeScript code contains only UI display components
calling the C# engine over loopback `/api/kyber/*` (`KyberWeave.RepoPolicy.Tests` and `dash/scripts/unreachable.mjs`). The macOS status item is the
KyberDash lightsaber projected as a monochrome template image
(`icons/tray-template.svg`/`.png`).

### macOS tray placement and launchd

On macOS, tray click positions are converted from backing pixels using the status
item window's scale before monitor lookup. Cursor fallback uses the primary display's
scale, matching Tao's global cursor encoding. Work-area bounds and final placement
use logical desktop coordinates, so
moving the card between differently scaled monitors does not apply its previous
monitor's scale to the new position. Negative and zero coordinates remain valid.

On macOS the tray runs as a per-user launchd agent (label `io.github.dpalfery.kyberdash`)
that starts at login and restarts only after an unsuccessful exit
(`KeepAlive { SuccessfulExit = false }`); an intentional **Quit** releases the server and is
not restarted — and it stops collection only when the tray was the process that launched
that server, since an attached server keeps running. If an attached server later dies, the supervisor launches and owns a replacement with the existing backoff. On Windows the tray ships as an NSIS installer and starts at login through a
per-user `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` value
(`dash/tray/src-tauri/src/autostart.rs`). The [runbook](runbook.md) documents running and
deploying it. [ADR 0023](../adr/0023-kyberdash-report-model-and-tray-ownership.md) records
the report model and Rust-side HTTP; its decision 3 — the tray owning the server, the
scheduled refresh and the receiver — is superseded by
[ADR 0033](../adr/0033-kyberdash-surfaces-are-display-layers.md).

### Report parity

The one seam every surface depends on is the `ContextReport` itself. The tray, the web
dashboard, and the CLI render the same document, so parity is structural; CLI and REST `/api/kyber/report`
parity is pinned by `dash/server.tests/KyberDash.Presentation.Tests/MinimalApiEndpointTests.cs` (Requirement 11.14).

### Collector attribution and read-side API projection

The OTLP ingest seam and read-side query engine align raw harness telemetry with both Web Dashboard and Tray UI display contracts:

- **Pi session correlation (`PiAdapter` and `PiSpanMapper`):** Both `PiAdapter.Normalize` (`dash/server/KyberDash.Domain/CanonAdapters.cs`) and `PiSpanMapper.Parse` (`dash/server/KyberDash.Data/Harnesses/Otlp/PiSpanMapper.cs`) fall back to a trimmed non-whitespace `pi.session.id` attribute when standard session keys (`CanonicalSessionId` / `OtlpSpanNative.SessionId`) are absent; whitespace-only values resolve to `null`.
- **Unreported OTLP token counters:** the live receiver stores traces through `CanonIngestPipeline`. A counter-less OTLP span or log writes no `record_token_count` rows; a reported zero stays a zero row; `GET /api/kyber/span/{id}/attributes` returns `tokens: null` when no token row exists and null for an omitted class on a partial record ([Unreported OTLP counters, start times and durations](#unreported-otlp-counters-start-times-and-durations)).
- **OTLP `SkillsInvoked` ingest (`CanonIngestPipeline` and `OtlpLogMapper`):** `CanonIngestPipeline.ToCollectedRecord` and `OtlpLogMapper.ToCollectedRecord` populate `CollectedRecord.SkillsInvoked` from `gen_ai.skill.name`, `skill.name`, `skill_name`, and `kyber.skills.invoked` (scalar string, JSON array string, or string array) plus `Skill`/`skill` tool call argument properties (`skill`, `skill_name`, `name` across `ToolArgumentKeys`) instead of leaving `SkillsInvoked` empty.
- **Web Dashboard session section projections (one route per section):** the retired `GET /api/kyber/session/:id` payload is gone; each section endpoint serves the fields the payload used to carry, from its own purpose-named read ([the read-model register](#the-read-model-register), [ADR 0092](../adr/0092-dashboard-views-load-by-section-and-page.md)). All nine session section routes (`requests`, `reconciliation`, `problems`, `tools`, `servers`, `skills`, `kw-skills`, `timeline`, `charts`) validate `limit` (`25`, `50`, or `100`, default `25`) and `order` (`"desc"` default or `"asc"`) through `DashEndpointMappings.ReadSectionPageWindow` (HTTP `400` `{"error": "..."}` on invalid values). `KyberBridgeEngine.GetSessionSummary` emits the header strip, banners and overview strip; `GetSessionCharts` serves whole-session `turns` alongside `context` whose `context.turns` is paged/sorted on the server while whole-session context aggregates (`first`, `last`, `flaggedTurns`, `residualTotal`, `measuredInputTotal`, `maxBucketTokens`, `observedBuckets`, `observedServers`, `missingBuckets`, `residualReasons`, and tokenizer labels) stay unpaged; `GetSessionTools` / `GetSessionServers` serve sorted/paged ranked tool rows, server rollups and the page-independent aggregate; `GetSessionSkills` / `GetSessionKwSkills` serve sorted/paged skill rows; `GetSessionTimeline` serves one sorted/paged tree level with `childCount` and `bounds`; `GetSessionRequests` / `GetSessionReconciliation` / `GetSessionProblems` serve sorted/paged rows (requests with the page's prompt previews); `GetSessionSubagents` serves subagent pages; and `GetStoredFieldsInventory` / `GetStoredFieldsRows` serve the inventory and the opened table's page.
- **Claude Code transcript parsing (`ClaudeTranscriptMapper`, `ParserContractVersion = "3"`):**
  - `ClaudeTranscriptMapper` (`dash/server/KyberDash.Data/Harnesses/Claude/ClaudeTranscriptMapper.cs`) coalesces streamed assistant lines sharing a non-empty `message.id` across growing usage snapshots (`MergeClaudeGroups` / `IsMatchingClaudeUsage`), retaining the earliest deterministic `RecordId` (keeping `record.span_id` uniqueness and skill extraction intact), accumulating ordered content blocks, keeping the non-empty `Model`, and taking the latest usage counters.
  - `tool_use` blocks emit `ContentBucket.ConversationHistory` `CollectedContentPart` items (`<toolName>` + serialized JSON input measured via `ToolContentMeasurer`) alongside child `tool.invoke` spans.
  - Non-document plain text exceeding `CanonSynth.MaxToolResultBytes` (64 KiB) splits on intact `<system-reminder>...</system-reminder>` boundaries (`ComputeSystemReminderSafeCut` backing up before any unclosed tag) into a `PlainText` prefix plus one `Withheld` (`CollectedWithheldText`) continuation part measuring **only the unretained remainder tail** via `ToolContentMeasurer.Measure` so `AnalyzeContext` never double-counts the first 64 KiB.
  - `compact_boundary` (`type == "system" && subtype == "compact_boundary"`) and `isCompactSummary == true` transitions fold onto the next kept `llm.invoke` turn via `CollectedRecord.AgentInstanceId = "claude:compact_boundary"` (persisted in `record_agent_instance` with zero SQLite schema change).
  - `isSidechain == true`, non-empty `agentId`, or nested `subagents/agent-*.jsonl` files isolate to `${parentSessionId}#agent-{bareId}` (`ResolveSessionId` resolving `parentSessionId` from `line.SessionId` or the directory immediately above `subagents/`). Every turn in such a subagent session also records `CollectedRecord.AgentInstanceId = agent-<bareId>`, taken from the line's `agentId`, the `agent-*.jsonl` file stem, or the `sidechain-<uuid>` run id of an agent-less sidechain, so no id is invented (`ClaudeTranscriptMapper.ResolveSubagentInstanceId`). Main-thread turns carry no instance id, and a `claude:compact_boundary` marker on a turn takes precedence over the subagent id.
  - `HarnessSourceRegistry` bumps Claude's `ParserContractVersion` (`ClaudeTranscriptV3ParserContractVersion = "3"`; version 3 added the subagent instance id) so stale `canon.db` checkpoints re-ingest automatically on refresh, and `RelationalStoreVersions.DetectorVersion` is `9` at `RelationalStoreVersions.SchemaVersion` `30` (`dash/server/KyberDash.Data/Repositories/RelationalStoreVersions.cs`) so projections built under generation 8 and earlier rebuild on upgrade for the tool-input fingerprint change as well as Claude v2 hydration ([Skills view contract, Detector version](#skills-view-contract)).
- **Cumulative Claude context projection and honest omission telemetry (`CanonRecordHydration`, `CanonSessionProjectorEngine`, `KyberBridgeEngine`):**
  - `CanonRecordHydration.Hydrate` surfaces `AgentInstanceId == "claude:compact_boundary"` onto `CanonicalRecord.Raw["claude.compact_boundary"] = true` without emitting synthetic `ContentPart` text.
  - `CanonSessionProjectorEngine.BuildStoredSessionProjection` parses `#agent-` subagent session keys (`IsSubagent = true`, `ParentSessionId` before `#agent-`) while excluding subagent turns from parent context turns, clears cumulative state on `claude.compact_boundary`, and reconstructs multi-turn Claude context (`BuildClaudeContextTurns`) in a linear `O(T)` pass using pre-reduced/pre-counted summary `ContextPart`s (`Derived = true`, `Text = string.Empty`) across `system_prompt`, `instruction_context`, `conversation_history`, and `tool_result_content`, excluding Turn `k`'s own assistant output and thinking from Turn `k`'s input buckets.
  - `KyberBridgeEngine.BuildContextPayload` derives `missingBuckets` and plain-language `residualReasons` from `CanonSynth.MeasurabilityFor(harness)` when transcript-unmeasurable buckets (`system_prompt`, and `tool_definitions` when no schema exists) apply; `ContextCaveat` (`dash/web/src/components/SessionSpendCharts.tsx`) renders those omission explanations and suppresses `heavyDrift` ("proxy is a poor fit") warning copy when omission telemetry explains the residual share.
- **Tray `ContextReport` alignment and windowing (`GET /api/kyber/report`):**
  - `IDashboardQueryService` (`dash/server/KyberDash.Contracts/Services/IDashServices.cs`) and `DashboardQueryService` preserve the 4-argument `GetReport(harness, sessionId, runId, limit)` signature (defaulting `days: 7`) for CLI `ReportService` and test mock compatibility while adding a 5-argument overload `GetReport(harness, sessionId, runId, limit, days)`.
  - `DashEndpointMappings.ReportAsync` (`dash/server/KyberDash.Api/Endpoints/DashEndpointMappings.cs`) trims `harness`/`session`/`run` (normalizing `harness`), clamps `limit` to `1..200` (default `50` when omitted), defaults `?days=` to `7` when omitted entirely, and returns HTTP 400 Bad Request (`"days must be a positive whole number"` / `"limit must be a positive whole number"`) via `DashHttp.OptionalPositiveInt` when `?days=` (or `?limit=`) is provided as blank, whitespace, zero, negative, or non-numeric.
  - `ServiceCollectionExtensions.RegisterEngines` passes `DashOptions.DatabasePath` as `storePath` into `KyberBridgeEngine` (defaulting to `CanonDbPath.Resolve()`), emitted at `coverage.storePath`.
  - `KyberBridgeEngine.GetReport` excludes excluded harnesses (`CanonPricing.CanonicalHarnessId(...) is null`, including `gemini`) and unprojected sessions, scopes sessions/runs/findings to the `days` window, preserves compatibility scalars (`schemaVersion`, `generatedAt`, `storeGeneration`, `sessionCount`, `findingCount`, `harnessCount`), emits `kyberdashVersion`, `scope`, `coverage` (`storePath`, `refresh`, `harnesses`, `quarantineCount`, `problemCount`, `hints`), `findings` (`recoverableTokens`, `view`, `errorBar`, `evidenceIds`), `harnesses[].dimensions` via `CanonRollupsEngine.BuildHarnessScorecard` from `StoredHarnessRollup` or bounded window rollups without N+1 `ReadSessionFigures` scans, `latestSession` (hydrating `ReadSessionFigures` at most once for that single newest session with `latestTurn` buckets, pressure, and residual or honest absent reasons), and non-blended `cost[]`.

## Telemetry Verification and Cross-Harness Parity

To prevent silent collection drops and UI-rendering blind spots across harnesses, KyberDash pairs a sanitized dual Copilot baseline contract (`dash/e2e/copilot-parity-baseline.ts`, `dash/e2e/otel-harness-payloads.ts`) with layer-by-layer parity assertions (`dash/e2e/session-dashboard-assertions.ts`) executed by the isolated Playwright suite `dash/e2e/harness-content-parity.spec.ts`.

### Sanitized dual Copilot baseline contract

- **OTLP `copilot` baseline (`COPILOT_DB_BASELINE_SNAPSHOT` & `buildCopilotBaselineFixture`):** Pins structural counts observed in `canon.db` (`schemaVersion: 30`, `detectorVersion: 8`, `projectionSchemaVersion: 30`) — 100% session/context/schema/token projection, `system_prompt` carry-forward across turns (truncated at 65,536 bytes when oversized), `tool_definitions` rows, `tool.invoke` spans paired to `tool_call` rows, `agent.invoke`, skills, and the `content_part_withheld` path triggered when `OtlpSpanMapperCore` (`BuildCollectedParts` / `BuildToolCall`) marks a JSON payload `IsDocument` (`PlainText = null`, `Withheld` populated). `assertNoRawCanonDbLeak` enforces that no raw prompt, title, transcript text, home path, email, or secret token enters committed fixtures.
- **File-transcript `copilot-cli` contract (`CopilotCliMapper`):** Emits `llm.invoke` per `assistant.message`, child `tool.invoke` records via `CopilotCliMapper.BuildToolInvokeRecord` from journal `toolRequests`, `tool.execution_start`, and `tool.execution_complete` events (`system_prompt`, `conversation_history`, `tool_result_content` with `Withheld` when `IsDocument`), and subagent records from delegation calls.
- **Canonical 25-harness parity matrix (`HARNESS_PARITY_MATRIX`):** Accounts for all `24` `HarnessSourceRegistry` registrations (`18` `LocalFiles`, `3` `OtlpOnly`: `copilot`, `opencode`, `copilot-agent`, `2` `ClassifiedOnly`: `claude-unclassified`, `codex-desktop`, `1` `Unevidenced`: `zcode`) plus OTLP `codex` mapped by `CodexAdapter` (`25` canonical IDs total) and `3` excluded IDs (`windsurf`, `aider`, `gemini`), with `normalizeParityHarnessId` mirroring `CanonPricing.NormalizeHarnessName`. Of those, `22` are HTTP-testable in isolated Playwright (`18` `LocalFiles` + `3` OTLP-distinct `copilot`, `opencode`, `codex` + `1` `Unevidenced` `zcode`).

### Layer-by-layer parity assertions and two-server isolation

`assertHarnessFullContentParity`, `inspectTurnFullContent`, and `classifyParityGap` (`dash/e2e/session-dashboard-assertions.ts`) inspect every layer where content can drop between ingest and screen:

| Layer | API / UI surface verified | Gap & fallback handling |
|---|---|---|
| Collection & API payload | `/api/kyber/sessions`, `/api/kyber/session/:id/summary`, `/requests`, `/tools`, `/turn/:index/content?full=true`, `/span/:id/attributes`, `/content?span=...&full=true`, `/stored-fields`, `/stored-fields/tool_call` | Non-200 responses, missing sessions, or unsupported section page limits (`400`) fail immediately. |
| User requests & tool definitions | `SessionRequestsSection` (`user-requests`, `requests-empty`, `request-row-*`) and `SessionToolsSection` (`tools-ranking-table` -> `tool_definitions` / `tool-definition-unavailable`) | Empty request lists and absent tool schemas emit structured gap annotations when honest; silent UI drops throw. |
| Turn full-content drawer | `SessionChartsSection` (`turn-bar-*` or `context-turn-*`) -> `SessionInspectorDrawer` (`turn-content-full`, `turn-block-*`, `turn-block-*-raw`, `copy-turn-block-*` only when `block.text !== ''`, `turn-block-*-empty` when empty/withheld, `turn-content-empty`, `copy-turn-button`) | When both `turn-spend-not-measurable` and `context-composition-not-measurable`/`empty` render with zero clickable bars, records an `unreachable-drawer` annotation and falls back to timeline `llm.invoke` span inspection. |
| Direct turn detail route | `/session/:id/turn/:index` (`page-turn`, `ContextInspector`, `context-band-*`, `context-content-pane` / `not-measurable-pane` / `empty-content-pane`, `copy-block-button`, `copy-turn-button`) | Verifies `context-band-*` renders only for blocks with content or `notMeasurable.reason`, and checks enabled vs disabled copy state. |
| Timeline `tool.invoke` I/O & stored fields | `SessionTimelineSection` (`timeline-tab-tree` -> one `timeline-node-expand` per ancestor, then `timeline-tab-bars`; `span-inspector`, `drawer-content-*` / `drawer-content-fallback-note` / `drawer-content-empty-note`, `tool-call-view`, `tool-result-view`) and `StoredFieldsPanel` (`stored-fields-table-content_part`, `content_part_text`, `content_part_withheld`, `tool_definition`, `stored-fields-table-toggle-tool_call` -> `stored-field-row-tool_call-*` / `stored-fields-empty-tool_call`) | Inspects tool inputs/results through timeline spans and `StoredFieldsPanel` rather than `ToolInvocationPreview`; reads every page of each timeline level (the reply's `total`), so a span past the first `25` rows is not reported missing, and picks a span the first page of its level can show as the UI target. Emits `stored-field-empty` when `tool_call` has zero rows. A failed content request's `drawer-content-fallback-note` is always a `content-part-drop`. A successful empty answer's `drawer-content-empty-note` is checked against the `tool_call_input_text`, `tool_call_result_text` and `content_part_text` rows (every page): a stored text row for the span stays a `content-part-drop`, and no row is the intrinsic `span-text-not-stored`. Once a span is opened, a drawer that stays on `drawer-content-loading` or renders no content view or note throws naming the session and span; `tool-invocation-absent` is emitted only when the session has no `tool.invoke` or `llm.invoke` span to open. |

In `'annotate-gaps'` mode, `classifyParityGap` permits intrinsic honest-unobservability states (`[Honest unobservability](../rules/honest-unobservability.md)`) and documented `HARNESS_PARITY_MATRIX` gaps as `test.info().annotations`, while throwing `Unannotated content drop` if served content disappears from the UI without a documented gap. `dash/e2e/harness-content-parity.spec.ts` boots two separate `startIsolatedServer` instances (both asserting `server.dbPath !== USER_CANON` and `!server.url.includes(':4747')`): server #1 tests the healthy 21 ingestible harnesses, dual Copilot baseline, and excluded `gemini`; server #2 uses its own `rootDir`, `homeDir`, `stateDir`, and `dbPath` for unreadable SQLite sources (`cursor` `CURSOR_WORKSPACE_UNREADABLE`, `devin` `DEVIN_SESSION_UNREADABLE`, `warp` `SQLITE_SOURCE_UNREADABLE`), `zcode` (`SOURCE_FORMAT_UNEVIDENCED`), and unclaimed/unattributed OTLP telemetry (`unclaimed` quarantine + `OTLP_LOG_UNATTRIBUTED`) so fixed OS SQLite paths under `homeDir` never collide with healthy fixtures.

## Parity suite and C# engine verification (R15)

The C# parity suite in `dash/server.tests/` (`CanonIngestTests.cs`,
`CanonSynthTests.cs`, `CanonAnalysisTests.cs`,
`MinimalApiEndpointTests.cs`, `ApplicationParityTests.cs`, and `CliDispatchTests.cs`)
pins the ported C# pipeline across ingest, storage, synthesis, analysis, findings, pricing, and
REST/MCP endpoints. The measured rationale behind the architecture is preserved in
[`docs/reference/kyberdash-rationale.md`](../reference/kyberdash-rationale.md) (R15.4).

## Related

- [KyberDash runbook](runbook.md) — local development, CLI operations, the tray deployment, and test suites across all surfaces.
- [KyberDash measurable rationale](../reference/kyberdash-rationale.md) — the measured
  failures behind Requirements 4, 5, 6 and the other quantified constraints.
- [ADR 0020](../adr/0020-kyberdash-one-time-fork.md) — the one-time fork and the foundational
  decisions it restates from the archived ADR 0006, with their rejected alternatives.
- [ADR 0007](../adr/0007-kyberdash-agent-session-analysis-integration.md) — Agent Session Analysis
  integration and navigation topology; its dual-database decision is superseded by
  [ADR 0008](../adr/0008-kyberdash-single-canonical-store.md), and its dual Context
  rendering path is amended by
  [ADR 0011](../adr/0011-asad-only-context-view-and-payload-contract.md).
- [ADR 0008](../adr/0008-kyberdash-single-canonical-store.md) — single canonical store with derived sessions.
- [ADR 0009](../adr/0009-multi-signal-ingestion-span-shaped-record.md) — logs enrich one
  span-shaped record; non-model spans and unmatched logs are quarantined.
- [ADR 0010](../adr/0010-keywords-prefix-coverage-and-oov-idf.md) — `keywords` on this
  document are retrieval identity, not body mentions.
- [ADR 0011](../adr/0011-asad-only-context-view-and-payload-contract.md) — ASAD-only Context view and payload contract.
- [ADR 0012](../adr/0012-progressive-disclosure-6-level-diagnostic-spine.md) — progressive disclosure 6-level diagnostic spine, first-class runs, and independent dimension vectors.
- [ADR 0013](../adr/0013-telemetry-grounded-finding-contracts-and-waste-ranking.md) — telemetry-grounded finding contracts, waste ranking formula, and relocation discipline.
- [ADR 0014](../adr/0014-unclipped-turn-inspection-and-copy-out-protocol.md) — unclipped turn context inspection and copy-out protocol.
- [ADR 0015](../adr/0015-opt-in-llm-context-review-seam.md) — opt-in LLM context review seam and finding isolation.
- [ADR 0016](../adr/0016-kyberdash-harness-source-refresh.md) — harness-source jobs, split client identity, schema-11 checkpoints, and the refresh lifecycle.
- [ADR 0018](../adr/0018-kyberdash-content-retention-purge.md) — stored content, and the operator's setting that deletes old text.
- [ADR 0038](../adr/0038-post-run-transcript-sync-subagent-hierarchy.md) — post-run transcript synchronization, stable-identity subagent session hierarchy, Schema v20, and read-time spend rollups.
- [ADR 0041](../adr/0041-kyberdash-retire-legacy-context-schema-routes.md) — the legacy context and schema routes are deleted with no live caller; the timeline clause of ADR 0007 D3 stands.
- [Relocation over context deletion standard](../rules/relocation-over-deletion.md) — diagnostic recommendations prioritize moving and progressive disclosure over context removal (D8).
- [Honest unobservability standard](../rules/honest-unobservability.md) — missing telemetry and coverage gaps are explicit and never coerced to zero.
- [Secondary cost display standard](../rules/secondary-cost-display.md) — cost is strictly a derived secondary metric behind token and latency health (D9).
- [Ban on composite efficiency scores](../rules/composite-efficiency-ban.md) — evaluation strictly preserves independent dimension vectors (D3).
- [KyberDash display-layer rule](../rules/kyberdash-display-layer.md) — the tray and the web dashboard render and request; the engine holds every job.
- [ADR 0033](../adr/0033-kyberdash-surfaces-are-display-layers.md) — the surfaces are display layers, `kyberdash web` hosts the jobs, folder import is opt-in.
- [KyberDash index](README.md) — the product story.
- [Component catalog](../catalog.md)
