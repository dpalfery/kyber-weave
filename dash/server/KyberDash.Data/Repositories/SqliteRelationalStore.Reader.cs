using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Domain;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories;

/// <summary>
/// Low-level read helpers shared by the relational store's reader: row mapping, parsing, and the
/// parameterized read seam.
/// </summary>
public abstract class SqliteRelationalStoreReadBase
{
    /// <summary>Initializes the read half over <paramref name="lifecycle"/>.</summary>
    /// <param name="lifecycle">Lifecycle of the store.</param>
    private protected SqliteRelationalStoreReadBase(StoreLifecycle lifecycle)
    {
        ArgumentNullException.ThrowIfNull(lifecycle);
        Database = lifecycle.Database;
    }

    /// <summary>Full path to the SQLite database file.</summary>
    public string DatabasePath => Database.DatabasePath;

    private protected IStoreDatabase Database { get; }

    private protected static string IntSql(int value) =>
        SqlText.IntSql(value);

    private protected IReadOnlyList<T> QueryRows<T>(
        string sql,
        IReadOnlyDictionary<string, object?> parameters,
        Func<SqliteDataReader, T> map) => Database.QueryRows(sql, parameters, map);

    private protected static string Bind(Dictionary<string, object?> parameters, object? value) =>
        SqlText.Bind(parameters, value);

    private protected static int ParseInt32Required(string cell, string columnName) =>
        SqlText.ParseInt32Required(cell, columnName);

    private protected static bool ParseBoolFlag(string cell, string columnName) =>
        SqlText.ParseBoolFlag(cell, columnName);

    private protected static string? ReadNullableString(SqliteDataReader reader, string columnName) =>
        SqlText.ReadNullableString(reader, columnName);

    private protected static long? ReadNullableInt64(SqliteDataReader reader, string columnName) =>
        SqlText.ReadNullableInt64(reader, columnName);

    private protected static double? ReadNullableDouble(SqliteDataReader reader, string columnName) =>
        SqlText.ReadNullableDouble(reader, columnName);

    private protected static DateTimeOffset ParseTimestampRequired(string text, string columnName) =>
        SqlText.ParseTimestampRequired(text, columnName);

    private protected static SourceKind ParseSourceKind(string value) =>
        StoredVocabulary.ParseSourceKind(value);

    private protected static RecordOp ParseRecordOp(string value) =>
        StoredVocabulary.ParseRecordOp(value);

    private protected static RecordKind ParseRecordKind(string value) =>
        StoredVocabulary.ParseRecordKind(value);

    private protected static RecordStatus ParseRecordStatus(string value) =>
        StoredVocabulary.ParseRecordStatus(value);

    private protected static TokenClass ParseTokenClass(string value) =>
        StoredVocabulary.ParseTokenClass(value);

    private protected static ContentBucket ParseContentBucket(string value) =>
        StoredVocabulary.ParseContentBucket(value);

    private protected static ReportedTotalDirection ParseReportedDirection(string value) =>
        StoredVocabulary.ParseReportedDirection(value);

    private protected static ProblemSeverity ParseProblemSeverityValue(string value) =>
        StoredVocabulary.ParseProblemSeverityValue(value);

    private protected static List<T> GetOrCreateList<TKey, T>(Dictionary<TKey, List<T>> map, TKey key)
        where TKey : notnull =>
        SqlText.GetOrCreateList<TKey, T>(map, key);
}

/// <summary>
/// Session, record, projection, and aggregate queries over a SQLite relational store.
/// </summary>
public abstract class SqliteRelationalStoreReadQueryBase : SqliteRelationalStoreReadBase
{
    private protected readonly ProjectionStore projectionStore;

    private protected readonly SessionRecordReader recordReader;

    /// <summary>Initializes this level over <paramref name="lifecycle"/>.</summary>
    /// <param name="lifecycle">Lifecycle of the store.</param>
    private protected SqliteRelationalStoreReadQueryBase(StoreLifecycle lifecycle)
        : base(lifecycle)
    {
        recordReader = new SessionRecordReader(lifecycle.Database);
        projectionStore = new ProjectionStore(lifecycle.Database, lifecycle);
    }

    private protected static string SessionKeyListFilter(IReadOnlyCollection<string> keys, Dictionary<string, object?> parameters) =>
        SqlText.SessionKeyListFilter(keys, parameters);

    private protected const int MaxKeysPerStatement = SqlText.MaxKeysPerStatement;

    private protected IReadOnlyList<CollectedSession> QuerySessionsByKeys(IReadOnlyList<string> keys) =>
        recordReader.QuerySessionsByKeys(keys);

