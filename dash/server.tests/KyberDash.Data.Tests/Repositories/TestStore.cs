using KyberDash.Contracts.Repositories;
using KyberDash.Contracts.Services;
using KyberDash.Core.Resilience;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories;
using KyberDash.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>
/// Every contract of the real store behind one object, for a test that writes and reads the same database.
/// The components come from <see cref="ServiceCollectionExtensions.AddDashDataServices"/>, as in the product.
/// </summary>
public sealed class TestStore :
    IRelationalStoreWriter,
    IRequestContentStore,
    IRelationalStoreReader,
    IProjectionStore,
    IOperationalStore,
    ITextRetentionStore,
    IStoreMaintenance
{
    private readonly StoreLifecycle lifecycle;
    private readonly IRelationalStoreWriter writer;
    private readonly IRequestContentStore requestContent;
    private readonly ITextRetentionStore textRetention;
    private readonly IRelationalStoreReader reader;
    private readonly IProjectionStore projectionStore;
    private readonly IOperationalStore operational;

    /// <summary>Opens the store at <paramref name="databasePath"/>, creating or rebuilding it when needed.</summary>
    /// <param name="databasePath">Database file path.</param>
    /// <param name="circuitBreaker">Circuit breaker guarding the database.</param>
    /// <param name="fileSystem">Filesystem seam.</param>
    /// <param name="onRebuiltFromOlderSchema">Optional callback invoked after an older schema is rebuilt.</param>
    /// <param name="log">Optional diagnostic logger.</param>
    public TestStore(
        string databasePath,
        ICircuitBreaker circuitBreaker,
        IRelationalStoreFileSystem fileSystem,
        Action? onRebuiltFromOlderSchema = null,
        Action<string>? log = null)
        : this(
            new SqliteStoreDatabase(databasePath, circuitBreaker, fileSystem),
            fileSystem,
            onRebuiltFromOlderSchema,
            log) => EnsureInitialized();

    /// <summary>Builds the store over <paramref name="database"/> without opening it.</summary>
    /// <param name="database">Database every read and write runs against.</param>
    /// <param name="fileSystem">Filesystem seam.</param>
    /// <param name="onRebuiltFromOlderSchema">Optional callback invoked after an older schema is rebuilt.</param>
    /// <param name="log">Optional diagnostic logger.</param>
    public TestStore(
        IStoreDatabase database,
        IRelationalStoreFileSystem fileSystem,
        Action? onRebuiltFromOlderSchema = null,
        Action<string>? log = null)
    {
        lifecycle = new StoreLifecycle(database, fileSystem, onRebuiltFromOlderSchema, log);
        ServiceCollection services = new();
        services.AddSingleton(lifecycle);
        using ServiceProvider provider = services.AddDashDataServices(new DashOptions()).BuildServiceProvider();
        writer = provider.GetRequiredService<IRelationalStoreWriter>();
        requestContent = provider.GetRequiredService<IRequestContentStore>();
        reader = provider.GetRequiredService<IRelationalStoreReader>();
        projectionStore = provider.GetRequiredService<IProjectionStore>();
        operational = provider.GetRequiredService<IOperationalStore>();
        textRetention = provider.GetRequiredService<ITextRetentionStore>();
    }

    /// <inheritdoc />
    public string DatabasePath => lifecycle.DatabasePath;

    /// <inheritdoc />
    public StoreRebuildInfo? LastRebuildInfo => lifecycle.LastRebuildInfo;

    /// <summary>Whether opening the store rebuilt an older one.</summary>
    public bool RebuiltFromOlderSchema => lifecycle.RebuiltFromOlderSchema;

    /// <summary>Schema version of the older store that was rebuilt, or <see langword="null"/> when none was.</summary>
    public int? RebuiltFromSchemaVersion => lifecycle.RebuiltFromSchemaVersion;

    /// <summary>Opens the store, creating or rebuilding it when needed.</summary>
    public void EnsureInitialized() => lifecycle.EnsureInitialized();

    /// <inheritdoc />
    public bool TryTakePendingRebuildReingest() => lifecycle.TryTakePendingRebuildReingest();

    /// <inheritdoc />
    public void Vacuum() => lifecycle.Vacuum();

    /// <inheritdoc />
    public IReadOnlyList<string> Harnesses() =>
        reader.Harnesses();

    /// <inheritdoc />
    public IReadOnlyList<StoredSource> Sources(string? harnessId = null) =>
        reader.Sources(harnessId);

    /// <inheritdoc />
    public int CountRecords(string? harnessId = null) =>
        reader.CountRecords(harnessId);

    /// <inheritdoc />
    public int CountSessions() => reader.CountSessions();

    /// <inheritdoc />
    public IReadOnlyList<StoredSourceCount> SourceRecordCounts() =>
        reader.SourceRecordCounts();

    /// <inheritdoc />
    public IReadOnlyList<string> SessionKeysWithRecordSource(string harnessId, string sourceName, int limit) =>
        reader.SessionKeysWithRecordSource(harnessId, sourceName, limit);

    /// <inheritdoc />
    public CollectedRecord? RecordContentFree(string spanId) =>
        reader.RecordContentFree(spanId);

    /// <inheritdoc />
    public string? SpanPromptText(string spanId) =>
        reader.SpanPromptText(spanId);

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionAttribution> SessionAttributions() =>
        reader.SessionAttributions();

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionAttribution> AttributionsOfSession(string sessionKey) =>
        reader.AttributionsOfSession(sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> SessionRecordsForRebuild(string sessionKey) =>
        reader.SessionRecordsForRebuild(sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> AllSessionRecordsForMaintenance() =>
        reader.AllSessionRecordsForMaintenance();

    /// <inheritdoc />
    public IReadOnlyList<StoredTokenCount> TokenCounts(string? spanId = null, string? sessionKey = null) =>
        reader.TokenCounts(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredReportedTotal> ReportedTotals(string? spanId = null, string? sessionKey = null) =>
        reader.ReportedTotals(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredReportedCost> ReportedCosts(string? spanId = null, string? sessionKey = null) =>
        reader.ReportedCosts(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredToolCall> ToolCalls(string? spanId = null, string? sessionKey = null) =>
        reader.ToolCalls(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredContentPart> TurnContentParts(
        string sessionKey,
        int? turnIndex = null,
        string? spanId = null,
        string? part = null,
        int budget = 0,
        bool full = false) =>
        reader.TurnContentParts(sessionKey, turnIndex, spanId, part, budget, full);

    /// <inheritdoc />
    public int TurnContentPartCount(
        string sessionKey,
        int? turnIndex = null,
        string? spanId = null,
        string? part = null) =>
        reader.TurnContentPartCount(sessionKey, turnIndex, spanId, part);

    /// <inheritdoc />
    public IReadOnlyList<StoredToolDefinition> ToolDefinitions(string? spanId = null, string? sessionKey = null) =>
        reader.ToolDefinitions(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredAgentInvocation> AgentInvocations(string? spanId = null, string? sessionKey = null) =>
        reader.AgentInvocations(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredRecordSignals> RecordSignals(string? spanId = null, string? sessionKey = null) =>
        reader.RecordSignals(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<CollectedSession> Sessions(string? harnessId = null) =>
        reader.Sessions(harnessId);

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionModelUsage> SessionModelUsages(string? sessionKey = null) =>
        reader.SessionModelUsages(sessionKey);

    /// <inheritdoc />
    public StoredFieldsInventoryView StoredFieldsInventory(string sessionKey) =>
        reader.StoredFieldsInventory(sessionKey);

    /// <inheritdoc />
    public StoredTableRows? StoredFieldsRows(string sessionKey, string table, int page, int limit) =>
        reader.StoredFieldsRows(sessionKey, table, page, limit);

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionProjection> ListSessionProjections(string? harnessId = null) =>
        projectionStore.ListSessionProjections(harnessId);

    /// <inheritdoc />
    public SessionHeaderPageResult SessionHeaderPage(string? harnessId, string? search, int page, int limit) =>
        projectionStore.SessionHeaderPage(harnessId, search, page, limit);

    /// <inheritdoc />
    public SessionHeaderPageResult SessionChildHeaderPage(string parentSessionId, int page, int limit) =>
        projectionStore.SessionChildHeaderPage(parentSessionId, page, limit);

    /// <inheritdoc />
    public IReadOnlyList<SessionChildPreviewEntry> SessionChildPreview(IReadOnlyCollection<string> parentSessionIds, int perParent) =>
        projectionStore.SessionChildPreview(parentSessionIds, perParent);

    /// <inheritdoc />
    public int CountSessionProjections() => projectionStore.CountSessionProjections();

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionHeader> ListSessionHeaders() => projectionStore.ListSessionHeaders();

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionContextPeak> SessionContextPeaks(IReadOnlyCollection<string>? sessionIds = null) =>
        projectionStore.SessionContextPeaks(sessionIds);

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionHeader> SessionHeadersByKeys(IReadOnlyCollection<string> sessionIds) =>
        projectionStore.SessionHeadersByKeys(sessionIds);

    /// <inheritdoc />
    public StoredRun? GetRun(string runId) =>
        projectionStore.GetRun(runId);

    /// <inheritdoc />
    public IReadOnlyList<StoredRun> ListRuns(string? harnessId = null) =>
        projectionStore.ListRuns(harnessId);

    /// <inheritdoc />
    public StoredExecution? GetExecution(string executionId) =>
        projectionStore.GetExecution(executionId);

    /// <inheritdoc />
    public IReadOnlyList<StoredExecution> ListExecutionsForRun(string runId) =>
        projectionStore.ListExecutionsForRun(runId);

    /// <inheritdoc />
    public IReadOnlyList<StoredExecution> ListExecutions() => projectionStore.ListExecutions();

    /// <inheritdoc />
    public IReadOnlyList<StoredExecution> ListExecutionsForRuns(IReadOnlyList<string> runIds) =>
        projectionStore.ListExecutionsForRuns(runIds);

    /// <inheritdoc />
    public IReadOnlyList<StoredExecution> ListExecutionsForSessions(IReadOnlyCollection<string> sessionIds) =>
        projectionStore.ListExecutionsForSessions(sessionIds);

    /// <inheritdoc />
    public IReadOnlyList<StoredExecution> ListExecutionsByHarness(string harnessId) =>
        projectionStore.ListExecutionsByHarness(harnessId);

    /// <inheritdoc />
    public StoredHarnessRollup? GetHarnessRollup(string harnessId) =>
        projectionStore.GetHarnessRollup(harnessId);

    /// <inheritdoc />
    public IReadOnlyList<StoredHarnessRollup> ListHarnessRollups() =>
        projectionStore.ListHarnessRollups();

    /// <inheritdoc />
    public StoredFinding? GetFinding(string findingId) =>
        projectionStore.GetFinding(findingId);

    /// <inheritdoc />
    public IReadOnlyList<StoredFinding> ListFindings(string? runId = null, string? sessionId = null) =>
        projectionStore.ListFindings(runId, sessionId);

    /// <inheritdoc />
    public IReadOnlyList<StoredFindingKey> ListFindingKeys(string? runId = null, string? sessionId = null) =>
        projectionStore.ListFindingKeys(runId, sessionId);

    /// <inheritdoc />
    public IReadOnlyList<StoredFinding> FindingsByIds(IReadOnlyCollection<string> findingIds) =>
        projectionStore.FindingsByIds(findingIds);

    /// <inheritdoc />
    public int CountFindings() => projectionStore.CountFindings();

    /// <inheritdoc />
    public StoredPrediction? GetPrediction(string predictionId) =>
        projectionStore.GetPrediction(predictionId);

    /// <inheritdoc />
    public IReadOnlyList<StoredPrediction> ListPredictions(string? runId = null, string? findingId = null) =>
        projectionStore.ListPredictions(runId, findingId);

    /// <inheritdoc />
    public IReadOnlyList<SessionListFigure> SessionListFigures(string? harnessId = null, IModelPricingLookup? pricing = null) =>
        reader.SessionListFigures(harnessId, pricing);

    /// <inheritdoc />
    public IReadOnlyList<SessionListFigure> SessionListFigures(IReadOnlyCollection<string> sessionKeys, IModelPricingLookup? pricing = null) =>
        reader.SessionListFigures(sessionKeys, pricing);

    /// <inheritdoc />
    public IReadOnlyList<StoredSkillInvocation> SkillsInvoked(string? spanId = null, string? sessionKey = null) =>
        reader.SkillsInvoked(spanId, sessionKey);

    /// <inheritdoc />
    public CollectedSession? GetSession(string sessionKey) =>
        reader.GetSession(sessionKey);

    /// <inheritdoc />
    public StoredSessionProjection? GetSessionProjection(string sessionId) =>
        projectionStore.GetSessionProjection(sessionId);

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionTurn> GetSessionTurns(string sessionId) =>
        projectionStore.GetSessionTurns(sessionId);

    /// <inheritdoc />
    public SessionSummaryFigure? SessionSummaryFigures(string sessionKey, IModelPricingLookup? pricing = null) =>
        reader.SessionSummaryFigures(sessionKey, pricing);

    /// <inheritdoc />
    public IReadOnlyList<SessionReportFigure> SessionReportFigures(IReadOnlyCollection<string> sessionKeys, IModelPricingLookup? pricing = null) =>
        reader.SessionReportFigures(sessionKeys, pricing);

    /// <inheritdoc />
    public ReadTimeTurnSummary? TurnFigures(string sessionKey, int turnIndex, IModelPricingLookup? pricing = null) =>
        reader.TurnFigures(sessionKey, turnIndex, pricing);

    /// <inheritdoc />
    public SessionTurnFigureSet? SessionTurnFigures(string sessionKey, IModelPricingLookup? pricing = null) =>
        reader.SessionTurnFigures(sessionKey, pricing);

    /// <inheritdoc />
    public SessionRequestFigurePageResult SessionRequestFigures(string sessionKey, int page, int limit, string order = "desc") =>
        reader.SessionRequestFigures(sessionKey, page, limit, order);

    /// <inheritdoc />
    public SessionReconciliationFigurePageResult SessionReconciliationFigures(string sessionKey, int page, int limit, string order = "desc") =>
        reader.SessionReconciliationFigures(sessionKey, page, limit, order);

    /// <inheritdoc />
    public SessionProblemPageResult SessionProblems(string sessionKey, int page, int limit, string order = "desc") =>
        reader.SessionProblems(sessionKey, page, limit, order);

    /// <inheritdoc />
    public SessionToolFigureSet SessionToolFigures(string sessionKey, IModelPricingLookup? pricing = null) =>
        reader.SessionToolFigures(sessionKey, pricing);

    /// <inheritdoc />
    public IReadOnlyList<StoredSkillInvocation> SessionSkillFigures(string sessionKey) =>
        reader.SessionSkillFigures(sessionKey);

    /// <inheritdoc />
    public TurnSkillFigure? SessionTurnSkillFigure(string sessionKey, int turnIndex) =>
        reader.SessionTurnSkillFigure(sessionKey, turnIndex);

    /// <inheritdoc />
    public IReadOnlyList<StoredSkillListing> SessionSkillListings(string sessionKey) =>
        reader.SessionSkillListings(sessionKey);

    /// <inheritdoc />
    public SessionKwSkillLoadPageResult SessionKwSkillLoads(string sessionKey, int page, int limit, string order = "desc") =>
        reader.SessionKwSkillLoads(sessionKey, page, limit, order);

    /// <inheritdoc />
    public IReadOnlyList<StoredRequestPromptPreview> RequestPromptPreviews(string sessionKey, IReadOnlyCollection<string> requestSpanIds) =>
        reader.RequestPromptPreviews(sessionKey, requestSpanIds);

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> SessionRecordsContentFree(string sessionKey) =>
        reader.SessionRecordsContentFree(sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> SessionTimelineRecords(string sessionKey) =>
        reader.SessionTimelineRecords(sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredModelCallCandidate> ModelCallCandidates(
        string? traceId,
        string? sessionKey,
        DateTimeOffset startedFrom,
        DateTimeOffset startedTo) =>
        requestContent.ModelCallCandidates(traceId, sessionKey, startedFrom, startedTo);

    /// <inheritdoc />
    public bool ReplaceRequestContent(
        string recordId,
        IReadOnlyList<CollectedContentPart> parts,
        IReadOnlyList<CollectedToolDefinition> toolDefinitions) =>
        requestContent.ReplaceRequestContent(recordId, parts, toolDefinitions);

    /// <inheritdoc />
    public void WriteBatch(CollectedBatch batch) =>
        writer.WriteBatch(batch);

    /// <inheritdoc />
    public void ReplaceSource(CollectedBatch batch) =>
        writer.ReplaceSource(batch);

    /// <inheritdoc />
    public void DeleteSource(string sourceId) =>
        writer.DeleteSource(sourceId);

    /// <inheritdoc />
    public void AssignSessionsToRemainingHarness(string harnessId) => writer.AssignSessionsToRemainingHarness(harnessId);

    /// <inheritdoc />
    public void ClearEstimatedRecordTokens(string harnessId, string sourceLocator, EstimatedRecordTokens estimated) =>
        writer.ClearEstimatedRecordTokens(harnessId, sourceLocator, estimated);

    /// <inheritdoc />
    public void WriteProblem(CollectedProblem problem) =>
        writer.WriteProblem(problem);

    /// <inheritdoc />
    public void DeleteProblem(string problemKey) =>
        writer.DeleteProblem(problemKey);

    /// <inheritdoc />
    public void DeleteProblemsNotReported(string harnessId, IReadOnlyCollection<string> locations, IReadOnlyCollection<string> reportedProblemKeys) =>
        writer.DeleteProblemsNotReported(harnessId, locations, reportedProblemKeys);

    /// <inheritdoc />
    public void DeleteSettledSessionProblems(string code, IReadOnlyCollection<string> settledSessionKeys) =>
        writer.DeleteSettledSessionProblems(code, settledSessionKeys);

    /// <inheritdoc />
    public void ReplaceSessionProjection(StoredSessionProjection projection) =>
        projectionStore.ReplaceSessionProjection(projection);

    /// <inheritdoc />
    public void ReplaceSessionProjections(IEnumerable<StoredSessionProjection> projections) =>
        projectionStore.ReplaceSessionProjections(projections);

    /// <inheritdoc />
    public void DeleteSessionProjection(string sessionId) =>
        projectionStore.DeleteSessionProjection(sessionId);

    /// <inheritdoc />
    public void ReplaceSessionTurns(string sessionId, IEnumerable<StoredSessionTurn> turns) =>
        projectionStore.ReplaceSessionTurns(sessionId, turns);

    /// <inheritdoc />
    public void ReplaceRuns(IEnumerable<StoredRun> runs) =>
        projectionStore.ReplaceRuns(runs);

    /// <inheritdoc />
    public void DeleteRun(string runId) =>
        projectionStore.DeleteRun(runId);

    /// <inheritdoc />
    public void ReplaceExecutions(IEnumerable<StoredExecution> executions) =>
        projectionStore.ReplaceExecutions(executions);

    /// <inheritdoc />
    public void DeleteExecutionsForRuns(IReadOnlyCollection<string> runIds) =>
        projectionStore.DeleteExecutionsForRuns(runIds);

    /// <inheritdoc />
    public void DeleteExecutions(IReadOnlyCollection<string> executionIds) =>
        projectionStore.DeleteExecutions(executionIds);

    /// <inheritdoc />
    public void ReplaceHarnessRollups(IEnumerable<StoredHarnessRollup> rollups) =>
        projectionStore.ReplaceHarnessRollups(rollups);

    /// <inheritdoc />
    public void DeleteHarnessRollup(string harnessId) =>
        projectionStore.DeleteHarnessRollup(harnessId);

    /// <inheritdoc />
    public void ReplaceFindings(IEnumerable<StoredFinding> findings) =>
        projectionStore.ReplaceFindings(findings);

    /// <inheritdoc />
    public void ReplaceSessionsWithFindings(IReadOnlyCollection<ProjectedSession> sessions) =>
        projectionStore.ReplaceSessionsWithFindings(sessions);

    /// <inheritdoc />
    public void DeleteFindingsForSession(string sessionId) =>
        projectionStore.DeleteFindingsForSession(sessionId);

    /// <inheritdoc />
    public void ReplacePrediction(StoredPrediction prediction) =>
        projectionStore.ReplacePrediction(prediction);

    /// <inheritdoc />
    public void DeletePrediction(string predictionId) =>
        projectionStore.DeletePrediction(predictionId);

    /// <inheritdoc />
    public SettingsView ReadSettings() =>
        operational.ReadSettings();

    /// <inheritdoc />
    public void SaveSettings(SettingsView settings) =>
        operational.SaveSettings(settings);

    /// <inheritdoc />
    public StoreStateView? GetStoreState() =>
        operational.GetStoreState();

    /// <inheritdoc />
    public void SetStoreState(StoreStateView state) =>
        operational.SetStoreState(state);

    /// <inheritdoc />
    public long GetWriteMarker() =>
        operational.GetWriteMarker();

    /// <inheritdoc />
    public void AdvanceWriteMarker() =>
        operational.AdvanceWriteMarker();

    /// <inheritdoc />
    public string? GetLastCleanAtUtc() =>
        operational.GetLastCleanAtUtc();

    /// <inheritdoc />
    public void SetLastCleanAtUtc(string lastCleanAtUtc) =>
        operational.SetLastCleanAtUtc(lastCleanAtUtc);

    /// <inheritdoc />
    public int? GetContentRetentionDays() =>
        operational.GetContentRetentionDays();

    /// <inheritdoc />
    public bool RecordTextDeleted(int days, string cutoffUtc, long writeMarker) =>
        textRetention.RecordTextDeleted(days, cutoffUtc, writeMarker);

    /// <inheritdoc />
    public IReadOnlyList<string> SessionsWithTextIdleSince(DateTimeOffset idleSince) =>
        textRetention.SessionsWithTextIdleSince(idleSince);

    /// <inheritdoc />
    public int DeleteSessionText(string sessionKey, DateTimeOffset idleSince, long writeMarker) =>
        textRetention.DeleteSessionText(sessionKey, idleSince, writeMarker);

    /// <inheritdoc />
    public IReadOnlyList<string> RecordsWithTextOutsideSessions(DateTimeOffset startedBefore) =>
        textRetention.RecordsWithTextOutsideSessions(startedBefore);

    /// <inheritdoc />
    public int DeleteTextOutsideSessions(IReadOnlyList<string> recordIds, DateTimeOffset startedBefore, long writeMarker) =>
        textRetention.DeleteTextOutsideSessions(recordIds, startedBefore, writeMarker);

    /// <inheritdoc />
    public string? GetContentPurgeMarkUtc() =>
        operational.GetContentPurgeMarkUtc();

    /// <inheritdoc />
    public ProjectionStateView? GetProjectionState() =>
        operational.GetProjectionState();

    /// <inheritdoc />
    public void SetProjectionState(ProjectionStateView state) =>
        operational.SetProjectionState(state);

    /// <inheritdoc />
    public DirtyProjectionState? GetProjectionDirtyState() =>
        operational.GetProjectionDirtyState();

    /// <inheritdoc />
    public void SetProjectionDirtyState(DirtyProjectionState state) =>
        operational.SetProjectionDirtyState(state);

    /// <inheritdoc />
    public void ClearProjectionDirtyState() =>
        operational.ClearProjectionDirtyState();

    /// <inheritdoc />
    public IReadOnlyList<SessionKeyAlias> ListSessionKeyAliases(string? sessionId = null) =>
        operational.ListSessionKeyAliases(sessionId);

    /// <inheritdoc />
    public void ReplaceSessionKeyAliases(IEnumerable<SessionKeyAlias> aliases) =>
        operational.ReplaceSessionKeyAliases(aliases);

    /// <inheritdoc />
    public void UpsertRefreshRun(RefreshRunRow row) =>
        operational.UpsertRefreshRun(row);

    /// <inheritdoc />
    public RefreshRunRow? GetRefreshRun(string refreshRunId) =>
        operational.GetRefreshRun(refreshRunId);

    /// <inheritdoc />
    public IReadOnlyList<RefreshRunRow> ListRefreshRuns(int limit = 20, bool everyHarnessOnly = false) =>
        operational.ListRefreshRuns(limit, everyHarnessOnly);

    /// <inheritdoc />
    public SourceCheckpoint? GetSourceCheckpoint(string harnessId, string sourceKey) =>
        operational.GetSourceCheckpoint(harnessId, sourceKey);

    /// <inheritdoc />
    public void UpsertSourceCheckpoint(SourceCheckpoint checkpoint) =>
        operational.UpsertSourceCheckpoint(checkpoint);

    /// <inheritdoc />
    public IReadOnlyList<SourceCheckpoint> ListSourceCheckpoints(string? harnessId = null) =>
        operational.ListSourceCheckpoints(harnessId);

    /// <inheritdoc />
    public StoredIngestProblem? GetIngestProblem(long problemId) =>
        operational.GetIngestProblem(problemId);

    /// <inheritdoc />
    public IReadOnlyList<StoredIngestProblem> ListIngestProblems(
        string? harnessId = null,
        string? spanId = null,
        int? limit = null,
        int? offset = null) =>
        operational.ListIngestProblems(harnessId, spanId, limit, offset);

    /// <inheritdoc />
    public int CountIngestProblems(string? harnessId = null) =>
        operational.CountIngestProblems(harnessId);

    /// <inheritdoc />
    public void PutQuarantinedSpan(StoredQuarantinedSpan span) =>
        operational.PutQuarantinedSpan(span);

    /// <inheritdoc />
    public StoredQuarantinedSpan? GetQuarantinedSpan(string spanId) =>
        operational.GetQuarantinedSpan(spanId);

    /// <inheritdoc />
    public IReadOnlyList<StoredQuarantinedSpan> ListQuarantinedSpans(
        string? harnessId = null,
        int? limit = null,
        int? offset = null) =>
        operational.ListQuarantinedSpans(harnessId, limit, offset);

    /// <inheritdoc />
    public int CountQuarantinedSpans(string? harnessId = null) =>
        operational.CountQuarantinedSpans(harnessId);

    /// <inheritdoc />
    public IReadOnlyList<StoredQuarantineReasonCount> CountQuarantinedSpansByReason() =>
        operational.CountQuarantinedSpansByReason();

    /// <inheritdoc />
    public long? GetCachedTokenCount(string hash) =>
        operational.GetCachedTokenCount(hash);

    /// <inheritdoc />
    public void PutCachedTokenCounts(IEnumerable<StoredTokenCacheEntry> entries) =>
        operational.PutCachedTokenCounts(entries);

    /// <inheritdoc />
    public StoredModelCatalogSnapshot GetModelContextWindowCatalog() =>
        operational.GetModelContextWindowCatalog();

    /// <inheritdoc />
    public void ReplaceModelContextWindowCatalog(StoredModelCatalogSnapshot snapshot) =>
        operational.ReplaceModelContextWindowCatalog(snapshot);

    /// <inheritdoc />
    public void PutMetricPoints(IEnumerable<StoredMetricPoint> points) =>
        operational.PutMetricPoints(points);

    /// <inheritdoc />
    public IReadOnlyList<StoredMetricPoint> ListMetricPoints(string? name = null, int? limit = null) =>
        operational.ListMetricPoints(name, limit);

    /// <inheritdoc />
    public void RecordIngest(string source, int count, string timestampUtc) =>
        operational.RecordIngest(source, count, timestampUtc);

    /// <inheritdoc />
    public IReadOnlyList<IngestSourceTotal> ListIngestSourceTotals() =>
        operational.ListIngestSourceTotals();

    /// <inheritdoc />
    public void PutRecordProvenance(IEnumerable<RecordProvenanceRow> rows) =>
        operational.PutRecordProvenance(rows);

    /// <inheritdoc />
    public IReadOnlyList<RecordProvenanceRow> ListRecordProvenance(string harnessId, string sourceKey) =>
        operational.ListRecordProvenance(harnessId, sourceKey);

    /// <inheritdoc />
    public IReadOnlyList<UnsizedModel> ListUnsizedModels() =>
        reader.ListUnsizedModels();

    /// <inheritdoc />
    public IReadOnlyList<UnsizedModelUse> ListUnsizedModelUse(IReadOnlyCollection<string> models) =>
        reader.ListUnsizedModelUse(models);
}
