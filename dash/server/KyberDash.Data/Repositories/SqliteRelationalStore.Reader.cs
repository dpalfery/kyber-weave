using System.Globalization;
using System.Text;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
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

    private protected static string BuildSpanFilterWhere(string alias, string? spanId, string? sessionKey, Dictionary<string, object?> parameters)
    {
        List<string> predicates = [];
        if (spanId is not null)
        {
            predicates.Add($"{alias}.span_id = {Bind(parameters, spanId)}");
        }

        if (sessionKey is not null)
        {
            predicates.Add($"EXISTS (SELECT 1 FROM record_session_link rsl WHERE rsl.span_id = {alias}.span_id AND rsl.session_key = {Bind(parameters, sessionKey)})");
        }

        return predicates.Count > 0 ? " WHERE " + string.Join(" AND ", predicates) : string.Empty;
    }

    private protected static string BuildContentPartSelect(string alias, string whereClause, string orderBy) =>
        $"SELECT {alias}.span_id, {BuildContentPartColumns(alias)} " +
        BuildContentPartFrom(alias) +
        $"{whereClause} {orderBy}";

    /// <summary>
    /// Builds the budgeted content-part read: the scoped rows are wrapped in a subquery whose
    /// window totals the UTF-8 bytes of every part before each row, so SQLite returns only the
    /// rows whose preceding parts stay under <paramref name="budget"/> plus the one row that
    /// crosses it — the same prefix an in-memory cut kept — and the text past the budget never
    /// leaves the database.
    /// </summary>
    /// <param name="alias">Content-part table alias.</param>
    /// <param name="whereClause">Scoped predicate clause, starting with WHERE.</param>
    /// <param name="budget">Maximum UTF-8 bytes of part text to keep.</param>
    private protected static string BuildBudgetedContentPartSelect(string alias, string whereClause, int budget) =>
        "SELECT * FROM (" +
        $"SELECT {alias}.span_id AS span_id, {BuildContentPartColumns(alias)}, " +
        "COALESCE(SUM(COALESCE(length(CAST(cpt.part_text AS BLOB)), 0)) OVER (" +
        $"ORDER BY {alias}.span_id ASC, {alias}.position ASC " +
        "ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS bytes_before " +
        BuildContentPartFrom(alias) +
        $"{whereClause}) WHERE bytes_before < {budget.ToString(CultureInfo.InvariantCulture)} " +
        "ORDER BY span_id ASC, position ASC";

    private protected static string BuildContentPartFrom(string alias) =>
        $"FROM content_part {alias} " +
        $"LEFT JOIN content_part_text cpt ON cpt.span_id = {alias}.span_id AND cpt.position = {alias}.position " +
        $"LEFT JOIN content_part_withheld cpw ON cpw.span_id = {alias}.span_id AND cpw.position = {alias}.position " +
        $"LEFT JOIN content_part_withheld_tokenizer cpwt ON cpwt.span_id = {alias}.span_id AND cpwt.position = {alias}.position " +
        $"LEFT JOIN content_part_reported_tokens cprt ON cprt.span_id = {alias}.span_id AND cprt.position = {alias}.position " +
        $"LEFT JOIN content_part_server cps ON cps.span_id = {alias}.span_id AND cps.position = {alias}.position " +
        $"LEFT JOIN content_part_role cpr ON cpr.span_id = {alias}.span_id AND cpr.position = {alias}.position " +
        $"LEFT JOIN content_part_residency cpres ON cpres.span_id = {alias}.span_id AND cpres.position = {alias}.position " +
        $"LEFT JOIN content_part_truncation cptr ON cptr.span_id = {alias}.span_id AND cptr.position = {alias}.position";

    private protected static string BuildContentPartColumns(string alias) =>
        RecordColumnSql.BuildContentPartColumns(alias);

    private protected static CollectedContentPart ReadContentPartColumns(SqliteDataReader reader) =>
        RecordColumnSql.ReadContentPartColumns(reader);

    private protected static string BuildToolCallSelect(string alias, string whereClause, string orderBy) =>
        $"SELECT {alias}.span_id, {BuildToolCallColumns(alias)} " +
        $"FROM tool_call {alias} " +
        $"LEFT JOIN tool_call_mcp tcm ON tcm.span_id = {alias}.span_id " +
        $"LEFT JOIN tool_call_input_size tcis ON tcis.span_id = {alias}.span_id " +
        $"LEFT JOIN tool_call_input_text tcit ON tcit.span_id = {alias}.span_id " +
        $"LEFT JOIN tool_call_input_fingerprint tcif ON tcif.span_id = {alias}.span_id " +
        $"LEFT JOIN tool_call_input_truncation tcitrc ON tcitrc.span_id = {alias}.span_id " +
        $"LEFT JOIN tool_call_result_size tcrs ON tcrs.span_id = {alias}.span_id " +
        $"LEFT JOIN tool_call_result_text tcrt ON tcrt.span_id = {alias}.span_id " +
        $"LEFT JOIN tool_call_result_truncation tcrtrc ON tcrtrc.span_id = {alias}.span_id " +
        $"LEFT JOIN tool_call_outcome tco ON tco.span_id = {alias}.span_id " +
        $"LEFT JOIN tool_call_error tce ON tce.span_id = {alias}.span_id " +
        $"LEFT JOIN tool_call_error_code tcec ON tcec.span_id = {alias}.span_id " +
        $"LEFT JOIN tool_call_exit_code tcex ON tcex.span_id = {alias}.span_id" +
        $"{whereClause} {orderBy}";

    private protected static string BuildToolCallColumns(string alias) =>
        RecordColumnSql.BuildToolCallColumns(alias);

    private protected static string BuildToolCallMetadataColumns(string alias) =>
        RecordColumnSql.BuildToolCallMetadataColumns(alias);

    private protected static CollectedToolCall ReadToolCallColumns(SqliteDataReader reader) =>
        RecordColumnSql.ReadToolCallColumns(reader);

    private protected static string BuildAgentInvocationSelect(string alias, string whereClause, string orderBy) =>
        $"SELECT {alias}.span_id, {BuildAgentInvocationColumns(alias)} " +
        $"FROM agent_invocation {alias} " +
        $"LEFT JOIN agent_invocation_spawn ais ON ais.span_id = {alias}.span_id " +
        $"LEFT JOIN agent_invocation_outcome aio ON aio.span_id = {alias}.span_id " +
        $"LEFT JOIN agent_invocation_error aie ON aie.span_id = {alias}.span_id" +
        $"{whereClause} {orderBy}";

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
    /// <summary>Initializes this level over <paramref name="lifecycle"/>.</summary>
    /// <param name="lifecycle">Lifecycle of the store.</param>
    private protected SqliteRelationalStoreReadCore(StoreLifecycle lifecycle)
        : base(lifecycle)
    {
    }

    /// <summary>
    /// Resolves whether a paired Droid session's tool rows must come only from the transcript file
    /// (<see langword="true"/>) or only from the plugin (<see langword="false"/>).
    /// </summary>
    /// <param name="parameters">Bound statement parameters, extended with the harness marker.</param>
    /// <param name="sessionKeyMarker">The bound session key marker.</param>
    /// <returns><see langword="null"/> when no Droid pairing applies.</returns>
    private protected bool? ResolveDroidFileSourceOnly(Dictionary<string, object?> parameters, string sessionKeyMarker)
    {
        string harnessMarker = Bind(parameters, ToolCallSourceRule.DroidHarnessId);
        string sql =
            "SELECT " +
            "(SELECT COUNT(*) FROM record_session_link frl " +
            "JOIN record fr ON fr.span_id = frl.span_id JOIN source fsrc ON fsrc.source_id = fr.source_id " +
            $"WHERE frl.session_key = {sessionKeyMarker} AND fr.harness_id = {harnessMarker} AND fsrc.source_kind = 'file') AS file_records, " +
            "(SELECT COUNT(*) FROM record_session_link orl " +
            "JOIN record orr ON orr.span_id = orl.span_id JOIN source osrc ON osrc.source_id = orr.source_id " +
            $"WHERE orl.session_key = {sessionKeyMarker} AND orr.harness_id = {harnessMarker} AND osrc.source_kind = 'otlp') AS otlp_records, " +
            "(SELECT COUNT(*) FROM record_session_link trl " +
            "JOIN record tr ON tr.span_id = trl.span_id JOIN source tsrc ON tsrc.source_id = tr.source_id " +
            $"WHERE trl.session_key = {sessionKeyMarker} AND tr.harness_id = {harnessMarker} AND tsrc.source_kind = 'file' AND tr.op = 'tool.invoke') AS file_tool_records";
        IReadOnlyList<(int FileRecords, int OtlpRecords, int FileToolRecords)> rows =
            QueryRows<(int FileRecords, int OtlpRecords, int FileToolRecords)>(
                sql,
                parameters,
                static reader => (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2)));
        if (rows.Count != 1)
        {
            throw new StoredDataException($"Expected 1 Droid source row for session {sessionKeyMarker}, got {rows.Count.ToString(CultureInfo.InvariantCulture)}.");
        }

        (int fileRecords, int otlpRecords, int fileToolRecords) = rows[0];
        if (fileRecords == 0 || otlpRecords == 0)
        {
            return null;
        }

        return fileToolRecords > 0;
    }

    private protected static void AppendDroidToolSourcePredicate(
        StringBuilder sql,
        bool? fileSourceOnly,
        string recordAlias = "r",
        string sourceAlias = "src")
    {
        if (fileSourceOnly is null)
        {
            return;
        }

        sql.Append(" AND ").Append(recordAlias).Append(".harness_id = '");
        sql.Append(ToolCallSourceRule.DroidHarnessId);
        sql.Append("' AND ").Append(sourceAlias).Append(fileSourceOnly.Value ? ".source_kind = 'file'" : ".source_kind <> 'file'");
    }

    private protected static bool CountsAsDroidToolCall(bool? fileSourceOnly, string harnessId, bool isFileSource) =>
        fileSourceOnly is null
        || (string.Equals(harnessId, ToolCallSourceRule.DroidHarnessId, StringComparison.Ordinal)
            && fileSourceOnly.Value == isFileSource);

    /// <summary>
    /// Appends the ADR 0009 decision 4 predicate dropping the losing source's copy of a call both
    /// source kinds carry. It reads the <c>tc</c> and <c>src</c> aliases of the KW skill-load
    /// selects, and applies after <see cref="AppendDroidToolSourcePredicate"/>. The winning row
    /// must also be a KW load and must itself survive the Droid source choice.
    /// </summary>
    /// <param name="sql">Statement carrying the <c>tc</c> and <c>src</c> aliases.</param>
    /// <param name="sessionKeyMarker">The bound session key marker.</param>
    /// <param name="preferFile">Whether the file row wins a shared call; otherwise the OTLP row does.</param>
    /// <param name="fileSourceOnly">The Droid source choice, or <see langword="null"/> when no pairing applies.</param>
    /// <param name="parameters">Bound statement parameters.</param>
    private protected static void AppendPairedToolCallPredicate(
        StringBuilder sql,
        string sessionKeyMarker,
        bool preferFile,
        bool? fileSourceOnly,
        Dictionary<string, object?> parameters)
    {
        string losingKind = preferFile ? "otlp" : "file";
        string winningKind = preferFile ? "file" : "otlp";
        sql.Append(" AND NOT (src.source_kind = '");
        sql.Append(losingKind);
        sql.Append("' AND tc.call_id <> '' AND EXISTS (SELECT 1 FROM tool_call ptc ");
        sql.Append("JOIN record pr ON pr.span_id = ptc.span_id ");
        sql.Append("JOIN source psrc ON psrc.source_id = pr.source_id ");
        sql.Append("LEFT JOIN tool_call_mcp ptcm ON ptcm.span_id = ptc.span_id ");
        sql.Append("JOIN record_session_link prsl ON prsl.span_id = ptc.span_id ");
        sql.Append(CultureInfo.InvariantCulture, $"WHERE prsl.session_key = {sessionKeyMarker} AND ptc.call_id = tc.call_id AND psrc.source_kind = '{winningKind}'");
        AppendDroidToolSourcePredicate(sql, fileSourceOnly, recordAlias: "pr", sourceAlias: "psrc");
        AppendKwSkillLoadCondition(sql, callAlias: "ptc", mcpAlias: "ptcm", parameters);
        sql.Append(')');
        sql.Append(')');
    }

    /// <summary>
    /// The unsplit tool names a KW skill load is recorded under (D17). Together with the MCP
    /// split rule in <see cref="AppendSessionKwLoadPredicate"/>, this list is the statement's
    /// whole load filter, so the page and the total answer from SQL.
    /// </summary>
    private protected static readonly string[] KwSkillLoadToolNames =
    [
        "mcp__kw-docs__load_skill",
        "mcp__kw_docs__load_skill",
        "kw-docs_load_skill",
        "kw-docs__load_skill",
        "kw-docs/load_skill",
        "mcp__kyber-weave__load_skill",
        "mcp__kyber_weave__load_skill",
    ];

    /// <summary>Appends the D17 load condition over one tool-call row's aliases.</summary>
    private protected static void AppendKwSkillLoadCondition(
        StringBuilder sql,
        string callAlias,
        string mcpAlias,
        Dictionary<string, object?> parameters)
    {
        string unsplitNames = string.Join(", ", KwSkillLoadToolNames.Select(name => Bind(parameters, name)));
        sql.Append(" AND (((").Append(mcpAlias).Append(".server_name IS NOT NULL OR ").Append(mcpAlias).Append(".server_tool_name IS NOT NULL) ");
        sql.Append("AND LOWER(REPLACE(COALESCE(").Append(mcpAlias).Append(".server_name, ''), '_', '-')) IN ('kw-docs', 'kyber-weave') ");
        sql.Append("AND ").Append(mcpAlias).Append(".server_tool_name = 'load_skill') ");
        sql.Append(CultureInfo.InvariantCulture, $"OR ({mcpAlias}.server_name IS NULL AND {mcpAlias}.server_tool_name IS NULL AND {callAlias}.tool_name IN ({unsplitNames}))");
        sql.Append(')');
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
    public IReadOnlyList<string> Harnesses()
    {
        const string Sql = "SELECT harness_id FROM harness ORDER BY harness_id ASC";
        return QueryRows<string>(Sql, new Dictionary<string, object?>(StringComparer.Ordinal), static reader => reader.GetString(0));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSource> Sources(string? harnessId = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string sql = "SELECT source_id, harness_id, source_kind, locator FROM source";
        if (harnessId is not null)
        {
            sql += " WHERE harness_id = " + Bind(parameters, harnessId);
        }

        sql += " ORDER BY rowid ASC";
        return QueryRows<StoredSource>(sql, parameters, static reader => new StoredSource(
            reader.GetString(reader.GetOrdinal("source_id")),
            new CollectedSource(
                reader.GetString(reader.GetOrdinal("harness_id")),
                ParseSourceKind(reader.GetString(reader.GetOrdinal("source_kind"))),
                reader.GetString(reader.GetOrdinal("locator")))));
    }

    /// <inheritdoc />
    public int CountRecords(string? harnessId = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string sql = "SELECT COUNT(*) AS record_count FROM record";
        if (harnessId is not null)
        {
            sql += " WHERE harness_id = " + Bind(parameters, harnessId);
        }

        IReadOnlyList<int> rows = QueryRows<int>(sql, parameters, static reader => reader.GetInt32(reader.GetOrdinal("record_count")));
        if (rows.Count != 1)
        {
            throw new StoredDataException($"Expected single scalar row from record count query, got {rows.Count}.");
        }

        return rows[0];
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSourceCount> SourceRecordCounts()
    {
        const string Sql =
            "SELECT source_id, COUNT(*) AS source_record_count FROM record " +
            "WHERE source_id IS NOT NULL GROUP BY source_id ORDER BY source_id ASC";
        return QueryRows<StoredSourceCount>(Sql, new Dictionary<string, object?>(StringComparer.Ordinal), static reader => new StoredSourceCount(
            reader.GetString(reader.GetOrdinal("source_id")),
            reader.GetInt32(reader.GetOrdinal("source_record_count"))));
    }

    /// <inheritdoc />
    public IReadOnlyList<string> SessionKeysWithRecordSource(string harnessId, string sourceName, int limit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(harnessId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        // Grouped by session key so each key appears once, with its newest record timestamp
        // driving the order. Started-at values are written in one fixed ISO-8601 format, so the
        // textual MAX orders chronologically.
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string harnessMarker = Bind(parameters, harnessId);
        string sourceMarker = Bind(parameters, sourceName);
        string limitMarker = Bind(parameters, limit);
        string sql =
            "SELECT rsl.session_key FROM record r " +
            "JOIN record_session_link rsl ON rsl.span_id = r.span_id " +
            "JOIN source src ON src.source_id = r.source_id " +
            $"WHERE src.harness_id = {harnessMarker} AND src.locator = {sourceMarker} " +
            "GROUP BY rsl.session_key " +
            "ORDER BY MAX(r.started_at_utc) DESC, rsl.session_key ASC " +
            $"LIMIT {limitMarker}";
        return QueryRows<string>(sql, parameters, static reader => reader.GetString(0));
    }

    /// <inheritdoc />
    public CollectedRecord? RecordContentFree(string spanId) =>
        recordReader.RecordContentFree(spanId);

    /// <inheritdoc />
    public string? SpanPromptText(string spanId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(spanId);

        // One span-scoped pass over the content-part tables in position order: the first
        // non-empty prompt bucket wins, the same parts the timeline's captured-prompt rule
        // chose before the stall fix moved the inspector off the session-wide read.
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string spanMarker = Bind(parameters, spanId);
        string sql =
            "SELECT cp.bucket, cpt.part_text " +
            "FROM content_part cp " +
            "LEFT JOIN content_part_text cpt ON cpt.span_id = cp.span_id AND cpt.position = cp.position " +
            $"WHERE cp.span_id = {spanMarker} ORDER BY cp.position ASC";

        foreach ((ContentBucket bucket, string? text) in QueryRows<(ContentBucket Bucket, string? Text)>(
                     sql,
                     parameters,
                     static reader => (
                         ParseContentBucket(reader.GetString(reader.GetOrdinal("bucket"))),
                         reader.IsDBNull(reader.GetOrdinal("part_text")) ? null : reader.GetString(reader.GetOrdinal("part_text")))))
        {
            if (bucket is not (ContentBucket.UserPrompt or ContentBucket.UserMessage or ContentBucket.ConversationHistory))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            return text;
        }

        return null;
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionAttribution> SessionAttributions()
    {
        const string Sql =
            "SELECT rsl.session_key, r.harness_id, COUNT(*) AS attribution_count " +
            "FROM record r JOIN record_session_link rsl ON rsl.span_id = r.span_id " +
            "GROUP BY rsl.session_key, r.harness_id " +
            "ORDER BY rsl.session_key ASC, r.harness_id ASC";
        return QueryRows<StoredSessionAttribution>(Sql, new Dictionary<string, object?>(StringComparer.Ordinal), static reader => new StoredSessionAttribution(
            reader.GetString(reader.GetOrdinal("session_key")),
            reader.GetString(reader.GetOrdinal("harness_id")),
            reader.GetInt32(reader.GetOrdinal("attribution_count"))));
    }

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> SessionRecordsForRebuild(string sessionKey) =>
        recordReader.SessionRecordsForRebuild(sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> AllSessionRecordsForMaintenance() =>
        recordReader.AllSessionRecordsForMaintenance();

    /// <inheritdoc />
    public IReadOnlyList<StoredTokenCount> TokenCounts(string? spanId = null, string? sessionKey = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string whereClause = BuildSpanFilterWhere("rtc", spanId, sessionKey, parameters);
        string sql =
            "SELECT rtc.span_id, rtc.token_class, rtc.token_count " +
            $"FROM record_token_count rtc{whereClause} ORDER BY rtc.rowid ASC";
        return QueryRows<StoredTokenCount>(sql, parameters, static reader => new StoredTokenCount(
            reader.GetString(reader.GetOrdinal("span_id")),
            ParseTokenClass(reader.GetString(reader.GetOrdinal("token_class"))),
            reader.GetInt64(reader.GetOrdinal("token_count"))));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredReportedTotal> ReportedTotals(string? spanId = null, string? sessionKey = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string whereClause = BuildSpanFilterWhere("rrt", spanId, sessionKey, parameters);
        string sql =
            "SELECT rrt.span_id, rrt.direction, rrt.token_count " +
            $"FROM record_reported_total rrt{whereClause} ORDER BY rrt.rowid ASC";
        return QueryRows<StoredReportedTotal>(sql, parameters, static reader => new StoredReportedTotal(
            reader.GetString(reader.GetOrdinal("span_id")),
            ParseReportedDirection(reader.GetString(reader.GetOrdinal("direction"))),
            reader.GetInt64(reader.GetOrdinal("token_count"))));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredReportedCost> ReportedCosts(string? spanId = null, string? sessionKey = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string whereClause = BuildSpanFilterWhere("rrc", spanId, sessionKey, parameters);
        string sql =
            "SELECT rrc.span_id, rrc.amount, rrc.currency " +
            $"FROM record_reported_cost rrc{whereClause} ORDER BY rrc.rowid ASC";
        return QueryRows<StoredReportedCost>(sql, parameters, static reader => new StoredReportedCost(
            reader.GetString(reader.GetOrdinal("span_id")),
            reader.GetDouble(reader.GetOrdinal("amount")),
            reader.GetString(reader.GetOrdinal("currency"))));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredToolCall> ToolCalls(string? spanId = null, string? sessionKey = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string whereClause = BuildSpanFilterWhere("tc", spanId, sessionKey, parameters);
        string sql = BuildToolCallSelect("tc", whereClause, "ORDER BY tc.rowid ASC");
        return QueryRows<StoredToolCall>(sql, parameters, static reader => new StoredToolCall(
            reader.GetString(reader.GetOrdinal("span_id")),
            ReadToolCallColumns(reader)));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredContentPart> TurnContentParts(
        string sessionKey,
        int? turnIndex = null,
        string? spanId = null,
        string? part = null,
        int budget = 0,
        bool full = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);

        string? scopedSpan = spanId;
        if (string.IsNullOrEmpty(scopedSpan) && turnIndex.HasValue)
        {
            scopedSpan = ResolveTurnContentSpan(sessionKey, turnIndex.Value);
            if (scopedSpan is null)
            {
                return [];
            }
        }

        Dictionary<string, object?> criteria = new(StringComparer.Ordinal);
        List<string> predicates =
        [
            $"EXISTS (SELECT 1 FROM record_session_link rsl WHERE rsl.span_id = cp.span_id AND rsl.session_key = {Bind(criteria, sessionKey)})",
        ];
        if (!string.IsNullOrEmpty(scopedSpan))
        {
            predicates.Add($"cp.span_id = {Bind(criteria, scopedSpan)}");
        }

        if (!string.IsNullOrEmpty(part))
        {
            predicates.Add($"cp.bucket = {Bind(criteria, part)}");
        }

        string whereClause = " WHERE " + string.Join(" AND ", predicates);
        bool cutInSql = !full && budget > 0;
        string sql = cutInSql
            ? BuildBudgetedContentPartSelect("cp", whereClause, budget)
            : BuildContentPartSelect("cp", whereClause, "ORDER BY cp.span_id ASC, cp.position ASC");

        return QueryRows<StoredContentPart>(sql, criteria, static reader => new StoredContentPart(
            reader.GetString(reader.GetOrdinal("span_id")),
            ReadContentPartColumns(reader)));
    }

    /// <summary>
    /// Resolves a turn index to the span the turn figures answer for that index, so the content
    /// read is scoped to the same turn the summary already priced.
    /// </summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <param name="turnIndex">Zero-based turn index.</param>
    /// <returns>The turn's span identifier, or <see langword="null"/> when the index is outside the session.</returns>
    private string? ResolveTurnContentSpan(string sessionKey, int turnIndex)
    {
        if (turnIndex < 0)
        {
            return null;
        }

        IReadOnlyList<(int Position, CollectedRecord Record)> turns = SessionFigureMath.ResolveTurnEntries(
            GetSessionTurns(sessionKey),
            SessionRecordsContentFree(sessionKey));
        return turnIndex < turns.Count ? turns[turnIndex].Record.RecordId : null;
    }

    /// <inheritdoc />
    public int TurnContentPartCount(
        string sessionKey,
        int? turnIndex = null,
        string? spanId = null,
        string? part = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);

        string? scopedSpan = spanId;
        if (string.IsNullOrEmpty(scopedSpan) && turnIndex.HasValue)
        {
            scopedSpan = ResolveTurnContentSpan(sessionKey, turnIndex.Value);
            if (scopedSpan is null)
            {
                return 0;
            }
        }

        Dictionary<string, object?> criteria = new(StringComparer.Ordinal);
        List<string> predicates =
        [
            $"EXISTS (SELECT 1 FROM record_session_link rsl WHERE rsl.span_id = cp.span_id AND rsl.session_key = {Bind(criteria, sessionKey)})",
        ];
        if (!string.IsNullOrEmpty(scopedSpan))
        {
            predicates.Add($"cp.span_id = {Bind(criteria, scopedSpan)}");
        }

        if (!string.IsNullOrEmpty(part))
        {
            predicates.Add($"cp.bucket = {Bind(criteria, part)}");
        }

        // COUNT over the scoped rows only: no content-text column is selected, so the count read
        // transfers no part text however large the parts are.
        string sql =
            $"SELECT COUNT(*) AS part_count FROM content_part cp WHERE {string.Join(" AND ", predicates)}";

        IReadOnlyList<int> rows = QueryRows<int>(sql, criteria, static reader => reader.GetInt32(reader.GetOrdinal("part_count")));
        return rows.Count == 0 ? 0 : rows[0];
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredToolDefinition> ToolDefinitions(string? spanId = null, string? sessionKey = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string whereClause = BuildSpanFilterWhere("td", spanId, sessionKey, parameters);
        string sql =
            "SELECT td.span_id, td.position, td.tool_name, tds.server_name, td.schema_tokens, " +
            "tdt.tokenizer, tdt.is_model_own " +
            "FROM tool_definition td " +
            "LEFT JOIN tool_definition_server tds ON tds.span_id = td.span_id AND tds.position = td.position " +
            "LEFT JOIN tool_definition_tokenizer tdt ON tdt.span_id = td.span_id AND tdt.position = td.position" +
            $"{whereClause} ORDER BY td.span_id ASC, td.position ASC";
        return QueryRows<StoredToolDefinition>(sql, parameters, static reader => new StoredToolDefinition(
            reader.GetString(reader.GetOrdinal("span_id")),
            new CollectedToolDefinition(
                reader.GetInt32(reader.GetOrdinal("position")),
                reader.GetString(reader.GetOrdinal("tool_name")),
                reader.IsDBNull(reader.GetOrdinal("server_name")) ? null : reader.GetString(reader.GetOrdinal("server_name")),
                reader.GetInt64(reader.GetOrdinal("schema_tokens")),
                reader.IsDBNull(reader.GetOrdinal("tokenizer")) ? null : reader.GetString(reader.GetOrdinal("tokenizer")),
                !reader.IsDBNull(reader.GetOrdinal("is_model_own")) && reader.GetInt64(reader.GetOrdinal("is_model_own")) == 1L)));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredAgentInvocation> AgentInvocations(string? spanId = null, string? sessionKey = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string whereClause = BuildSpanFilterWhere("ai", spanId, sessionKey, parameters);
        string sql = BuildAgentInvocationSelect("ai", whereClause, "ORDER BY ai.rowid ASC");
        return QueryRows<StoredAgentInvocation>(sql, parameters, static reader => new StoredAgentInvocation(
            reader.GetString(reader.GetOrdinal("span_id")),
            ReadAgentInvocationColumns(reader)));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredRecordSignals> RecordSignals(string? spanId = null, string? sessionKey = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string filterClause = BuildSpanFilterWhere("sig", spanId, sessionKey, parameters);
        string sql =
            "WITH candidate_spans(span_id) AS (" +
            "SELECT span_id FROM record_error UNION " +
            "SELECT span_id FROM record_edit_failure UNION " +
            "SELECT span_id FROM record_correction UNION " +
            "SELECT span_id FROM record_declared_context_window" +
            ") " +
            "SELECT sig.span_id, re.message, ref.failure_count, rcr.correction_rule, rdcw.declared_context_window " +
            "FROM candidate_spans sig " +
            "LEFT JOIN record_error re ON re.span_id = sig.span_id " +
            "LEFT JOIN record_edit_failure ref ON ref.span_id = sig.span_id " +
            "LEFT JOIN record_correction_rule rcr ON rcr.span_id = sig.span_id " +
            "LEFT JOIN record_declared_context_window rdcw ON rdcw.span_id = sig.span_id" +
            $"{filterClause} ORDER BY sig.span_id ASC";
        return QueryRows<StoredRecordSignals>(sql, parameters, static reader => new StoredRecordSignals(
            reader.GetString(reader.GetOrdinal("span_id")),
            new CollectedRecordSignals(
                ReadNullableString(reader, "message"),
                ReadNullableInt64(reader, "failure_count"),
                ReadNullableString(reader, "correction_rule"),
                ReadNullableInt64(reader, "declared_context_window"))));
    }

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
    private protected readonly SessionSectionReader sectionReader;

    /// <summary>Initializes this level over <paramref name="lifecycle"/>.</summary>
    /// <param name="lifecycle">Lifecycle of the store.</param>
    private protected SqliteRelationalStoreReadFigureBase(StoreLifecycle lifecycle)
        : base(lifecycle)
    {
        sectionReader = new SessionSectionReader(lifecycle.Database);
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSkillInvocation> SkillsInvoked(string? spanId = null, string? sessionKey = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string whereClause = BuildSpanFilterWhere("rsi", spanId, sessionKey, parameters);
        string sql =
            "SELECT rsi.span_id, rsi.skill_name " +
            $"FROM record_skill_invocation rsi{whereClause} ORDER BY rsi.rowid ASC";
        return QueryRows<StoredSkillInvocation>(sql, parameters, static reader => new StoredSkillInvocation(
            reader.GetString(reader.GetOrdinal("span_id")),
            reader.GetString(reader.GetOrdinal("skill_name"))));
    }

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
    public SessionToolFigureSet SessionToolFigures(string sessionKey, IModelPricingLookup? pricing = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string key = Bind(parameters, sessionKey);

        // One query per tagged select: the two identity columns the unused-range pricing
        // resolves (the session's harness and its first turn model), the tool-call metadata, the
        // tool-definition metadata, and the stored schema projection. No content column, no
        // content-text table, no timeline, and no context row is touched.
        string? harnessId = QuerySingleNullableString(
            $"SELECT s.harness_id FROM session s WHERE s.session_id = {key}",
            parameters);
        string? primaryModel = QuerySingleNullableString(
            "SELECT rm.model_id FROM record_session_link rsl JOIN record r ON r.span_id = rsl.span_id " +
            "JOIN record_model rm ON rm.span_id = r.span_id " +
            $"WHERE rsl.session_key = {key} AND r.op = 'llm.invoke' " +
            "ORDER BY r.started_at_utc ASC, r.span_id ASC LIMIT 1",
            parameters);

        SessionToolCallAggregate toolCalls = ReadSessionToolCalls(parameters, key);
        SessionToolDefinitionAggregate definitions = ReadSessionToolDefinitions(parameters, key);
        List<StoredSchemaRankedTool> rankedTools = ReadSessionSchemaRankedTools(parameters, key);
        List<StoredSchemaServerTokens> schemaServers = ReadSessionSchemaServers(parameters, key);
        (StoredSessionSchema? schema, string? schemaUnmeasurableReason) = ReadSessionSchema(
            parameters,
            key,
            rankedTools,
            schemaServers);

        // The residency helpers price the stored schema only, so the read carries the schema in a
        // minimal projection shape instead of reading the session's whole projection.
        StoredSessionProjection? projection = ToolFigureMath.BuildSchemaProjection(sessionKey, schema);

        List<ReadTimeSessionToolSummary> tools = ToolFigureMath.BuildToolSummaries(
            projection,
            schema?.TurnCount ?? 0,
            definitions.DefStats,
            toolCalls.ToolsInvoked,
            toolCalls.InvCounts,
            toolCalls.ErrCounts);
        List<ReadTimeSessionServerSummary> servers = ToolFigureMath.BuildServerSummaries(projection, tools);
        UnusedSchemaRange? unusedRange = ToolFigureMath.ResolveUnusedRange(
            projection,
            harnessId ?? string.Empty,
            primaryModel is null ? [] : [primaryModel],
            pricing);
        List<StoredSchemaServerTokens> byServer = ToolFigureMath.BuildServerTokens(schema, tools);
        (long? maxCost, long residentCostTotal, int unusedCount) = ToolFigureMath.SummarizeTools(tools);

        return new SessionToolFigureSet(
            Tools: tools,
            Servers: servers,
            ToolsOffered: definitions.ToolsOffered,
            UnusedRange: unusedRange,
            ByServer: byServer,
            MaxCost: maxCost,
            ResidentCostTotal: residentCostTotal,
            InvocationCount: toolCalls.ToolCallTotal,
            UnusedCount: unusedCount,
            DefinitionsSpanId: definitions.DefinitionsSpanId,
            SchemaMeasurable: schema is not null,
            SchemaUnmeasurableReason: schemaUnmeasurableReason);
    }

    private protected string? QuerySingleNullableString(string sql, Dictionary<string, object?> parameters)
    {
        IReadOnlyList<string?> rows = QueryRows<string?>(
            sql,
            parameters,
            static reader => reader.IsDBNull(0) ? null : reader.GetString(0));
        return rows.Count == 0 ? null : rows[0];
    }

    private protected SessionToolCallAggregate ReadSessionToolCalls(Dictionary<string, object?> parameters, string key)
    {
        bool? fileSourceOnly = ResolveDroidFileSourceOnly(parameters, key);
        IReadOnlyList<(string CallId, string ToolName, bool? Succeeded, string? Error, string HarnessId, SourceKind Kind)> rows =
            QueryRows<(string CallId, string ToolName, bool? Succeeded, string? Error, string HarnessId, SourceKind Kind)>(
                "SELECT tc.call_id, tc.tool_name, oco.succeeded, terr.message, r.harness_id, src.source_kind FROM tool_call tc " +
                $"JOIN record_session_link rsl ON rsl.span_id = tc.span_id AND rsl.session_key = {key} " +
                "JOIN record r ON r.span_id = tc.span_id " +
                "JOIN source src ON src.source_id = r.source_id " +
                "LEFT JOIN tool_call_outcome oco ON oco.span_id = tc.span_id " +
                "LEFT JOIN tool_call_error terr ON terr.span_id = tc.span_id ORDER BY tc.rowid ASC",
                parameters,
                static reader => (
                    reader.GetString(reader.GetOrdinal("call_id")),
                    reader.GetString(reader.GetOrdinal("tool_name")),
                    reader.IsDBNull(reader.GetOrdinal("succeeded")) ? null : reader.GetInt64(reader.GetOrdinal("succeeded")) == 1L,
                    reader.IsDBNull(reader.GetOrdinal("message")) ? null : reader.GetString(reader.GetOrdinal("message")),
                    reader.GetString(reader.GetOrdinal("harness_id")),
                    ParseSourceKind(reader.GetString(reader.GetOrdinal("source_kind")))));

        // The Droid source choice runs first, so shared ids are computed only from the rows it kept.
        List<(string CallId, string ToolName, bool? Succeeded, string? Error, string HarnessId, SourceKind Kind)> kept =
        [
            .. rows.Where(row => CountsAsDroidToolCall(fileSourceOnly, row.HarnessId, row.Kind == SourceKind.File)),
        ];
        HashSet<string> sharedCallIds = PairedToolCall.SharedCallIds(
            kept.Select(static row => ((string?)row.CallId, row.Kind == SourceKind.File)));
        int toolCallTotal = 0;
        List<string> toolsInvoked = [];
        HashSet<string> seenInvokedTools = new(StringComparer.Ordinal);
        Dictionary<string, int> invCounts = new(StringComparer.Ordinal);
        Dictionary<string, int> errCounts = new(StringComparer.Ordinal);
        foreach ((string callId, string toolName, bool? succeeded, string? error, _, SourceKind kind) in kept)
        {
            bool isFileSource = kind == SourceKind.File;
            if (!PairedToolCall.Counts(sharedCallIds, callId, isFileSource, preferFile: false))
            {
                continue;
            }

            toolCallTotal++;
            if (seenInvokedTools.Add(toolName))
            {
                toolsInvoked.Add(toolName);
            }

            invCounts[toolName] = invCounts.GetValueOrDefault(toolName) + 1;
            if (succeeded == false || error is not null)
            {
                errCounts[toolName] = errCounts.GetValueOrDefault(toolName) + 1;
            }
        }

        return new SessionToolCallAggregate(toolCallTotal, toolsInvoked, invCounts, errCounts);
    }

    private protected SessionToolDefinitionAggregate ReadSessionToolDefinitions(Dictionary<string, object?> parameters, string key)
    {
        Dictionary<string, (long SchemaTokens, string? Server, HashSet<string> SpanIds)> defStats = new(StringComparer.Ordinal);
        List<string> toolsOffered = [];
        HashSet<string> seenOfferedTools = new(StringComparer.Ordinal);
        string? definitionsSpanId = null;
        foreach ((string SpanId, string ToolName, long SchemaTokens, string? Server) row in QueryRows<(string SpanId, string ToolName, long SchemaTokens, string? Server)>(
                     "SELECT td.span_id, td.tool_name, td.schema_tokens, tds.server_name FROM tool_definition td " +
                     $"JOIN record_session_link rsl ON rsl.span_id = td.span_id AND rsl.session_key = {key} " +
                     "JOIN record r ON r.span_id = td.span_id " +
                     "LEFT JOIN tool_definition_server tds ON tds.span_id = td.span_id AND tds.position = td.position " +
                     "ORDER BY r.rowid ASC, td.position ASC",
                     parameters,
                     static reader => (
                         reader.GetString(reader.GetOrdinal("span_id")),
                         reader.GetString(reader.GetOrdinal("tool_name")),
                         reader.GetInt64(reader.GetOrdinal("schema_tokens")),
                         reader.IsDBNull(reader.GetOrdinal("server_name")) ? null : reader.GetString(reader.GetOrdinal("server_name")))))
        {
            definitionsSpanId ??= row.SpanId;
            if (seenOfferedTools.Add(row.ToolName))
            {
                toolsOffered.Add(row.ToolName);
            }

            if (!defStats.TryGetValue(row.ToolName, out (long SchemaTokens, string? Server, HashSet<string> SpanIds) existing))
            {
                defStats[row.ToolName] = (row.SchemaTokens, row.Server, new HashSet<string>(StringComparer.Ordinal) { row.SpanId });
            }
            else
            {
                _ = existing.SpanIds.Add(row.SpanId);
                defStats[row.ToolName] = (existing.SchemaTokens, existing.Server ?? row.Server, existing.SpanIds);
            }
        }

        return new SessionToolDefinitionAggregate(toolsOffered, defStats, definitionsSpanId);
    }

    private protected List<StoredSchemaRankedTool> ReadSessionSchemaRankedTools(Dictionary<string, object?> parameters, string key)
    {
        List<StoredSchemaRankedTool> rankedTools = [];
        foreach (StoredSchemaRankedTool ranked in QueryRows<StoredSchemaRankedTool>(
                     "SELECT t.position, t.tool_name, t.cost_tokens, t.invoked, s.server_name " +
                     "FROM session_schema_ranked_tool t " +
                     "LEFT JOIN session_schema_ranked_tool_server s ON s.session_id = t.session_id AND s.position = t.position " +
                     $"WHERE t.session_id = {key} ORDER BY t.position ASC",
                     parameters,
                     static reader => new StoredSchemaRankedTool(
                         Position: reader.GetInt32(reader.GetOrdinal("position")),
                         ToolName: reader.GetString(reader.GetOrdinal("tool_name")),
                         CostTokens: reader.GetInt64(reader.GetOrdinal("cost_tokens")),
                         Invoked: reader.GetInt64(reader.GetOrdinal("invoked")) == 1L,
                         ServerName: reader.IsDBNull(reader.GetOrdinal("server_name")) ? null : reader.GetString(reader.GetOrdinal("server_name")))))
        {
            rankedTools.Add(ranked);
        }

        return rankedTools;
    }

    private protected List<StoredSchemaServerTokens> ReadSessionSchemaServers(Dictionary<string, object?> parameters, string key)
    {
        List<StoredSchemaServerTokens> schemaServers = [];
        foreach (StoredSchemaServerTokens server in QueryRows<StoredSchemaServerTokens>(
                     "SELECT t.server_name, t.tokens FROM session_schema_server t " +
                     $"WHERE t.session_id = {key} ORDER BY t.rowid ASC",
                     parameters,
                     static reader => new StoredSchemaServerTokens(
                         ServerName: reader.GetString(reader.GetOrdinal("server_name")),
                         Tokens: reader.GetInt64(reader.GetOrdinal("tokens")))))
        {
            schemaServers.Add(server);
        }

        return schemaServers;
    }

    private protected (StoredSessionSchema? Schema, string? UnmeasurableReason) ReadSessionSchema(
        Dictionary<string, object?> parameters,
        string key,
        List<StoredSchemaRankedTool> rankedTools,
        List<StoredSchemaServerTokens> schemaServers)
    {
        StoredSessionSchema? schema = null;
        IReadOnlyList<(int InvocationCount, int TurnCount, long? Unused)> schemaRows = QueryRows<(int InvocationCount, int TurnCount, long? Unused)>(
            "SELECT t.invocation_count, t.turn_count, u.token_residencies FROM session_schema t " +
            $"LEFT JOIN session_schema_unused u ON u.session_id = t.session_id WHERE t.session_id = {key}",
            parameters,
            static reader => (
                reader.GetInt32(reader.GetOrdinal("invocation_count")),
                reader.GetInt32(reader.GetOrdinal("turn_count")),
                ReadNullableInt64(reader, "token_residencies")));
        if (schemaRows.Count > 0)
        {
            schema = new StoredSessionSchema(
                InvocationCount: schemaRows[0].InvocationCount,
                TurnCount: schemaRows[0].TurnCount,
                RankedTools: rankedTools,
                Servers: schemaServers,
                UnusedTokenResidencies: schemaRows[0].Unused);
        }

        IReadOnlyList<string?> reasonRows = QueryRows<string?>(
            $"SELECT r.reason FROM session_schema_unmeasurable r WHERE r.session_id = {key}",
            parameters,
            static reader => reader.IsDBNull(0) ? null : reader.GetString(0));
        return (schema, reasonRows.Count == 0 ? null : reasonRows[0]);
    }

    private protected sealed record SessionToolCallAggregate(
        int ToolCallTotal,
        List<string> ToolsInvoked,
        Dictionary<string, int> InvCounts,
        Dictionary<string, int> ErrCounts);

    private protected sealed record SessionToolDefinitionAggregate(
        List<string> ToolsOffered,
        Dictionary<string, (long SchemaTokens, string? Server, HashSet<string> SpanIds)> DefStats,
        string? DefinitionsSpanId);

    /// <inheritdoc />
    public IReadOnlyList<StoredSkillInvocation> SessionSkillFigures(string sessionKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string key = Bind(parameters, sessionKey);
        string sql =
            "SELECT rsi.span_id, rsi.skill_name " +
            "FROM record_skill_invocation rsi " +
            "JOIN record_session_link rsl ON rsl.span_id = rsi.span_id " +
            $"WHERE rsl.session_key = {key} ORDER BY rsi.rowid ASC";
        return QueryRows<StoredSkillInvocation>(sql, parameters, static reader => new StoredSkillInvocation(
            SpanId: reader.GetString(reader.GetOrdinal("span_id")),
            SkillName: reader.GetString(reader.GetOrdinal("skill_name"))));
    }

    /// <inheritdoc />
    public TurnSkillFigure? SessionTurnSkillFigure(string sessionKey, int turnIndex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);

        IReadOnlyList<CollectedRecord> records = SessionRecordsContentFree(sessionKey);
        IReadOnlyList<(int Position, CollectedRecord Record)> turnEntries =
            SessionFigureMath.ResolveTurnEntries(GetSessionTurns(sessionKey), records);
        if (turnIndex < 0 || turnIndex >= turnEntries.Count)
        {
            return null;
        }

        CollectedRecord turnRecord = turnEntries[turnIndex].Record;
        HashSet<string> turnSpans = new(turnEntries.Select(static entry => entry.Record.RecordId), StringComparer.Ordinal);
        IReadOnlyList<StoredSkillListing> listings = SessionSkillListings(sessionKey);
        IReadOnlyList<StoredSkillInvocation> invocations = SessionSkillFigures(sessionKey);

        List<string> listedNames = [.. listings
            .Where(listing => string.Equals(listing.SpanId, turnRecord.RecordId, StringComparison.Ordinal))
            .Select(static listing => listing.SkillName)];
        List<string> invokedNames = [.. invocations
            .Where(invocation => string.Equals(invocation.SpanId, turnRecord.RecordId, StringComparison.Ordinal))
            .Select(static invocation => invocation.SkillName)];

        bool listingOnUnprojected = listings.Any(listing => !turnSpans.Contains(listing.SpanId));

        // The off-turn rows the application judges: each invocation's owning record op decides
        // whether it is a model call the projection may have merged away. The ops come from the
        // records already read, so the number of off-turn invocations adds no query.
        HashSet<string> modelCallSpans = new(
            records.Where(static record => record.Op == RecordOp.LlmInvoke).Select(static record => record.RecordId),
            StringComparer.Ordinal);
        List<UnprojectedSkillInvocation> unprojected = [];
        foreach (StoredSkillInvocation invocation in invocations)
        {
            if (turnSpans.Contains(invocation.SpanId))
            {
                continue;
            }

            unprojected.Add(new UnprojectedSkillInvocation(invocation.SkillName, modelCallSpans.Contains(invocation.SpanId)));
        }

        List<string> projectedInvoked = [.. invocations
            .Where(invocation => turnSpans.Contains(invocation.SpanId))
            .Select(static invocation => invocation.SkillName)
            .Distinct(StringComparer.Ordinal)];

        return new TurnSkillFigure(
            ListedNames: listedNames,
            InvokedNames: invokedNames,
            SessionStoredListing: listings.Count > 0,
            SessionStoredInvocation: invocations.Count > 0,
            ListingOnUnprojectedRecord: listingOnUnprojected,
            UnprojectedInvocations: unprojected,
            ProjectedInvokedNames: projectedInvoked);
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSkillListing> SessionSkillListings(string sessionKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string key = Bind(parameters, sessionKey);
        string sql =
            "SELECT rsk.span_id, rsk.skill_name, COALESCE(st.position, -1) AS turn_position " +
            "FROM record_skill_listing rsk " +
            "JOIN record_session_link rsl ON rsl.span_id = rsk.span_id " +
            "JOIN record r ON r.span_id = rsk.span_id " +
            $"LEFT JOIN session_turn st ON st.span_id = rsk.span_id AND st.session_id = {key} " +
            $"WHERE rsl.session_key = {key} ORDER BY r.rowid ASC, rsk.position ASC";
        return QueryRows<StoredSkillListing>(sql, parameters, static reader =>
        {
            int turn = reader.GetInt32(reader.GetOrdinal("turn_position"));
            return new StoredSkillListing(
                SpanId: reader.GetString(reader.GetOrdinal("span_id")),
                SkillName: reader.GetString(reader.GetOrdinal("skill_name")),
                TurnIndex: turn >= 0 ? turn : null);
        });
    }

    /// <inheritdoc />
    public SessionKwSkillLoadPageResult SessionKwSkillLoads(string sessionKey, int page, int limit, string order = "desc")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        string sqlOrder = NormalizeSortOrderSql(order);
        // The statement reads the tool-call header, its MCP split, the first 1024 characters of
        // its reply and its record's start time for the session's load rows on the page only: the
        // D17 load rule is the statement's filter and the page answers from LIMIT/OFFSET, so a
        // page never reads the reply head of a load outside it. The call's input is never joined:
        // the skill is read from the reply header (D17).
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string key = Bind(parameters, sessionKey);
        bool? fileSourceOnly = ResolveDroidFileSourceOnly(parameters, key);
        StringBuilder sql = new();
        sql.Append("SELECT (SELECT COUNT(*) FROM (SELECT tc.span_id FROM tool_call tc ");
        sql.Append("JOIN record r ON r.span_id = tc.span_id ");
        sql.Append("JOIN source src ON src.source_id = r.source_id ");
        sql.Append("LEFT JOIN tool_call_mcp tcm ON tcm.span_id = tc.span_id ");
        AppendSessionKwLoadPredicate(sql, key, parameters);
        AppendDroidToolSourcePredicate(sql, fileSourceOnly);
        AppendPairedToolCallPredicate(sql, key, preferFile: true, fileSourceOnly, parameters);
        sql.Append(")) AS page_total, ");
        sql.Append("tc.span_id, tc.tool_name, ");
        sql.Append("tcm.server_name, ");
        sql.Append("tcm.server_tool_name, ");
        sql.Append("substr(tcrt.text, 1, 1024) AS reply_head, ");
        sql.Append("r.started_at_utc ");
        sql.Append("FROM tool_call tc ");
        sql.Append("JOIN record r ON r.span_id = tc.span_id ");
        sql.Append("JOIN source src ON src.source_id = r.source_id ");
        sql.Append("LEFT JOIN tool_call_mcp tcm ON tcm.span_id = tc.span_id ");
        sql.Append("LEFT JOIN tool_call_result_text tcrt ON tcrt.span_id = tc.span_id ");
        AppendSessionKwLoadPredicate(sql, key, parameters);
        AppendDroidToolSourcePredicate(sql, fileSourceOnly);
        AppendPairedToolCallPredicate(sql, key, preferFile: true, fileSourceOnly, parameters);
        string limitMarker = Bind(parameters, limit);
        string offsetMarker = Bind(parameters, ((long)page - 1) * limit);
        sql.Append(CultureInfo.InvariantCulture, $" ORDER BY r.started_at_utc {sqlOrder}, tc.rowid {sqlOrder} LIMIT {limitMarker} OFFSET {offsetMarker}");

        IReadOnlyList<StoredKwSkillLoad> results = QueryRows<StoredKwSkillLoad>(
            sql.ToString(),
            parameters,
            static reader => new StoredKwSkillLoad(
                SpanId: reader.GetString(reader.GetOrdinal("span_id")),
                ToolName: reader.GetString(reader.GetOrdinal("tool_name")),
                McpServerName: ReadNullableString(reader, "server_name"),
                McpToolName: ReadNullableString(reader, "server_tool_name"),
                ReplyHead: ReadNullableString(reader, "reply_head"),
                StartedAtUtc: ParseTimestampRequired(reader.GetString(reader.GetOrdinal("started_at_utc")), "record.started_at_utc")));

        StringBuilder countSql = new();
        countSql.Append("SELECT COUNT(*) AS page_total FROM (SELECT tc.span_id FROM tool_call tc ");
        countSql.Append("JOIN record r ON r.span_id = tc.span_id ");
        countSql.Append("JOIN source src ON src.source_id = r.source_id ");
        countSql.Append("LEFT JOIN tool_call_mcp tcm ON tcm.span_id = tc.span_id ");
        AppendSessionKwLoadPredicate(countSql, key, parameters);
        AppendDroidToolSourcePredicate(countSql, fileSourceOnly);
        AppendPairedToolCallPredicate(countSql, key, preferFile: true, fileSourceOnly, parameters);
        countSql.Append(')');
        IReadOnlyList<int> countRows = QueryRows<int>(countSql.ToString(), parameters, static reader => reader.GetInt32(reader.GetOrdinal("page_total")));
        if (countRows.Count != 1)
        {
            throw new StoredDataException($"Expected 1 count row for the session KW skill load page, got {countRows.Count.ToString(CultureInfo.InvariantCulture)}.");
        }

        return new SessionKwSkillLoadPageResult(results, countRows[0]);
    }

    /// <summary>Appends the D17 load predicate selecting a session's KW skill load rows.</summary>
    /// <remarks>
    /// A load is a kw-docs <c>load_skill</c>: with an MCP split, the server name normalized (lower
    /// case, <c>_</c> to <c>-</c>) names kw-docs or kyber-weave (the same server's other registered
    /// name) and the split tool is <c>load_skill</c>; without
    /// one, the tool name is one of the unsplit D17 spellings. Another server's <c>load_skill</c>
    /// is not a load (D17), so the page and the total count loads only. The application
    /// recognizer keeps the final word on each row the page returns.
    /// </remarks>
    private protected static void AppendSessionKwLoadPredicate(StringBuilder sql, string sessionMarker, Dictionary<string, object?> parameters)
    {
        sql.Append(CultureInfo.InvariantCulture, $"WHERE EXISTS (SELECT 1 FROM record_session_link rsl WHERE rsl.span_id = tc.span_id AND rsl.session_key = {sessionMarker}) ");
        AppendKwSkillLoadCondition(sql, callAlias: "tc", mcpAlias: "tcm", parameters);
    }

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
