using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories.TextSql;
using KyberDash.Domain;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories;

/// <summary>Loads sessions and their records, one session at a time or many at once.</summary>
internal sealed class SessionRecordReader : ISessionRecordReader, ISessionRecordBatches
{
    /// <summary>
    /// Joins a record (alias <c>r</c>) to its source row. An inner join, because
    /// <c>record.source_id</c> is a required foreign key: a record always has a source, and one
    /// whose source is deleted is cascaded away with it.
    /// </summary>
    private const string RecordSourceJoin = "JOIN source src ON src.source_id = r.source_id ";

    /// <summary>Left-joins a record (alias <c>r</c>) to its optional response-id and request-id rows.</summary>
    private const string RecordJoinIdJoin =
        "LEFT JOIN record_response_id rrid ON rrid.span_id = r.span_id " +
        "LEFT JOIN record_request_id rqid ON rqid.span_id = r.span_id ";

    /// <summary>The scalar record columns the broad and content-free record reads select.</summary>
    private const string RecordReadColumns =
        "r.span_id, r.harness_id, r.op, r.kind, r.name, r.started_at_utc, r.status, " +
        "rsl.session_key, rp.parent_span_id, rt.trace_id, rm.model_id, re.ended_at_utc, rrd.duration_ms, " +
        "rrc.amount, rrc.currency, rai.agent_instance_id, rerr.message AS error_message, " +
        "ref.failure_count, rcr.correction_rule, rdcw.declared_context_window, " +
        "rrti.token_count AS reported_input, rrto.token_count AS reported_output, " +
        "rrid.response_id, rqid.request_id, " +
        "src.source_kind, src.harness_id AS source_harness_id, src.locator";

    /// <summary>The joins <see cref="RecordReadColumns"/> needs, from <c>record r</c>.</summary>
    private const string RecordReadFrom =
        "FROM record r " +
        RecordSourceJoin +
        RecordJoinIdJoin +
        "LEFT JOIN record_session_link rsl ON rsl.span_id = r.span_id " +
        "LEFT JOIN record_parent rp ON rp.span_id = r.span_id " +
        "LEFT JOIN record_trace rt ON rt.span_id = r.span_id " +
        "LEFT JOIN record_model rm ON rm.span_id = r.span_id " +
        "LEFT JOIN record_end re ON re.span_id = r.span_id " +
        "LEFT JOIN record_reported_duration rrd ON rrd.span_id = r.span_id " +
        "LEFT JOIN record_reported_cost rrc ON rrc.span_id = r.span_id " +
        "LEFT JOIN record_agent_instance rai ON rai.span_id = r.span_id " +
        "LEFT JOIN record_error rerr ON rerr.span_id = r.span_id " +
        "LEFT JOIN record_edit_failure ref ON ref.span_id = r.span_id " +
        "LEFT JOIN record_correction_rule rcr ON rcr.span_id = r.span_id " +
        "LEFT JOIN record_declared_context_window rdcw ON rdcw.span_id = r.span_id " +
        "LEFT JOIN record_reported_total rrti ON rrti.span_id = r.span_id AND rrti.direction = 'input' " +
        "LEFT JOIN record_reported_total rrto ON rrto.span_id = r.span_id AND rrto.direction = 'output'";

    private readonly IStoreDatabase database;

    /// <summary>Creates the reader.</summary>
    /// <param name="database">Database the reads run against.</param>
    public SessionRecordReader(IStoreDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        this.database = database;
    }

    /// <summary>
    /// Reads the session rows for <paramref name="keys"/> in storage order, as one statement would, binding at
    /// most <see cref="SqlText.MaxKeysPerStatement"/> keys per statement. Past one chunk the keys are first put in storage
    /// order, so each chunk's rows (read in storage order) concatenate in the order a single read returns.
    /// </summary>
    /// <param name="keys">Distinct session keys.</param>
    /// <returns>The sessions found, in storage order.</returns>
    public IReadOnlyList<CollectedSession> QuerySessionsByKeys(IReadOnlyList<string> keys)
    {
        if (keys.Count <= SqlText.MaxKeysPerStatement)
        {
            return QuerySessionChunk(keys);
        }

        List<(string Key, long RowId)> stored = [];
        foreach (string[] chunk in keys.Chunk(SqlText.MaxKeysPerStatement))
        {
            Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
            stored.AddRange(database.QueryRows<(string Key, long RowId)>(
                $"SELECT session_id, rowid FROM session WHERE session_id IN ({SqlText.SessionKeyListFilter(chunk, parameters)})",
                parameters,
                static reader => (reader.GetString(0), reader.GetInt64(1))));
        }

        List<CollectedSession> sessions = new(stored.Count);
        foreach (string[] chunk in stored.OrderBy(static row => row.RowId).Select(static row => row.Key).Chunk(SqlText.MaxKeysPerStatement))
        {
            sessions.AddRange(QuerySessionChunk(chunk));
        }

        return sessions;
    }

