using System.Globalization;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Data.Collector;

namespace KyberDash.Data.Repositories;

/// <summary>
/// Reads one kind of record detail at a time: sources, counts, costs, tool calls, content parts and signals.
/// </summary>
internal sealed class RecordDetailReader : IRecordDetailReader
{
    private readonly IStoreDatabase database;
    private readonly ISessionRecordReader sessionRecords;
    private readonly ISessionProjectionReads projections;

    /// <summary>Creates the reader.</summary>
    /// <param name="database">Database the reads run against.</param>
    /// <param name="sessionRecords">Loads one session's records.</param>
    /// <param name="projections">Reads the precomputed session rows.</param>
    public RecordDetailReader(
        IStoreDatabase database,
        ISessionRecordReader sessionRecords,
        ISessionProjectionReads projections)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(sessionRecords);
        ArgumentNullException.ThrowIfNull(projections);
        this.database = database;
        this.sessionRecords = sessionRecords;
        this.projections = projections;
    }

    private static string BuildSpanFilterWhere(string alias, string? spanId, string? sessionKey, Dictionary<string, object?> parameters)
    {
        List<string> predicates = [];
        if (spanId is not null)
        {
            predicates.Add($"{alias}.span_id = {SqlText.Bind(parameters, spanId)}");
        }

        if (sessionKey is not null)
        {
            predicates.Add($"EXISTS (SELECT 1 FROM record_session_link rsl WHERE rsl.span_id = {alias}.span_id AND rsl.session_key = {SqlText.Bind(parameters, sessionKey)})");
        }

        return predicates.Count > 0 ? " WHERE " + string.Join(" AND ", predicates) : string.Empty;
    }

    private static string BuildContentPartSelect(string alias, string whereClause, string orderBy) =>
        $"SELECT {alias}.span_id, {RecordColumnSql.BuildContentPartColumns(alias)} " +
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
    private static string BuildBudgetedContentPartSelect(string alias, string whereClause, int budget) =>
        "SELECT * FROM (" +
        $"SELECT {alias}.span_id AS span_id, {RecordColumnSql.BuildContentPartColumns(alias)}, " +
        "COALESCE(SUM(COALESCE(length(CAST(cpt.part_text AS BLOB)), 0)) OVER (" +
        $"ORDER BY {alias}.span_id ASC, {alias}.position ASC " +
        "ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS bytes_before " +
        BuildContentPartFrom(alias) +
        $"{whereClause}) WHERE bytes_before < {budget.ToString(CultureInfo.InvariantCulture)} " +
        "ORDER BY span_id ASC, position ASC";

    private static string BuildContentPartFrom(string alias) =>
        $"FROM content_part {alias} " +
        $"LEFT JOIN content_part_text cpt ON cpt.span_id = {alias}.span_id AND cpt.position = {alias}.position " +
        $"LEFT JOIN content_part_withheld cpw ON cpw.span_id = {alias}.span_id AND cpw.position = {alias}.position " +
        $"LEFT JOIN content_part_withheld_tokenizer cpwt ON cpwt.span_id = {alias}.span_id AND cpwt.position = {alias}.position " +
        $"LEFT JOIN content_part_reported_tokens cprt ON cprt.span_id = {alias}.span_id AND cprt.position = {alias}.position " +
        $"LEFT JOIN content_part_server cps ON cps.span_id = {alias}.span_id AND cps.position = {alias}.position " +
        $"LEFT JOIN content_part_role cpr ON cpr.span_id = {alias}.span_id AND cpr.position = {alias}.position " +
        $"LEFT JOIN content_part_residency cpres ON cpres.span_id = {alias}.span_id AND cpres.position = {alias}.position " +
        $"LEFT JOIN content_part_truncation cptr ON cptr.span_id = {alias}.span_id AND cptr.position = {alias}.position";

    private static string BuildToolCallSelect(string alias, string whereClause, string orderBy) =>
        $"SELECT {alias}.span_id, {RecordColumnSql.BuildToolCallColumns(alias)} " +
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

    private static string BuildAgentInvocationSelect(string alias, string whereClause, string orderBy) =>
        $"SELECT {alias}.span_id, {RecordColumnSql.BuildAgentInvocationColumns(alias)} " +
        $"FROM agent_invocation {alias} " +
        $"LEFT JOIN agent_invocation_spawn ais ON ais.span_id = {alias}.span_id " +
        $"LEFT JOIN agent_invocation_outcome aio ON aio.span_id = {alias}.span_id " +
        $"LEFT JOIN agent_invocation_error aie ON aie.span_id = {alias}.span_id" +
        $"{whereClause} {orderBy}";

    /// <inheritdoc />
    public IReadOnlyList<string> Harnesses()
    {
        const string Sql = "SELECT harness_id FROM harness ORDER BY harness_id ASC";
        return database.QueryRows<string>(Sql, new Dictionary<string, object?>(StringComparer.Ordinal), static reader => reader.GetString(0));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSource> Sources(string? harnessId = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string sql = "SELECT source_id, harness_id, source_kind, locator FROM source";
        if (harnessId is not null)
        {
            sql += " WHERE harness_id = " + SqlText.Bind(parameters, harnessId);
        }

        sql += " ORDER BY rowid ASC";
        return database.QueryRows<StoredSource>(sql, parameters, static reader => new StoredSource(
            reader.GetString(reader.GetOrdinal("source_id")),
            new CollectedSource(
                reader.GetString(reader.GetOrdinal("harness_id")),
                StoredVocabulary.ParseSourceKind(reader.GetString(reader.GetOrdinal("source_kind"))),
                reader.GetString(reader.GetOrdinal("locator")))));
    }

    /// <inheritdoc />
    public int CountRecords(string? harnessId = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string sql = "SELECT COUNT(*) AS record_count FROM record";
        if (harnessId is not null)
        {
            sql += " WHERE harness_id = " + SqlText.Bind(parameters, harnessId);
        }

        IReadOnlyList<int> rows = database.QueryRows<int>(sql, parameters, static reader => reader.GetInt32(reader.GetOrdinal("record_count")));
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
        return database.QueryRows<StoredSourceCount>(Sql, new Dictionary<string, object?>(StringComparer.Ordinal), static reader => new StoredSourceCount(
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
        string harnessMarker = SqlText.Bind(parameters, harnessId);
        string sourceMarker = SqlText.Bind(parameters, sourceName);
        string limitMarker = SqlText.Bind(parameters, limit);
        string sql =
            "SELECT rsl.session_key FROM record r " +
            "JOIN record_session_link rsl ON rsl.span_id = r.span_id " +
            "JOIN source src ON src.source_id = r.source_id " +
            $"WHERE src.harness_id = {harnessMarker} AND src.locator = {sourceMarker} " +
            "GROUP BY rsl.session_key " +
            "ORDER BY MAX(r.started_at_utc) DESC, rsl.session_key ASC " +
            $"LIMIT {limitMarker}";
        return database.QueryRows<string>(sql, parameters, static reader => reader.GetString(0));
    }

    /// <inheritdoc />
    public string? SpanPromptText(string spanId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(spanId);

        // One span-scoped pass over the content-part tables in position order: the first
        // non-empty prompt bucket wins, the same parts the timeline's captured-prompt rule
        // chose before the stall fix moved the inspector off the session-wide read.
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string spanMarker = SqlText.Bind(parameters, spanId);
        string sql =
            "SELECT cp.bucket, cpt.part_text " +
            "FROM content_part cp " +
            "LEFT JOIN content_part_text cpt ON cpt.span_id = cp.span_id AND cpt.position = cp.position " +
            $"WHERE cp.span_id = {spanMarker} ORDER BY cp.position ASC";

        foreach ((ContentBucket bucket, string? text) in database.QueryRows<(ContentBucket Bucket, string? Text)>(
                     sql,
                     parameters,
                     static reader => (
                         StoredVocabulary.ParseContentBucket(reader.GetString(reader.GetOrdinal("bucket"))),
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
        return database.QueryRows<StoredSessionAttribution>(Sql, new Dictionary<string, object?>(StringComparer.Ordinal), static reader => new StoredSessionAttribution(
            reader.GetString(reader.GetOrdinal("session_key")),
            reader.GetString(reader.GetOrdinal("harness_id")),
            reader.GetInt32(reader.GetOrdinal("attribution_count"))));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredTokenCount> TokenCounts(string? spanId = null, string? sessionKey = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string whereClause = BuildSpanFilterWhere("rtc", spanId, sessionKey, parameters);
        string sql =
            "SELECT rtc.span_id, rtc.token_class, rtc.token_count " +
            $"FROM record_token_count rtc{whereClause} ORDER BY rtc.rowid ASC";
        return database.QueryRows<StoredTokenCount>(sql, parameters, static reader => new StoredTokenCount(
            reader.GetString(reader.GetOrdinal("span_id")),
            StoredVocabulary.ParseTokenClass(reader.GetString(reader.GetOrdinal("token_class"))),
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
        return database.QueryRows<StoredReportedTotal>(sql, parameters, static reader => new StoredReportedTotal(
            reader.GetString(reader.GetOrdinal("span_id")),
            StoredVocabulary.ParseReportedDirection(reader.GetString(reader.GetOrdinal("direction"))),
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
        return database.QueryRows<StoredReportedCost>(sql, parameters, static reader => new StoredReportedCost(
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
        return database.QueryRows<StoredToolCall>(sql, parameters, static reader => new StoredToolCall(
            reader.GetString(reader.GetOrdinal("span_id")),
            RecordColumnSql.ReadToolCallColumns(reader)));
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
            $"EXISTS (SELECT 1 FROM record_session_link rsl WHERE rsl.span_id = cp.span_id AND rsl.session_key = {SqlText.Bind(criteria, sessionKey)})",
        ];
        if (!string.IsNullOrEmpty(scopedSpan))
        {
            predicates.Add($"cp.span_id = {SqlText.Bind(criteria, scopedSpan)}");
        }

        if (!string.IsNullOrEmpty(part))
        {
            predicates.Add($"cp.bucket = {SqlText.Bind(criteria, part)}");
        }

        string whereClause = " WHERE " + string.Join(" AND ", predicates);
        bool cutInSql = !full && budget > 0;
        string sql = cutInSql
            ? BuildBudgetedContentPartSelect("cp", whereClause, budget)
            : BuildContentPartSelect("cp", whereClause, "ORDER BY cp.span_id ASC, cp.position ASC");

        return database.QueryRows<StoredContentPart>(sql, criteria, static reader => new StoredContentPart(
            reader.GetString(reader.GetOrdinal("span_id")),
            RecordColumnSql.ReadContentPartColumns(reader)));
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
            projections.GetSessionTurns(sessionKey),
            sessionRecords.SessionRecordsContentFree(sessionKey));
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
            $"EXISTS (SELECT 1 FROM record_session_link rsl WHERE rsl.span_id = cp.span_id AND rsl.session_key = {SqlText.Bind(criteria, sessionKey)})",
        ];
        if (!string.IsNullOrEmpty(scopedSpan))
        {
            predicates.Add($"cp.span_id = {SqlText.Bind(criteria, scopedSpan)}");
        }

        if (!string.IsNullOrEmpty(part))
        {
            predicates.Add($"cp.bucket = {SqlText.Bind(criteria, part)}");
        }

        // COUNT over the scoped rows only: no content-text column is selected, so the count read
        // transfers no part text however large the parts are.
        string sql =
            $"SELECT COUNT(*) AS part_count FROM content_part cp WHERE {string.Join(" AND ", predicates)}";

        IReadOnlyList<int> rows = database.QueryRows<int>(sql, criteria, static reader => reader.GetInt32(reader.GetOrdinal("part_count")));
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
        return database.QueryRows<StoredToolDefinition>(sql, parameters, static reader => new StoredToolDefinition(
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
        return database.QueryRows<StoredAgentInvocation>(sql, parameters, static reader => new StoredAgentInvocation(
            reader.GetString(reader.GetOrdinal("span_id")),
            RecordColumnSql.ReadAgentInvocationColumns(reader)));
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
        return database.QueryRows<StoredRecordSignals>(sql, parameters, static reader => new StoredRecordSignals(
            reader.GetString(reader.GetOrdinal("span_id")),
            new CollectedRecordSignals(
                SqlText.ReadNullableString(reader, "message"),
                SqlText.ReadNullableInt64(reader, "failure_count"),
                SqlText.ReadNullableString(reader, "correction_rule"),
                SqlText.ReadNullableInt64(reader, "declared_context_window"))));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSkillInvocation> SkillsInvoked(string? spanId = null, string? sessionKey = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string whereClause = BuildSpanFilterWhere("rsi", spanId, sessionKey, parameters);
        string sql =
            "SELECT rsi.span_id, rsi.skill_name " +
            $"FROM record_skill_invocation rsi{whereClause} ORDER BY rsi.rowid ASC";
        return database.QueryRows<StoredSkillInvocation>(sql, parameters, static reader => new StoredSkillInvocation(
            reader.GetString(reader.GetOrdinal("span_id")),
            reader.GetString(reader.GetOrdinal("skill_name"))));
    }
}
