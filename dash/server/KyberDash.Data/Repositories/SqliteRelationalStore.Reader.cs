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
    public IReadOnlyList<SessionListFigure> SessionListFigures(string? harnessId = null, IModelPricingLookup? pricing = null)
    {
        IReadOnlyList<CollectedSession> sessions = Sessions(harnessId);
        if (sessions.Count == 0)
        {
            return [];
        }

        // One batch each for the sessions, the
        // content-free record scalars, the projections, the fallback turns of sessions without
        // a projection, and the stored ingest problems. The record batch reads no
        // content-bearing table, so a sessions list never materializes conversation text.
        Dictionary<string, SessionListProjectionShape> shapesBySession = new(StringComparer.Ordinal);
        foreach (StoredSessionProjection projection in ListSessionProjections(harnessId))
        {
            shapesBySession.TryAdd(projection.SessionId, new SessionListProjectionShape(projection.RequestSpanIds.Count, projection.Turns));
        }

        return BuildSessionListFigures(sessions, shapesBySession, pricing);
    }

    /// <inheritdoc />
    public IReadOnlyList<SessionListFigure> SessionListFigures(IReadOnlyCollection<string> sessionKeys, IModelPricingLookup? pricing = null)
    {
        ArgumentNullException.ThrowIfNull(sessionKeys);
        string[] keys = [.. sessionKeys.Distinct(StringComparer.Ordinal)];
        if (keys.Length == 0)
        {
            return [];
        }

        // The same batches as the harness-scoped read, each bound to the named keys by its own
        // statement: the session rows, the content-free record scalars, what the figures take
        // from the projections, the fallback turns of sessions without a projection, and the
        // stored ingest problems. No statement lists the store's sessions or projections, and
        // each binds at most MaxKeysPerStatement keys.
        IReadOnlyList<CollectedSession> sessions = QuerySessionsByKeys(keys);
        if (sessions.Count == 0)
        {
            return [];
        }

        Dictionary<string, SessionListProjectionShape> shapes = MergeKeyChunks(keys, chunk =>
        {
            Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
            return QuerySessionListProjectionShapes(SessionKeyListFilter(chunk, parameters), parameters);
        });
        return BuildSessionListFigures(sessions, shapes, pricing);
    }

}

/// <summary>
/// Session figure and section reads over a SQLite relational store.
/// </summary>
public abstract class SqliteRelationalStoreReadFigureBase : SqliteRelationalStoreReadCore
{
    private protected readonly RecordDetailReader detailReader;

    private protected readonly SessionSectionReader sectionReader;