    private IReadOnlyList<CollectedSession> QuerySessionChunk(IReadOnlyCollection<string> keys)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string filter = SqlText.SessionKeyListFilter(keys, parameters);
        return QuerySessions($"s.session_id IN ({filter})", $"u.session_id IN ({filter})", parameters);
    }

    /// <inheritdoc />
    public List<Problem> QuerySessionIngestProblems(string sessionKey)
    {
        Dictionary<string, List<Problem>> grouped = QuerySessionIngestProblemsBySession([sessionKey]);
        return grouped.TryGetValue(sessionKey, out List<Problem>? problems) ? problems : [];
    }

    /// <inheritdoc />
    public Dictionary<string, IReadOnlyList<StoredSessionTurn>> QuerySessionTurnsBySession(IReadOnlyList<string> sessionKeys) =>
        SqlText.MergeKeyChunks(sessionKeys, QuerySessionTurnsBySessionChunk);

    private Dictionary<string, IReadOnlyList<StoredSessionTurn>> QuerySessionTurnsBySessionChunk(IReadOnlyList<string> sessionKeys)
    {
        Dictionary<string, IReadOnlyList<StoredSessionTurn>> turnsBySession = new(StringComparer.Ordinal);
        if (sessionKeys.Count == 0)
        {
            return turnsBySession;
        }

        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string filter = SqlText.SessionKeyListFilter(sessionKeys, parameters);
        string sql =
            "SELECT session_id, position, span_id FROM session_turn " +
            $"WHERE session_id IN ({filter}) ORDER BY session_id ASC, position ASC";
        Dictionary<string, List<StoredSessionTurn>> grouped = new(StringComparer.Ordinal);
        foreach (StoredSessionTurn turn in database.QueryRows<StoredSessionTurn>(
                     sql,
                     parameters,
                     static reader => new StoredSessionTurn(
                         reader.GetString(reader.GetOrdinal("session_id")),
                         reader.GetInt32(reader.GetOrdinal("position")),
                         reader.GetString(reader.GetOrdinal("span_id")))))
        {
            SqlText.GetOrCreateList(grouped, turn.SessionId).Add(turn);
        }

        foreach (KeyValuePair<string, List<StoredSessionTurn>> entry in grouped)
        {
            turnsBySession[entry.Key] = entry.Value;
        }

        return turnsBySession;
    }

    /// <inheritdoc />
    public Dictionary<string, List<Problem>> QuerySessionIngestProblemsBySession(IReadOnlyList<string> sessionKeys) =>
        SqlText.MergeKeyChunks(sessionKeys, QuerySessionIngestProblemsBySessionChunk);

    private Dictionary<string, List<Problem>> QuerySessionIngestProblemsBySessionChunk(IReadOnlyList<string> sessionKeys)
    {
        Dictionary<string, List<Problem>> problemsBySession = new(StringComparer.Ordinal);
        if (sessionKeys.Count == 0)
        {
            return problemsBySession;
        }

        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string filter = SqlText.SessionKeyListFilter(sessionKeys, parameters);
        string sql =
            "SELECT att.session_key, " +
            "ip.severity, ip.code, ip.message, " +
            "ipl.location, ips.span_id AS problem_span_id, ipst.stack " +
            "FROM ingest_problem ip " +
            "LEFT JOIN ingest_problem_location ipl ON ipl.problem_id = ip.problem_id " +
            "LEFT JOIN ingest_problem_span ips ON ips.problem_id = ip.problem_id " +
            "LEFT JOIN ingest_problem_stack ipst ON ipst.problem_id = ip.problem_id " +
            "JOIN (" +
            $"SELECT session_id AS session_key, problem_id FROM ingest_problem_session WHERE session_id IN ({filter}) UNION " +
            $"SELECT rsl.session_key AS session_key, psp.problem_id FROM ingest_problem_span psp JOIN record_session_link rsl ON rsl.span_id = psp.span_id WHERE rsl.session_key IN ({filter})" +
            ") att ON att.problem_id = ip.problem_id " +
            "ORDER BY att.session_key ASC, ip.problem_id ASC";

        foreach ((string SessionId, Problem Problem) row in database.QueryRows<(string SessionId, Problem Problem)>(
                     sql,
                     parameters,
                     static reader =>
                     {
                         string? location = SqlText.ReadNullableString(reader, "location") ?? SqlText.ReadNullableString(reader, "problem_span_id");
                         return (
                             reader.GetString(reader.GetOrdinal("session_key")),
                             new Problem(
                                 StoredVocabulary.ParseProblemSeverityValue(reader.GetString(reader.GetOrdinal("severity"))),
                                 reader.GetString(reader.GetOrdinal("code")),
                                 reader.GetString(reader.GetOrdinal("message")),
                                 location,
                                 SqlText.ReadNullableString(reader, "stack")));
                     }))
        {
            SqlText.GetOrCreateList(problemsBySession, row.SessionId).Add(row.Problem);
        }

        return problemsBySession;
    }

    /// <summary>
    /// Reads one record row of a record query into a raw record header — the shared parse behind
    /// both the broad record read and the content-free sessions-list read, so both derive from the
    /// same scalar columns.
    /// </summary>
    /// <param name="reader">Reader positioned on a <see cref="RecordReadColumns"/> row.</param>
    private static RawRecordHeader ReadRawRecordHeader(SqliteDataReader reader)
    {
        string? endedRaw = SqlText.ReadNullableString(reader, "ended_at_utc");
        DateTimeOffset? endedAt = endedRaw is null ? null : SqlText.ParseTimestampRequired(endedRaw, "record_end.ended_at_utc");
        CollectedCost? reportedCost = ReadReportedCost(reader);

        return new RawRecordHeader(
            reader.GetString(reader.GetOrdinal("span_id")),
            reader.GetString(reader.GetOrdinal("harness_id")),
            StoredVocabulary.ParseRecordOp(reader.GetString(reader.GetOrdinal("op"))),
            StoredVocabulary.ParseRecordKind(reader.GetString(reader.GetOrdinal("kind"))),
            reader.GetString(reader.GetOrdinal("name")),
            SqlText.ParseTimestampRequired(reader.GetString(reader.GetOrdinal("started_at_utc")), "record.started_at_utc"),
            StoredVocabulary.ParseRecordStatus(reader.GetString(reader.GetOrdinal("status"))),
            SqlText.ReadNullableString(reader, "session_key"),
            SqlText.ReadNullableString(reader, "parent_span_id"),
            SqlText.ReadNullableString(reader, "trace_id"),
            SqlText.ReadNullableString(reader, "model_id"),
            endedAt,
            SqlText.ReadNullableInt64(reader, "duration_ms"),
            reportedCost,
            SqlText.ReadNullableString(reader, "agent_instance_id"),
            new CollectedRecordSignals(
                SqlText.ReadNullableString(reader, "error_message"),
                SqlText.ReadNullableInt64(reader, "failure_count"),
                SqlText.ReadNullableString(reader, "correction_rule"),
                SqlText.ReadNullableInt64(reader, "declared_context_window")),
            SqlText.ReadNullableInt64(reader, "reported_input"),
            SqlText.ReadNullableInt64(reader, "reported_output"),
            ReadRecordSourceName(reader),
            SqlText.ReadNullableString(reader, "response_id"),
            SqlText.ReadNullableString(reader, "request_id"));
    }

    /// <summary>
    /// Reads the three <see cref="RecordSourceColumns"/> of a record row into the record's source
    /// name as the projection rules read it: the locator for an OTLP source, or
    /// <see cref="CanonSynth.FileSourcePrefix"/> followed by the source's harness for a file source.
    /// </summary>
    /// <remarks>
    /// The name comes from the stored <c>source</c> row alone, never from record attributes, so a
    /// record's source is exactly the batch source it was written under. The file form uses the
    /// same prefix constant the file synthesizer stamps, which is what the projector's file-source
    /// test reads.
    /// </remarks>
    /// <param name="reader">Reader positioned on a <see cref="RecordReadColumns"/> row.</param>
    private static string ReadRecordSourceName(SqliteDataReader reader)
    {
        SourceKind kind = StoredVocabulary.ParseSourceKind(reader.GetString(reader.GetOrdinal("source_kind")));
        string harnessId = reader.GetString(reader.GetOrdinal("source_harness_id"));
        string locator = reader.GetString(reader.GetOrdinal("locator"));
        return kind == SourceKind.File ? CanonSynth.FileSourcePrefix + harnessId : locator;
    }

    /// <summary>
    /// Reads every record linked to <paramref name="sessionKeys"/> in one batched, content-free
    /// pass: the same <c>REC</c> and <c>TOK</c> selects the broad record read runs, plus the
    /// tool-definition and tool-call metadata selects, with no <c>content_part</c>, tool
    /// input text, tool result text, agent-invocation, or skill select.
    /// </summary>
    /// <param name="sessionKeys">Canonical session keys whose records are read.</param>
    public Dictionary<string, List<CollectedRecord>> QueryContentFreeRecordsBySession(IReadOnlyList<string> sessionKeys) =>
        SqlText.MergeKeyChunks(sessionKeys, chunk => QueryContentFreeRecordsBySessionChunk(chunk, scopedSpanId: null));

    /// <inheritdoc />
    public Dictionary<string, List<CollectedRecord>> QueryListFigureRecordsBySession(IReadOnlyList<string> sessionKeys) =>
        SqlText.MergeKeyChunks(sessionKeys, chunk => QueryFigureRecordsBySessionChunk(chunk, includeToolNames: false));

    /// <inheritdoc />
    public Dictionary<string, List<CollectedRecord>> QueryReportFigureRecordsBySession(IReadOnlyList<string> sessionKeys) =>
        SqlText.MergeKeyChunks(sessionKeys, chunk => QueryFigureRecordsBySessionChunk(chunk, includeToolNames: true));

    private Dictionary<string, List<CollectedRecord>> QueryFigureRecordsBySessionChunk(IReadOnlyList<string> sessionKeys, bool includeToolNames)
    {
        Dictionary<string, List<CollectedRecord>> recordsBySession = new(StringComparer.Ordinal);
        if (sessionKeys.Count == 0)
        {
            return recordsBySession;
        }

        // These figures read every record of every session named, so each join left out is one
        // lookup per record saved. Only the columns the figures use are selected.
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string keyFilter = SqlText.SessionKeyListFilter(sessionKeys, parameters);
        string linkedSpanIds = $"(SELECT rsl.span_id FROM record_session_link rsl WHERE rsl.session_key IN ({keyFilter}))";
        Dictionary<string, List<CollectedTokenCount>> tokensBySpan = QueryTokensBySpan($" WHERE r.span_id IN {linkedSpanIds}", parameters);
        Dictionary<string, List<CollectedToolDefinition>> offeredBySpan = includeToolNames ? QueryOfferedToolNames(linkedSpanIds, parameters) : [];
        Dictionary<string, CollectedToolCall> callsBySpan = includeToolNames ? QueryCalledToolNames(linkedSpanIds, parameters) : [];
        string sql =
            "SELECT r.span_id, r.harness_id, r.op, r.kind, r.name, r.started_at_utc, r.status, " +
            "rsl.session_key, rp.parent_span_id, rm.model_id, rrc.amount, rrc.currency, " +
            "rrti.token_count AS reported_input, rrto.token_count AS reported_output" +
            (includeToolNames ? ", src.source_kind, src.harness_id AS source_harness_id, src.locator " : " ") +
            "FROM record r " +
            (includeToolNames ? RecordSourceJoin : string.Empty) +
            "JOIN record_session_link rsl ON rsl.span_id = r.span_id " +
            "LEFT JOIN record_parent rp ON rp.span_id = r.span_id " +
            "LEFT JOIN record_model rm ON rm.span_id = r.span_id " +
            "LEFT JOIN record_reported_cost rrc ON rrc.span_id = r.span_id " +
            "LEFT JOIN record_reported_total rrti ON rrti.span_id = r.span_id AND rrti.direction = 'input' " +
            "LEFT JOIN record_reported_total rrto ON rrto.span_id = r.span_id AND rrto.direction = 'output' " +
            $"WHERE rsl.session_key IN ({keyFilter}) ORDER BY r.rowid ASC";
        foreach (CollectedRecord record in database.QueryRows(sql, parameters, reader => ReadFigureRecord(reader, tokensBySpan, offeredBySpan, callsBySpan, includeToolNames)))
        {
            SqlText.GetOrCreateList(recordsBySession, record.SessionKey!).Add(record);
        }

        return recordsBySession;
    }

    private Dictionary<string, List<CollectedToolDefinition>> QueryOfferedToolNames(string spanIds, Dictionary<string, object?> parameters)
    {
        Dictionary<string, List<CollectedToolDefinition>> offeredBySpan = new(StringComparer.Ordinal);
        foreach ((string SpanId, CollectedToolDefinition Tool) row in database.QueryRows<(string SpanId, CollectedToolDefinition Tool)>(
                     "SELECT td.span_id, td.position, td.tool_name FROM tool_definition td " +
                     $"WHERE td.span_id IN {spanIds} ORDER BY td.span_id ASC, td.position ASC",
                     parameters,
                     static reader => (
                         reader.GetString(reader.GetOrdinal("span_id")),
                         new CollectedToolDefinition(
                             reader.GetInt32(reader.GetOrdinal("position")),
                             reader.GetString(reader.GetOrdinal("tool_name")),
                             Server: null,
                             SchemaTokens: 0))))
        {
            SqlText.GetOrCreateList(offeredBySpan, row.SpanId).Add(row.Tool);
        }

        return offeredBySpan;
    }

    private Dictionary<string, CollectedToolCall> QueryCalledToolNames(string spanIds, Dictionary<string, object?> parameters) =>
        database.QueryRows<(string SpanId, CollectedToolCall Call)>(
            $"SELECT tc.span_id, tc.call_id, tc.tool_name FROM tool_call tc WHERE tc.span_id IN {spanIds}",
            parameters,
            static reader => (
                reader.GetString(reader.GetOrdinal("span_id")),
                new CollectedToolCall(
                    reader.GetString(reader.GetOrdinal("call_id")),
                    reader.GetString(reader.GetOrdinal("tool_name")),
                    McpServerName: null,
                    McpToolName: null,
                    Input: null,
                    Result: null,
                    Succeeded: null,
                    Error: null,
                    ExitCode: null)))
            .ToDictionary(static row => row.SpanId, static row => row.Call, StringComparer.Ordinal);

    private static CollectedRecord ReadFigureRecord(
        SqliteDataReader reader,
        Dictionary<string, List<CollectedTokenCount>> tokensBySpan,
        Dictionary<string, List<CollectedToolDefinition>> offeredBySpan,
        Dictionary<string, CollectedToolCall> callsBySpan,
        bool withSource)
    {
        string spanId = reader.GetString(reader.GetOrdinal("span_id"));
        return new CollectedRecord(
            spanId,
            reader.GetString(reader.GetOrdinal("harness_id")),
            StoredVocabulary.ParseRecordOp(reader.GetString(reader.GetOrdinal("op"))),
            StoredVocabulary.ParseRecordKind(reader.GetString(reader.GetOrdinal("kind"))),
            reader.GetString(reader.GetOrdinal("name")),
            SqlText.ParseTimestampRequired(reader.GetString(reader.GetOrdinal("started_at_utc")), "record.started_at_utc"),
            StoredVocabulary.ParseRecordStatus(reader.GetString(reader.GetOrdinal("status"))),
            reader.GetString(reader.GetOrdinal("session_key")),
            SqlText.ReadNullableString(reader, "parent_span_id"),
            TraceId: null,
            SqlText.ReadNullableString(reader, "model_id"),
            EndedAt: null,
            ReportedDurationMs: null,
            tokensBySpan.TryGetValue(spanId, out List<CollectedTokenCount>? tokens) ? tokens : [],
            ReadReportedCost(reader),
            Parts: [],
            Tool: callsBySpan.GetValueOrDefault(spanId),
            Agent: null,
            SkillsInvoked: [],
            AgentInstanceId: null,
            offeredBySpan.TryGetValue(spanId, out List<CollectedToolDefinition>? offered) ? offered : [],
            new CollectedRecordSignals(ErrorMessage: null, EditFailures: null, CorrectionRule: null, DeclaredContextWindow: null),
            SqlText.ReadNullableInt64(reader, "reported_input"),
            SqlText.ReadNullableInt64(reader, "reported_output"),
            withSource ? ReadRecordSourceName(reader) : null);
    }

    private static CollectedCost? ReadReportedCost(SqliteDataReader reader)
    {
        double? amount = SqlText.ReadNullableDouble(reader, "amount");
        string? currency = SqlText.ReadNullableString(reader, "currency");
        return amount.HasValue && currency is not null
            ? new CollectedCost(amount.Value, currency)
            : amount.HasValue || currency is not null
                ? throw new StoredDataException("Partial record_reported_cost row returned.")
                : null;
    }

    private Dictionary<string, List<CollectedTokenCount>> QueryTokensBySpan(string filter, Dictionary<string, object?> parameters)
    {
        Dictionary<string, List<CollectedTokenCount>> tokensBySpan = new(StringComparer.Ordinal);
        foreach ((string SpanId, TokenClass TokenClass, long Count) row in database.QueryRows<(string SpanId, TokenClass TokenClass, long Count)>(
                     "SELECT r.span_id, r.token_class, r.token_count " +
                     $"FROM record_token_count r{filter} ORDER BY r.rowid ASC",
                     parameters,
                     static reader => (
                         reader.GetString(reader.GetOrdinal("span_id")),
                         StoredVocabulary.ParseTokenClass(reader.GetString(reader.GetOrdinal("token_class"))),
                         reader.GetInt64(reader.GetOrdinal("token_count")))))
        {
            SqlText.GetOrCreateList(tokensBySpan, row.SpanId).Add(new CollectedTokenCount(row.TokenClass, row.Count));
        }

        return tokensBySpan;
    }

    private Dictionary<string, List<CollectedRecord>> QueryContentFreeRecordsBySessionChunk(
        IReadOnlyList<string> sessionKeys,
        string? scopedSpanId)
    {
        Dictionary<string, List<CollectedRecord>> recordsBySession = new(StringComparer.Ordinal);
        if (sessionKeys.Count == 0 && scopedSpanId is null)
        {
            return recordsBySession;
        }

        // A span-scoped read filters the record tables by that span alone, so the span inspector
        // pays for one record rather than its session's whole conversation metadata.
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string? spanMarker = scopedSpanId is null ? null : SqlText.Bind(parameters, scopedSpanId);
        string keyFilter = SqlText.SessionKeyListFilter(sessionKeys, parameters);
        string recordFilter = spanMarker is null
            ? $" WHERE rsl.session_key IN ({keyFilter})"
            : $" WHERE r.span_id = {spanMarker}";
        string tokenFilter = spanMarker is null
            ? $" WHERE r.span_id IN (SELECT rsl.span_id FROM record_session_link rsl WHERE rsl.session_key IN ({keyFilter}))"
            : $" WHERE r.span_id = {spanMarker}";
        string linkedSpanIds = spanMarker is null
            ? $"(SELECT rsl.span_id FROM record_session_link rsl WHERE rsl.session_key IN ({keyFilter}))"
            : $"({spanMarker})";

        string recordSql = "SELECT " + RecordReadColumns + " " + RecordReadFrom + recordFilter + " ORDER BY r.rowid ASC";
        List<RawRecordHeader> rawRecords = [.. database.QueryRows(recordSql, parameters, ReadRawRecordHeader)];

        Dictionary<string, List<CollectedTokenCount>> tokensBySpan = QueryTokensBySpan(tokenFilter, parameters);

        Dictionary<string, List<CollectedToolDefinition>> defsBySpan = new(StringComparer.Ordinal);
        Dictionary<string, CollectedToolCall> toolCallsBySpan = new(StringComparer.Ordinal);
        foreach ((string SpanId, CollectedToolDefinition Definition) row in database.QueryRows<(string SpanId, CollectedToolDefinition Definition)>(
                     "SELECT td.span_id, td.position, td.tool_name, tds.server_name, td.schema_tokens, " +
                     "tdt.tokenizer, tdt.is_model_own " +
                     "FROM tool_definition td " +
                     "LEFT JOIN tool_definition_server tds ON tds.span_id = td.span_id AND tds.position = td.position " +
                     "LEFT JOIN tool_definition_tokenizer tdt ON tdt.span_id = td.span_id AND tdt.position = td.position" +
                     $" WHERE td.span_id IN {linkedSpanIds} ORDER BY td.span_id ASC, td.position ASC",
                     parameters,
                     static reader => (
                         reader.GetString(reader.GetOrdinal("span_id")),
                         new CollectedToolDefinition(
                             reader.GetInt32(reader.GetOrdinal("position")),
                             reader.GetString(reader.GetOrdinal("tool_name")),
                             SqlText.ReadNullableString(reader, "server_name"),
                             reader.GetInt64(reader.GetOrdinal("schema_tokens")),
                             SqlText.ReadNullableString(reader, "tokenizer"),
                             !reader.IsDBNull(reader.GetOrdinal("is_model_own")) && reader.GetInt64(reader.GetOrdinal("is_model_own")) == 1L))))
        {
            SqlText.GetOrCreateList(defsBySpan, row.SpanId).Add(row.Definition);
        }

        // The tool-call metadata joins deliberately omit tool_call_input_text and
        // tool_call_result_text: sizes, fingerprints, outcomes, errors, and exit codes are
        // metadata, and those two tables hold the only tool content.
        string toolCallSql =
            "SELECT tc.span_id, " + RecordColumnSql.BuildToolCallMetadataColumns("tc") +
            " FROM tool_call tc " +
            "LEFT JOIN tool_call_mcp tcm ON tcm.span_id = tc.span_id " +
            "LEFT JOIN tool_call_input_size tcis ON tcis.span_id = tc.span_id " +
            "LEFT JOIN tool_call_input_fingerprint tcif ON tcif.span_id = tc.span_id " +
            "LEFT JOIN tool_call_input_truncation tcitrc ON tcitrc.span_id = tc.span_id " +
            "LEFT JOIN tool_call_result_size tcrs ON tcrs.span_id = tc.span_id " +
            "LEFT JOIN tool_call_result_truncation tcrtrc ON tcrtrc.span_id = tc.span_id " +
            "LEFT JOIN tool_call_outcome tco ON tco.span_id = tc.span_id " +
            "LEFT JOIN tool_call_error tce ON tce.span_id = tc.span_id " +
            "LEFT JOIN tool_call_error_code tcec ON tcec.span_id = tc.span_id " +
            "LEFT JOIN tool_call_exit_code tcex ON tcex.span_id = tc.span_id" +
            $" WHERE tc.span_id IN {linkedSpanIds} ORDER BY tc.rowid ASC";
        foreach ((string SpanId, CollectedToolCall Call) row in database.QueryRows<(string SpanId, CollectedToolCall Call)>(
                     toolCallSql,
                     parameters,
                     static reader => (reader.GetString(reader.GetOrdinal("span_id")), RecordColumnSql.ReadToolCallColumns(reader))))
        {
            toolCallsBySpan[row.SpanId] = row.Call;
        }

        foreach (RawRecordHeader header in rawRecords)
        {
            CollectedRecord record = new(
                header.SpanId,
                header.HarnessId,
                header.Op,
                header.Kind,
                header.Name,
                header.StartedAt,
                header.Status,
                header.SessionKey,
                header.ParentSpanId,
                header.TraceId,
                header.Model,
                header.EndedAt,
                header.ReportedDurationMs,
                tokensBySpan.TryGetValue(header.SpanId, out List<CollectedTokenCount>? tokens) ? tokens : [],
                header.ReportedCost,
                Parts: [],
                Tool: toolCallsBySpan.GetValueOrDefault(header.SpanId),
                Agent: null,
                SkillsInvoked: [],
                header.AgentInstanceId,
                defsBySpan.TryGetValue(header.SpanId, out List<CollectedToolDefinition>? defs) ? defs : [],
                header.Signals,
                header.ReportedInputTokens,
                header.ReportedOutputTokens,
                header.SourceName,
                header.ResponseId,
                header.RequestId);
            // A record with no session link is grouped under the empty key rather than dropped,
            // so a span-scoped read still answers it. A session key is never empty, so the
            // session-scoped callers are unaffected.
            string groupingKey = record.SessionKey ?? string.Empty;
            if (!recordsBySession.TryGetValue(groupingKey, out List<CollectedRecord>? sessionRecords))
            {
                sessionRecords = [];
                recordsBySession[groupingKey] = sessionRecords;
            }

            sessionRecords.Add(record);
        }

        return recordsBySession;
    }

    private IReadOnlyList<CollectedRecord> QueryRecords(string? wherePredicate, Dictionary<string, object?> parameters)
    {
        string recordFilter = wherePredicate is null ? string.Empty : $" WHERE {wherePredicate}";
        string childSpanFilter = wherePredicate is null
            ? string.Empty
            : $" WHERE r.span_id IN (SELECT r.span_id FROM record r WHERE {wherePredicate})";
        string partFilter = wherePredicate is null
            ? string.Empty
            : $" WHERE cp.span_id IN (SELECT r.span_id FROM record r WHERE {wherePredicate})";
        string defFilter = wherePredicate is null
            ? string.Empty
            : $" WHERE td.span_id IN (SELECT r.span_id FROM record r WHERE {wherePredicate})";
        string tcFilter = wherePredicate is null
            ? string.Empty
            : $" WHERE tc.span_id IN (SELECT r.span_id FROM record r WHERE {wherePredicate})";
        string aiFilter = wherePredicate is null
            ? string.Empty
            : $" WHERE ai.span_id IN (SELECT r.span_id FROM record r WHERE {wherePredicate})";

        string recordSql = "SELECT " + RecordReadColumns + " " + RecordReadFrom + recordFilter + " ORDER BY r.rowid ASC";
        List<RawRecordHeader> rawRecords = [.. database.QueryRows(recordSql, parameters, ReadRawRecordHeader)];

        Dictionary<string, List<CollectedTokenCount>> tokensBySpan = QueryTokensBySpan(childSpanFilter, parameters);

        Dictionary<string, List<string>> skillsBySpan = new(StringComparer.Ordinal);
        foreach ((string SpanId, string SkillName) row in database.QueryRows<(string SpanId, string SkillName)>(
                     "SELECT r.span_id, r.skill_name " +
                     $"FROM record_skill_invocation r{childSpanFilter} ORDER BY r.rowid ASC",
                     parameters,
                     static reader => (reader.GetString(0), reader.GetString(1))))
        {
            SqlText.GetOrCreateList(skillsBySpan, row.SpanId).Add(row.SkillName);
        }

        Dictionary<string, List<string>> listedBySpan = new(StringComparer.Ordinal);
        foreach ((string SpanId, string SkillName) row in database.QueryRows<(string SpanId, string SkillName)>(
                     "SELECT r.span_id, r.skill_name " +
                     $"FROM record_skill_listing r{childSpanFilter} ORDER BY r.span_id ASC, r.position ASC",
                     parameters,
                     static reader => (reader.GetString(0), reader.GetString(1))))
        {
            SqlText.GetOrCreateList(listedBySpan, row.SpanId).Add(row.SkillName);
        }

        Dictionary<string, List<CollectedContentPart>> partsBySpan = new(StringComparer.Ordinal);
        string partSql =
            "SELECT cp.span_id, " + RecordColumnSql.BuildContentPartColumns("cp") +
            " FROM content_part cp " +
            "LEFT JOIN content_part_text cpt ON cpt.span_id = cp.span_id AND cpt.position = cp.position " +
            "LEFT JOIN content_part_withheld cpw ON cpw.span_id = cp.span_id AND cpw.position = cp.position " +
            "LEFT JOIN content_part_withheld_tokenizer cpwt ON cpwt.span_id = cp.span_id AND cpwt.position = cp.position " +
            "LEFT JOIN content_part_reported_tokens cprt ON cprt.span_id = cp.span_id AND cprt.position = cp.position " +
            "LEFT JOIN content_part_server cps ON cps.span_id = cp.span_id AND cps.position = cp.position " +
            "LEFT JOIN content_part_role cpr ON cpr.span_id = cp.span_id AND cpr.position = cp.position " +
            "LEFT JOIN content_part_residency cpres ON cpres.span_id = cp.span_id AND cpres.position = cp.position " +
            "LEFT JOIN content_part_truncation cptr ON cptr.span_id = cp.span_id AND cptr.position = cp.position" +
            $"{partFilter} ORDER BY cp.span_id ASC, cp.position ASC";
        foreach ((string SpanId, CollectedContentPart Part) row in database.QueryRows<(string SpanId, CollectedContentPart Part)>(
                     partSql,
                     parameters,
                     static reader => (reader.GetString(reader.GetOrdinal("span_id")), RecordColumnSql.ReadContentPartColumns(reader))))
        {
            SqlText.GetOrCreateList(partsBySpan, row.SpanId).Add(row.Part);
        }

        Dictionary<string, List<CollectedToolDefinition>> defsBySpan = new(StringComparer.Ordinal);
        foreach ((string SpanId, CollectedToolDefinition Definition) row in database.QueryRows<(string SpanId, CollectedToolDefinition Definition)>(
                     "SELECT td.span_id, td.position, td.tool_name, tds.server_name, td.schema_tokens, " +
                     "tdt.tokenizer, tdt.is_model_own " +
                     "FROM tool_definition td " +
                     "LEFT JOIN tool_definition_server tds ON tds.span_id = td.span_id AND tds.position = td.position " +
                     "LEFT JOIN tool_definition_tokenizer tdt ON tdt.span_id = td.span_id AND tdt.position = td.position" +
                     $"{defFilter} ORDER BY td.span_id ASC, td.position ASC",
                     parameters,
                     static reader => (
                         reader.GetString(reader.GetOrdinal("span_id")),
                         new CollectedToolDefinition(
                             reader.GetInt32(reader.GetOrdinal("position")),
                             reader.GetString(reader.GetOrdinal("tool_name")),
                             SqlText.ReadNullableString(reader, "server_name"),
                             reader.GetInt64(reader.GetOrdinal("schema_tokens")),
                             SqlText.ReadNullableString(reader, "tokenizer"),
                             !reader.IsDBNull(reader.GetOrdinal("is_model_own")) && reader.GetInt64(reader.GetOrdinal("is_model_own")) == 1L))))
        {
            SqlText.GetOrCreateList(defsBySpan, row.SpanId).Add(row.Definition);
        }

        Dictionary<string, CollectedToolCall> toolCallsBySpan = new(StringComparer.Ordinal);
        string toolCallSql =
            "SELECT tc.span_id, " + RecordColumnSql.BuildToolCallColumns("tc") +
            " FROM tool_call tc " +
            "LEFT JOIN tool_call_mcp tcm ON tcm.span_id = tc.span_id " +
            "LEFT JOIN tool_call_input_size tcis ON tcis.span_id = tc.span_id " +
            "LEFT JOIN tool_call_input_text tcit ON tcit.span_id = tc.span_id " +
            "LEFT JOIN tool_call_input_fingerprint tcif ON tcif.span_id = tc.span_id " +
            "LEFT JOIN tool_call_input_truncation tcitrc ON tcitrc.span_id = tc.span_id " +
            "LEFT JOIN tool_call_result_size tcrs ON tcrs.span_id = tc.span_id " +
            "LEFT JOIN tool_call_result_text tcrt ON tcrt.span_id = tc.span_id " +
            "LEFT JOIN tool_call_result_truncation tcrtrc ON tcrtrc.span_id = tc.span_id " +
            "LEFT JOIN tool_call_outcome tco ON tco.span_id = tc.span_id " +
            "LEFT JOIN tool_call_error tce ON tce.span_id = tc.span_id " +
            "LEFT JOIN tool_call_error_code tcec ON tcec.span_id = tc.span_id " +
            "LEFT JOIN tool_call_exit_code tcex ON tcex.span_id = tc.span_id" +
            $"{tcFilter} ORDER BY tc.rowid ASC";
        foreach ((string SpanId, CollectedToolCall Call) row in database.QueryRows<(string SpanId, CollectedToolCall Call)>(
                     toolCallSql,
                     parameters,
                     static reader => (reader.GetString(reader.GetOrdinal("span_id")), RecordColumnSql.ReadToolCallColumns(reader))))
        {
            toolCallsBySpan[row.SpanId] = row.Call;
        }

        Dictionary<string, CollectedAgentInvocation> agentCallsBySpan = new(StringComparer.Ordinal);
        string agentSql =
            "SELECT ai.span_id, " + RecordColumnSql.BuildAgentInvocationColumns("ai") +
            " FROM agent_invocation ai " +
            "LEFT JOIN agent_invocation_spawn ais ON ais.span_id = ai.span_id " +
            "LEFT JOIN agent_invocation_outcome aio ON aio.span_id = ai.span_id " +
            "LEFT JOIN agent_invocation_error aie ON aie.span_id = ai.span_id" +
            $"{aiFilter} ORDER BY ai.rowid ASC";
        foreach ((string SpanId, CollectedAgentInvocation Invocation) row in database.QueryRows<(string SpanId, CollectedAgentInvocation Invocation)>(
                     agentSql,
                     parameters,
                     static reader => (reader.GetString(reader.GetOrdinal("span_id")), RecordColumnSql.ReadAgentInvocationColumns(reader))))
        {
            agentCallsBySpan[row.SpanId] = row.Invocation;
        }

        List<CollectedRecord> materialized = new(rawRecords.Count);
        foreach (RawRecordHeader header in rawRecords)
        {
            materialized.Add(new CollectedRecord(
                header.SpanId,
                header.HarnessId,
                header.Op,
                header.Kind,
                header.Name,
                header.StartedAt,
                header.Status,
                header.SessionKey,
                header.ParentSpanId,
                header.TraceId,
                header.Model,
                header.EndedAt,
                header.ReportedDurationMs,
                tokensBySpan.TryGetValue(header.SpanId, out List<CollectedTokenCount>? tok) ? tok : [],
                header.ReportedCost,
                partsBySpan.TryGetValue(header.SpanId, out List<CollectedContentPart>? prt) ? prt : [],
                toolCallsBySpan.GetValueOrDefault(header.SpanId),
                agentCallsBySpan.GetValueOrDefault(header.SpanId),
                skillsBySpan.TryGetValue(header.SpanId, out List<string>? skl) ? skl : [],
                header.AgentInstanceId,
                defsBySpan.TryGetValue(header.SpanId, out List<CollectedToolDefinition>? def) ? def : [],
                header.Signals,
                header.ReportedInputTokens,
                header.ReportedOutputTokens,
                header.SourceName,
                header.ResponseId,
                header.RequestId,
                // No listing rows reads back as null: the store cannot tell "listed nothing" from "no listing".
                listedBySpan.GetValueOrDefault(header.SpanId)));
        }

        return materialized;
    }

    private IReadOnlyList<CollectedSession> QuerySessions(string? sessionPredicate, string? usagePredicate, Dictionary<string, object?> parameters)
    {
        string sessionFilter = sessionPredicate is null ? string.Empty : $" WHERE {sessionPredicate}";
        string usageFilter = usagePredicate is null ? string.Empty : $" WHERE {usagePredicate}";

        string sessionSql =
            "SELECT s.session_id, s.harness_id, s.native_session_id, " +
            "sw.working_directory, sr.repo_name, sb.branch_name, st.title " +
            "FROM session s " +
            "LEFT JOIN session_workspace sw ON sw.session_id = s.session_id " +
            "LEFT JOIN session_repository sr ON sr.session_id = s.session_id " +
            "LEFT JOIN session_branch sb ON sb.session_id = s.session_id " +
            "LEFT JOIN session_title st ON st.session_id = s.session_id" +
            $"{sessionFilter} ORDER BY s.rowid ASC";
        List<RawSessionHeader> headers = [.. database.QueryRows<RawSessionHeader>(
            sessionSql,
            parameters,
            static reader =>
            {
                string? workingDir = SqlText.ReadNullableString(reader, "working_directory");
                string? repo = SqlText.ReadNullableString(reader, "repo_name");
                string? branch = SqlText.ReadNullableString(reader, "branch_name");
                CollectedWorkspace? workspace = workingDir is null && repo is null && branch is null
                    ? null
                    : new CollectedWorkspace(workingDir, repo, branch);
                return new RawSessionHeader(
                    reader.GetString(reader.GetOrdinal("session_id")),
                    reader.GetString(reader.GetOrdinal("harness_id")),
                    reader.GetString(reader.GetOrdinal("native_session_id")),
                    workspace,
                    SqlText.ReadNullableString(reader, "title"));
            })];

        Dictionary<string, List<CollectedModelUsage>> usagesBySession = new(StringComparer.Ordinal);
        string usageSql =
            "SELECT u.session_id, u.snapshot_position, u.model_id, u.token_class, u.token_count " +
            $"FROM session_model_usage u{usageFilter} ORDER BY u.session_id ASC, u.snapshot_position ASC, u.model_id ASC, u.token_class ASC";
        foreach ((string SessionId, CollectedModelUsage Usage) row in database.QueryRows<(string SessionId, CollectedModelUsage Usage)>(
                     usageSql,
                     parameters,
                     static reader => (
                         reader.GetString(reader.GetOrdinal("session_id")),
                         new CollectedModelUsage(
                             reader.GetInt32(reader.GetOrdinal("snapshot_position")),
                             reader.GetString(reader.GetOrdinal("model_id")),
                             StoredVocabulary.ParseTokenClass(reader.GetString(reader.GetOrdinal("token_class"))),
                             reader.GetInt64(reader.GetOrdinal("token_count"))))))
        {
            SqlText.GetOrCreateList(usagesBySession, row.SessionId).Add(row.Usage);
        }

        List<CollectedSession> sessions = new(headers.Count);
        foreach (RawSessionHeader header in headers)
        {
            sessions.Add(new CollectedSession(
                header.SessionId,
                header.HarnessId,
                header.NativeId,
                header.Workspace,
                header.Title,
                usagesBySession.TryGetValue(header.SessionId, out List<CollectedModelUsage>? usages) ? usages : []));
        }

        return sessions;
    }

    /// <inheritdoc />
    public CollectedRecord? RecordContentFree(string spanId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(spanId);

        Dictionary<string, List<CollectedRecord>> recordsBySession =
            QueryContentFreeRecordsBySessionChunk([], scopedSpanId: spanId);
        foreach (List<CollectedRecord> records in recordsBySession.Values)
        {
            foreach (CollectedRecord record in records)
            {
                if (string.Equals(record.RecordId, spanId, StringComparison.Ordinal))
                {
                    return record;
                }
            }
        }

        return null;
    }

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> SessionRecordsForRebuild(string sessionKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        return QueryRecords(RecordSessionLinkPredicate(sessionKey, parameters), parameters);
    }

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> AllSessionRecordsForMaintenance() =>
        QueryRecords(null, new Dictionary<string, object?>(StringComparer.Ordinal));

    /// <summary>Builds the <c>record_session_link</c> predicate selecting a session key's records.</summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <param name="parameters">Parameter values the predicate binds.</param>
    private static string RecordSessionLinkPredicate(string sessionKey, Dictionary<string, object?> parameters)
    {
        return RecordColumnSql.InSession("r", SqlText.Bind(parameters, sessionKey));
    }

    /// <inheritdoc />
    public IReadOnlyList<CollectedSession> Sessions(string? harnessId = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        if (harnessId is null)
        {
            return QuerySessions(sessionPredicate: null, usagePredicate: null, parameters);
        }

        string harnessMarker = SqlText.Bind(parameters, harnessId);
        return QuerySessions(
            $"s.harness_id = {harnessMarker}",
            $"EXISTS (SELECT 1 FROM session s WHERE s.session_id = u.session_id AND s.harness_id = {harnessMarker})",
            parameters);
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionModelUsage> SessionModelUsages(string? sessionKey = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string sql = "SELECT session_id, snapshot_position, model_id, token_class, token_count FROM session_model_usage";
        if (sessionKey is not null)
        {
            sql += " WHERE session_id = " + SqlText.Bind(parameters, sessionKey);
        }

        sql += " ORDER BY session_id ASC, snapshot_position ASC, model_id ASC, token_class ASC";
        return database.QueryRows<StoredSessionModelUsage>(sql, parameters, static reader => new StoredSessionModelUsage(
            reader.GetString(reader.GetOrdinal("session_id")),
            new CollectedModelUsage(
                reader.GetInt32(reader.GetOrdinal("snapshot_position")),
                reader.GetString(reader.GetOrdinal("model_id")),
                StoredVocabulary.ParseTokenClass(reader.GetString(reader.GetOrdinal("token_class"))),
                reader.GetInt64(reader.GetOrdinal("token_count")))));
    }

    /// <inheritdoc />
    public CollectedSession? GetSession(string sessionKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string marker = SqlText.Bind(parameters, sessionKey);
        IReadOnlyList<CollectedSession> sessions = QuerySessions($"s.session_id = {marker}", $"u.session_id = {marker}", parameters);
        return sessions.Count == 0 ? null : sessions[0];
    }

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> SessionRecordsContentFree(string sessionKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);

        Dictionary<string, List<CollectedRecord>> recordsBySession =
            QueryContentFreeRecordsBySession([sessionKey]);
        return recordsBySession.TryGetValue(sessionKey, out List<CollectedRecord>? records) ? records : [];
    }

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> SessionTimelineRecords(string sessionKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);

        // Only the columns BuildTimeline's nodes read, plus the record's source name (decision
        // D11) and its response and request ids, so every record read hydrates the same join ids:
        // no trace, end time, token count, reported total, error or correction signal, tool
        // metadata, or content child row (decision D17).
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string key = SqlText.Bind(parameters, sessionKey);
        string sql =
            "SELECT r.span_id, r.harness_id, r.op, r.kind, r.name, r.started_at_utc, r.status, " +
            "rsl.session_key, rp.parent_span_id, rm.model_id, rrd.duration_ms, rrc.amount, rrc.currency, " +
            "rdcw.declared_context_window, rrid.response_id, rqid.request_id, " +
            "src.source_kind, src.harness_id AS source_harness_id, src.locator " +
            "FROM record r " +
            RecordSourceJoin +
            RecordJoinIdJoin +
            "LEFT JOIN record_session_link rsl ON rsl.span_id = r.span_id " +
            "LEFT JOIN record_parent rp ON rp.span_id = r.span_id " +
            "LEFT JOIN record_model rm ON rm.span_id = r.span_id " +
            "LEFT JOIN record_reported_duration rrd ON rrd.span_id = r.span_id " +
            "LEFT JOIN record_reported_cost rrc ON rrc.span_id = r.span_id " +
            "LEFT JOIN record_declared_context_window rdcw ON rdcw.span_id = r.span_id " +
            $"WHERE rsl.session_key = {key} ORDER BY r.rowid ASC";

        return database.QueryRows<CollectedRecord>(
            sql,
            parameters,
            static reader =>
            {
                CollectedCost? reportedCost = ReadReportedCost(reader);
                SourceKind sourceKind = StoredVocabulary.ParseSourceKind(reader.GetString(reader.GetOrdinal("source_kind")));
                string sourceName = sourceKind == SourceKind.File
                    ? CanonSynth.FileSourcePrefix + reader.GetString(reader.GetOrdinal("source_harness_id"))
                    : reader.GetString(reader.GetOrdinal("locator"));

                return new CollectedRecord(
                    reader.GetString(reader.GetOrdinal("span_id")),
                    reader.GetString(reader.GetOrdinal("harness_id")),
                    StoredVocabulary.ParseRecordOp(reader.GetString(reader.GetOrdinal("op"))),
                    StoredVocabulary.ParseRecordKind(reader.GetString(reader.GetOrdinal("kind"))),
                    reader.GetString(reader.GetOrdinal("name")),
                    SqlText.ParseTimestampRequired(reader.GetString(reader.GetOrdinal("started_at_utc")), "record.started_at_utc"),
                    StoredVocabulary.ParseRecordStatus(reader.GetString(reader.GetOrdinal("status"))),
                    SqlText.ReadNullableString(reader, "session_key"),
                    SqlText.ReadNullableString(reader, "parent_span_id"),
                    TraceId: null,
                    SqlText.ReadNullableString(reader, "model_id"),
                    EndedAt: null,
                    SqlText.ReadNullableInt64(reader, "duration_ms"),
                    Tokens: [],
                    reportedCost,
                    Parts: [],
                    Tool: null,
                    Agent: null,
                    SkillsInvoked: [],
                    AgentInstanceId: null,
                    ToolDefinitions: [],
                    new CollectedRecordSignals(ErrorMessage: null, EditFailures: null, CorrectionRule: null, SqlText.ReadNullableInt64(reader, "declared_context_window")),
                    ReportedInputTokens: null,
                    ReportedOutputTokens: null,
                    SourceName: sourceName,
                    ResponseId: SqlText.ReadNullableString(reader, "response_id"),
                    RequestId: SqlText.ReadNullableString(reader, "request_id"));
            });
    }

    private record RawRecordHeader(
        string SpanId,
        string HarnessId,
        RecordOp Op,
        RecordKind Kind,
        string Name,
        DateTimeOffset StartedAt,
        RecordStatus Status,
        string? SessionKey,
        string? ParentSpanId,
        string? TraceId,
        string? Model,
        DateTimeOffset? EndedAt,
        long? ReportedDurationMs,
        CollectedCost? ReportedCost,
        string? AgentInstanceId,
        CollectedRecordSignals Signals,
        long? ReportedInputTokens,
        long? ReportedOutputTokens,
        string SourceName,
        string? ResponseId,
        string? RequestId);

    private record RawSessionHeader(
        string SessionId,
        string HarnessId,
        string NativeId,
        CollectedWorkspace? Workspace,
        string? Title);
}