    private protected static Dictionary<string, TValue> MergeKeyChunks<TValue>(
        IReadOnlyList<string> sessionKeys,
        Func<IReadOnlyList<string>, Dictionary<string, TValue>> read) =>
        SqlText.MergeKeyChunks<TValue>(sessionKeys, read);

    private protected List<Problem> QuerySessionIngestProblems(string sessionKey) =>
        recordReader.QuerySessionIngestProblems(sessionKey);

    private protected Dictionary<string, IReadOnlyList<StoredSessionTurn>> QuerySessionTurnsBySession(IReadOnlyList<string> sessionKeys) =>
        recordReader.QuerySessionTurnsBySession(sessionKeys);

    private protected Dictionary<string, List<Problem>> QuerySessionIngestProblemsBySession(IReadOnlyList<string> sessionKeys) =>
        recordReader.QuerySessionIngestProblemsBySession(sessionKeys);

    private protected Dictionary<string, List<CollectedRecord>> QueryContentFreeRecordsBySession(
        IReadOnlyList<string> sessionKeys,
        bool includeToolMetadata = false) =>
        recordReader.QueryContentFreeRecordsBySession(sessionKeys, includeToolMetadata);

    private protected static string BuildContentPartColumns(string alias) =>
        RecordColumnSql.BuildContentPartColumns(alias);

    private protected static CollectedContentPart ReadContentPartColumns(SqliteDataReader reader) =>
        RecordColumnSql.ReadContentPartColumns(reader);

    private protected static string BuildToolCallColumns(string alias) =>
        RecordColumnSql.BuildToolCallColumns(alias);

    private protected static string BuildToolCallMetadataColumns(string alias) =>
        RecordColumnSql.BuildToolCallMetadataColumns(alias);

    private protected static CollectedToolCall ReadToolCallColumns(SqliteDataReader reader) =>
        RecordColumnSql.ReadToolCallColumns(reader);

    private protected static string BuildAgentInvocationColumns(string alias) =>
        RecordColumnSql.BuildAgentInvocationColumns(alias);

    private protected static CollectedAgentInvocation ReadAgentInvocationColumns(SqliteDataReader reader) =>
        RecordColumnSql.ReadAgentInvocationColumns(reader);
}

/// <summary>
/// Session figure reads over a SQLite relational store.
/// </summary>
public abstract class SqliteRelationalStoreReadCore : SqliteRelationalStoreReadQueryBase
{
    private protected readonly SessionToolReader toolReader;

    /// <summary>Initializes this level over <paramref name="lifecycle"/>.</summary>
    /// <param name="lifecycle">Lifecycle of the store.</param>
    private protected SqliteRelationalStoreReadCore(StoreLifecycle lifecycle)
        : base(lifecycle)
    {
        toolReader = new SessionToolReader(lifecycle.Database, recordReader, projectionStore);
    }

    private protected static IReadOnlyList<ReadTimeTurnSummary> BuildContentFreeTurnSummaries(
        IReadOnlyList<StoredSessionTurn> projectedTurns,
        IReadOnlyList<CollectedRecord> records,
        string harnessId,
        IModelPricingLookup? pricing) =>
        SessionFigureMath.BuildContentFreeTurnSummaries(projectedTurns, records, harnessId, pricing);

    private protected static SessionFigureSet BuildSessionFigures(
        CollectedSession session,
        IReadOnlyList<CollectedRecord> records,
        StoredSessionProjection? projection,
        IReadOnlyList<StoredSessionTurn> projectedTurns,
        IReadOnlyList<Problem> storedProblems,
        IModelPricingLookup? pricing) =>
        SessionFigureMath.BuildSessionFigures(session, records, projection, projectedTurns, storedProblems, pricing);

    private protected static SessionListFigure BuildSessionListFigure(
        CollectedSession session,
        IReadOnlyList<CollectedRecord> records,
        int? projectionRequestCount,
        IReadOnlyList<StoredSessionTurn> projectedTurns,
        IReadOnlyList<Problem> storedProblems,
        IModelPricingLookup? pricing) =>
        SessionFigureMath.BuildSessionListFigure(session, records, projectionRequestCount, projectedTurns, storedProblems, pricing);
}

/// <summary>
/// The read half of <see cref="SqliteRelationalStore"/>: schema reads, session projections, and
/// content-free figures over a SQLite relational store.
/// </summary>
public abstract class SqliteRelationalStoreReaderBase : SqliteRelationalStoreReadFigureBase, IRelationalStoreReader
{
    private protected readonly StoredFieldsReader storedFieldsReader;