    /// <summary>Initializes this level over <paramref name="lifecycle"/>.</summary>
    /// <param name="lifecycle">Lifecycle of the store.</param>
    private protected SqliteRelationalStoreReadFigureBase(StoreLifecycle lifecycle)
        : base(lifecycle)
    {
        sectionReader = new SessionSectionReader(lifecycle.Database);
        detailReader = new RecordDetailReader(lifecycle.Database, recordReader, projectionStore);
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

    /// <summary>
    /// Builds one sessions-list figure per session from the batched reads both figures passes
    /// share: content-free record scalars, the stored turns a session without a projection falls
    /// back to, and the stored ingest problems.
    /// </summary>
    /// <param name="sessions">Session rows to build figures for, with their workspace and usage.</param>
    /// <param name="shapesBySession">What each projected session's figure takes from its projection, by session id.</param>
    /// <param name="pricing">Optional pricing lookup overriding default bundled rate tables.</param>
    /// <returns>One figure per session, in the order the sessions were read.</returns>
    private protected IReadOnlyList<SessionListFigure> BuildSessionListFigures(
        IReadOnlyList<CollectedSession> sessions,
        IReadOnlyDictionary<string, SessionListProjectionShape> shapesBySession,
        IModelPricingLookup? pricing)
    {
        List<string> sessionKeys = [.. sessions.Select(static s => s.SessionKey)];
        Dictionary<string, List<CollectedRecord>> recordsBySession = QueryContentFreeRecordsBySession(sessionKeys);
        List<string> missingProjectionKeys = [.. sessionKeys.Where(key => !shapesBySession.ContainsKey(key))];
        Dictionary<string, IReadOnlyList<StoredSessionTurn>> fallbackTurnsBySession = QuerySessionTurnsBySession(missingProjectionKeys);
        Dictionary<string, List<Problem>> problemsBySession = QuerySessionIngestProblemsBySession(sessionKeys);

        List<SessionListFigure> figures = new(sessions.Count);
        foreach (CollectedSession session in sessions)
        {
            IReadOnlyList<CollectedRecord> records = recordsBySession.TryGetValue(session.SessionKey, out List<CollectedRecord>? sessionRecords)
                ? sessionRecords
                : [];
            shapesBySession.TryGetValue(session.SessionKey, out SessionListProjectionShape? shape);
            IReadOnlyList<StoredSessionTurn> projectedTurns = shape?.Turns
                ?? (fallbackTurnsBySession.TryGetValue(session.SessionKey, out IReadOnlyList<StoredSessionTurn>? fallbackTurns) ? fallbackTurns : []);
            IReadOnlyList<Problem> storedProblems = problemsBySession.TryGetValue(session.SessionKey, out List<Problem>? stored) ? stored : [];
            figures.Add(BuildSessionListFigure(session, records, shape?.RequestSpanCount, projectedTurns, storedProblems, pricing));
        }

        return figures;
    }

    /// <summary>
    /// Reads what a session's list figure takes from its projection, for the keyed figures pass:
    /// whether the projection exists, its request span ids, and its turn entries. No context,
    /// schema or timeline row is read.
    /// </summary>
    /// <param name="filter">The <c>IN (…)</c> list binding the session keys.</param>
    /// <param name="parameters">Parameter values the read binds.</param>
    /// <returns>Each named session that has a projection, by session id.</returns>
    private protected Dictionary<string, SessionListProjectionShape> QuerySessionListProjectionShapes(string filter, Dictionary<string, object?> parameters)
    {
        HashSet<string> projectedSessionIds = [];
        foreach (string sessionId in QueryRows<string>(
                     $"SELECT sp.session_id FROM session_projection sp WHERE sp.session_id IN ({filter})",
                     parameters,
                     static reader => reader.GetString(0)))
        {
            _ = projectedSessionIds.Add(sessionId);
        }

        Dictionary<string, List<string>> requestsBySession = new(StringComparer.Ordinal);
        foreach ((string SessionId, string RequestSpanId) row in QueryRows<(string SessionId, string RequestSpanId)>(
                     $"SELECT session_id, request_span_id FROM session_request WHERE session_id IN ({filter}) ORDER BY session_id ASC, position ASC",
                     parameters,
                     static reader => (reader.GetString(0), reader.GetString(1))))
        {
            GetOrCreateList(requestsBySession, row.SessionId).Add(row.RequestSpanId);
        }

        Dictionary<string, List<StoredSessionTurn>> turnsBySession = new(StringComparer.Ordinal);
        foreach ((string SessionId, int Position, string SpanId) row in QueryRows<(string SessionId, int Position, string SpanId)>(
                     $"SELECT session_id, position, span_id FROM session_turn WHERE session_id IN ({filter}) ORDER BY session_id ASC, position ASC",
                     parameters,
                     static reader => (reader.GetString(0), reader.GetInt32(1), reader.GetString(2))))
        {
            GetOrCreateList(turnsBySession, row.SessionId).Add(new StoredSessionTurn(row.SessionId, row.Position, row.SpanId));
        }

        Dictionary<string, SessionListProjectionShape> shapes = new(projectedSessionIds.Count, StringComparer.Ordinal);
        foreach (string sessionId in projectedSessionIds)
        {
            shapes[sessionId] = new SessionListProjectionShape(
                requestsBySession.TryGetValue(sessionId, out List<string>? requests) ? requests.Count : 0,
                turnsBySession.TryGetValue(sessionId, out List<StoredSessionTurn>? turns) ? turns : []);
        }

        return shapes;
    }

    /// <inheritdoc />
    public SessionSummaryFigure? SessionSummaryFigures(string sessionKey, IModelPricingLookup? pricing = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);

        CollectedSession? session = GetSession(sessionKey);
        if (session is null)
        {
            return null;
        }

        SessionSummaryFigure summary = BuildSessionFigures(
            session,
            SessionRecordsContentFree(sessionKey),
            GetSessionProjection(sessionKey),
            GetSessionTurns(sessionKey),
            QuerySessionIngestProblems(sessionKey),
            pricing).Summary;
        return summary with
        {
            SkillInvocations = SkillsInvoked(sessionKey: sessionKey),
            SkillsListed = DistinctListingNames(SessionSkillListings(sessionKey)),
        };
    }

    /// <summary>
    /// Projects skill listing rows onto the distinct names in listing order, or <see langword="null"/>
    /// when the rows carry none — an unmeasured listing is absent, never an empty list.
    /// </summary>
    /// <param name="listings">The session's listing rows in listing order.</param>
    /// <returns>Distinct names in listing order, or <see langword="null"/> when the list is empty.</returns>
    private static List<string>? DistinctListingNames(IReadOnlyList<StoredSkillListing> listings)
    {
        if (listings.Count == 0)
        {
            return null;
        }

        List<string> names = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (StoredSkillListing listing in listings)
        {
            if (!string.IsNullOrWhiteSpace(listing.SkillName) && seen.Add(listing.SkillName))
            {
                names.Add(listing.SkillName);
            }
        }

        return names;
    }

    /// <inheritdoc />
    public IReadOnlyList<SessionReportFigure> SessionReportFigures(IReadOnlyCollection<string> sessionKeys, IModelPricingLookup? pricing = null)
    {
        ArgumentNullException.ThrowIfNull(sessionKeys);
        string[] keys = [.. sessionKeys.Distinct(StringComparer.Ordinal)];
        if (keys.Length == 0)
        {
            return [];
        }

        // One batch each for the named sessions, their content-free record scalars (tool
        // metadata included — the report prices offered and invoked tools), and their stored
        // turns. The report figures are projection-independent, so no projection, problem, or
        // skill read runs, and no statement lists the store's sessions or projections.
        IReadOnlyList<CollectedSession> sessions = QuerySessionsByKeys(keys);
        if (sessions.Count == 0)
        {
            return [];
        }

        List<string> pricedKeys = [.. sessions.Select(static s => s.SessionKey)];
        Dictionary<string, List<CollectedRecord>> recordsBySession = QueryContentFreeRecordsBySession(pricedKeys, includeToolMetadata: true);
        Dictionary<string, IReadOnlyList<StoredSessionTurn>> turnsBySession = QuerySessionTurnsBySession(pricedKeys);

        List<SessionReportFigure> figures = new(sessions.Count);
        foreach (CollectedSession session in sessions)
        {
            IReadOnlyList<CollectedRecord> records = recordsBySession.TryGetValue(session.SessionKey, out List<CollectedRecord>? sessionRecords)
                ? sessionRecords
                : [];
            IReadOnlyList<StoredSessionTurn> turns = turnsBySession.TryGetValue(session.SessionKey, out IReadOnlyList<StoredSessionTurn>? sessionTurns)
                ? sessionTurns
                : [];
            figures.Add(BuildSessionReportFigure(session, records, turns, pricing));
        }

        return figures;
    }

    /// <summary>
    /// Projects one session's report figures from the shared summary builder with the projection
    /// left unread: every field the report prices — the token totals, the tool names, and the two
    /// cost summaries — is computed from the content-free records and the stored turns alone, so
    /// the batched read answers exactly what <see cref="SessionSummaryFigures"/> answers for the
    /// session, byte for byte.
    /// </summary>
    private protected static SessionReportFigure BuildSessionReportFigure(
        CollectedSession session,
        IReadOnlyList<CollectedRecord> records,
        IReadOnlyList<StoredSessionTurn> projectedTurns,
        IModelPricingLookup? pricing)
    {
        SessionSummaryFigure summary = BuildSessionFigures(session, records, null, projectedTurns, [], pricing).Summary;
        return new SessionReportFigure(summary);
    }

    /// <inheritdoc />
    public ReadTimeTurnSummary? TurnFigures(string sessionKey, int turnIndex, IModelPricingLookup? pricing = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        if (turnIndex < 0)
        {
            return null;
        }

        CollectedSession? session = GetSession(sessionKey);
        IReadOnlyList<CollectedRecord> records = SessionRecordsContentFree(sessionKey);
        if (session is null && records.Count == 0)
        {
            return null;
        }

        string harnessId = session is not null ? session.HarnessId : records[0].HarnessId;
        IReadOnlyList<ReadTimeTurnSummary> turns =
            BuildContentFreeTurnSummaries(GetSessionTurns(sessionKey), records, harnessId, pricing);
        return turnIndex < turns.Count ? turns[turnIndex] : null;
    }

    /// <inheritdoc />
    public SessionTurnFigureSet? SessionTurnFigures(string sessionKey, IModelPricingLookup? pricing = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);

        CollectedSession? session = GetSession(sessionKey);
        IReadOnlyList<CollectedRecord> records = SessionRecordsContentFree(sessionKey);
        if (session is null && records.Count == 0)
        {
            return null;
        }

        string harnessId = session is not null ? session.HarnessId : records[0].HarnessId;
        IReadOnlyList<StoredSessionTurn> projectedTurns = GetSessionTurns(sessionKey);
        IReadOnlyList<ReadTimeTurnSummary> turns =
            BuildContentFreeTurnSummaries(projectedTurns, records, harnessId, pricing);
        ReadTimeContextBucketSummary? firstContextBucket = null;
        ReadTimeContextBucketSummary? lastContextBucket = null;
        if (GetSessionProjection(sessionKey)?.Context?.Turns is { Count: > 0 } contextTurns)
        {
            List<StoredSessionContextTurn> orderedContext = [.. contextTurns.OrderBy(static t => t.Position)];
            List<(int Position, CollectedRecord Record)> turnEntries =
                SessionFigureMath.ResolveTurnEntries(projectedTurns, records);
            firstContextBucket = SessionFigureMath.BuildContextBucketSummary(orderedContext[0], turnEntries);
            lastContextBucket = SessionFigureMath.BuildContextBucketSummary(orderedContext[^1], turnEntries);
        }

        return new SessionTurnFigureSet(turns, firstContextBucket, lastContextBucket);
    }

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