    /// <summary>Initializes this level over <paramref name="lifecycle"/>.</summary>
    /// <param name="lifecycle">Lifecycle of the store.</param>
    private protected SqliteRelationalStoreReaderBase(StoreLifecycle lifecycle)
        : base(lifecycle)
    {
        storedFieldsReader = new StoredFieldsReader(lifecycle.Database);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Harnesses() =>
        detailReader.Harnesses();

    /// <inheritdoc />
    public IReadOnlyList<StoredSource> Sources(string? harnessId = null) =>
        detailReader.Sources(harnessId);

    /// <inheritdoc />
    public int CountRecords(string? harnessId = null) =>
        detailReader.CountRecords(harnessId);

    /// <inheritdoc />
    public IReadOnlyList<StoredSourceCount> SourceRecordCounts() =>
        detailReader.SourceRecordCounts();

    /// <inheritdoc />
    public IReadOnlyList<string> SessionKeysWithRecordSource(string harnessId, string sourceName, int limit) =>
        detailReader.SessionKeysWithRecordSource(harnessId, sourceName, limit);

    /// <inheritdoc />
    public CollectedRecord? RecordContentFree(string spanId) =>
        recordReader.RecordContentFree(spanId);

    /// <inheritdoc />
    public string? SpanPromptText(string spanId) =>
        detailReader.SpanPromptText(spanId);

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionAttribution> SessionAttributions() =>
        detailReader.SessionAttributions();

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> SessionRecordsForRebuild(string sessionKey) =>
        recordReader.SessionRecordsForRebuild(sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> AllSessionRecordsForMaintenance() =>
        recordReader.AllSessionRecordsForMaintenance();

    /// <inheritdoc />
    public IReadOnlyList<StoredTokenCount> TokenCounts(string? spanId = null, string? sessionKey = null) =>
        detailReader.TokenCounts(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredReportedTotal> ReportedTotals(string? spanId = null, string? sessionKey = null) =>
        detailReader.ReportedTotals(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredReportedCost> ReportedCosts(string? spanId = null, string? sessionKey = null) =>
        detailReader.ReportedCosts(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredToolCall> ToolCalls(string? spanId = null, string? sessionKey = null) =>
        detailReader.ToolCalls(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredContentPart> TurnContentParts(
        string sessionKey,
        int? turnIndex = null,
        string? spanId = null,
        string? part = null,
        int budget = 0,
        bool full = false) =>
        detailReader.TurnContentParts(sessionKey, turnIndex, spanId, part, budget, full);

    /// <inheritdoc />
    public int TurnContentPartCount(
        string sessionKey,
        int? turnIndex = null,
        string? spanId = null,
        string? part = null) =>
        detailReader.TurnContentPartCount(sessionKey, turnIndex, spanId, part);

    /// <inheritdoc />
    public IReadOnlyList<StoredToolDefinition> ToolDefinitions(string? spanId = null, string? sessionKey = null) =>
        detailReader.ToolDefinitions(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredAgentInvocation> AgentInvocations(string? spanId = null, string? sessionKey = null) =>
        detailReader.AgentInvocations(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredRecordSignals> RecordSignals(string? spanId = null, string? sessionKey = null) =>
        detailReader.RecordSignals(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<CollectedSession> Sessions(string? harnessId = null) =>
        recordReader.Sessions(harnessId);

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionModelUsage> SessionModelUsages(string? sessionKey = null) =>
        recordReader.SessionModelUsages(sessionKey);

    /// <inheritdoc />
    public StoredFieldsInventoryView StoredFieldsInventory(string sessionKey) =>
        storedFieldsReader.StoredFieldsInventory(sessionKey);

    /// <inheritdoc />
    public StoredTableRows? StoredFieldsRows(string sessionKey, string table, int page, int limit) =>
        storedFieldsReader.StoredFieldsRows(sessionKey, table, page, limit);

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
    public StoredPrediction? GetPrediction(string predictionId) =>
        projectionStore.GetPrediction(predictionId);

    /// <inheritdoc />
    public IReadOnlyList<StoredPrediction> ListPredictions(string? runId = null, string? findingId = null) =>
        projectionStore.ListPredictions(runId, findingId);

    /// <inheritdoc />
    public IReadOnlyList<SessionListFigure> SessionListFigures(string? harnessId = null, IModelPricingLookup? pricing = null) =>
        figureReader.SessionListFigures(harnessId, pricing);

    /// <inheritdoc />
    public IReadOnlyList<SessionListFigure> SessionListFigures(IReadOnlyCollection<string> sessionKeys, IModelPricingLookup? pricing = null) =>
        figureReader.SessionListFigures(sessionKeys, pricing);

}

/// <summary>
/// Session figure and section reads over a SQLite relational store.
/// </summary>
public abstract class SqliteRelationalStoreReadFigureBase : SqliteRelationalStoreReadCore
{
    private protected readonly SessionFigureReader figureReader;

    private protected readonly RecordDetailReader detailReader;

    private protected readonly SessionSectionReader sectionReader;

    /// <summary>Initializes this level over <paramref name="lifecycle"/>.</summary>
    /// <param name="lifecycle">Lifecycle of the store.</param>
    private protected SqliteRelationalStoreReadFigureBase(StoreLifecycle lifecycle)
        : base(lifecycle)
    {
        sectionReader = new SessionSectionReader(lifecycle.Database);
        detailReader = new RecordDetailReader(lifecycle.Database, recordReader, projectionStore);
        figureReader = new SessionFigureReader(lifecycle.Database, recordReader, recordReader, projectionStore, detailReader, toolReader);
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSkillInvocation> SkillsInvoked(string? spanId = null, string? sessionKey = null) =>
        detailReader.SkillsInvoked(spanId, sessionKey);

    /// <inheritdoc />
    public CollectedSession? GetSession(string sessionKey) =>
        recordReader.GetSession(sessionKey);

    /// <inheritdoc />
    public StoredSessionProjection? GetSessionProjection(string sessionId) =>
        projectionStore.GetSessionProjection(sessionId);

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionTurn> GetSessionTurns(string sessionId) =>
        projectionStore.GetSessionTurns(sessionId);

    /// <inheritdoc />
    public SessionSummaryFigure? SessionSummaryFigures(string sessionKey, IModelPricingLookup? pricing = null) =>
        figureReader.SessionSummaryFigures(sessionKey, pricing);

    /// <inheritdoc />
    public IReadOnlyList<SessionReportFigure> SessionReportFigures(IReadOnlyCollection<string> sessionKeys, IModelPricingLookup? pricing = null) =>
        figureReader.SessionReportFigures(sessionKeys, pricing);

    /// <inheritdoc />
    public ReadTimeTurnSummary? TurnFigures(string sessionKey, int turnIndex, IModelPricingLookup? pricing = null) =>
        figureReader.TurnFigures(sessionKey, turnIndex, pricing);

    /// <inheritdoc />
    public SessionTurnFigureSet? SessionTurnFigures(string sessionKey, IModelPricingLookup? pricing = null) =>
        figureReader.SessionTurnFigures(sessionKey, pricing);

    /// <inheritdoc />
    public SessionRequestFigurePageResult SessionRequestFigures(string sessionKey, int page, int limit, string order = "desc") =>
        sectionReader.SessionRequestFigures(sessionKey, page, limit, order);

    private protected static string NormalizeSortOrderSql(string order) =>
        SqlText.NormalizeSortOrderSql(order);

    /// <inheritdoc />
    public SessionReconciliationFigurePageResult SessionReconciliationFigures(string sessionKey, int page, int limit, string order = "desc") =>
        sectionReader.SessionReconciliationFigures(sessionKey, page, limit, order);

    /// <inheritdoc />
    public SessionProblemPageResult SessionProblems(string sessionKey, int page, int limit, string order = "desc") =>
        sectionReader.SessionProblems(sessionKey, page, limit, order);

    /// <inheritdoc />
    public SessionToolFigureSet SessionToolFigures(string sessionKey, IModelPricingLookup? pricing = null) =>
        toolReader.SessionToolFigures(sessionKey, pricing);

    /// <inheritdoc />
    public IReadOnlyList<StoredSkillInvocation> SessionSkillFigures(string sessionKey) =>
        toolReader.SessionSkillFigures(sessionKey);

    /// <inheritdoc />
    public TurnSkillFigure? SessionTurnSkillFigure(string sessionKey, int turnIndex) =>
        toolReader.SessionTurnSkillFigure(sessionKey, turnIndex);

    /// <inheritdoc />
    public IReadOnlyList<StoredSkillListing> SessionSkillListings(string sessionKey) =>
        toolReader.SessionSkillListings(sessionKey);

    /// <inheritdoc />
    public SessionKwSkillLoadPageResult SessionKwSkillLoads(string sessionKey, int page, int limit, string order = "desc") =>
        toolReader.SessionKwSkillLoads(sessionKey, page, limit, order);

    /// <inheritdoc />
    public IReadOnlyList<StoredRequestPromptPreview> RequestPromptPreviews(string sessionKey, IReadOnlyCollection<string> requestSpanIds) =>
        sectionReader.RequestPromptPreviews(sessionKey, requestSpanIds);

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> SessionRecordsContentFree(string sessionKey) =>
        recordReader.SessionRecordsContentFree(sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> SessionTimelineRecords(string sessionKey) =>
        recordReader.SessionTimelineRecords(sessionKey);
}
