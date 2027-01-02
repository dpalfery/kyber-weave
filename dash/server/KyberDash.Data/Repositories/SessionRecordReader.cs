using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories.Statements;
using KyberDash.Domain;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories;

/// <summary>Loads sessions and their records, one session at a time or many at once.</summary>
internal sealed class SessionRecordReader : ISessionRecordReader, ISessionRecordBatches
{
    private readonly IStoreDatabase database;

    /// <summary>Creates the reader.</summary>
    /// <param name="database">Database the reads run against.</param>
    public SessionRecordReader(IStoreDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        this.database = database;
    }

    /// <inheritdoc />
    public IReadOnlyList<CollectedSession> QuerySessionsByKeys(IReadOnlyList<string> keys) =>
        QuerySessions(new SessionsByKey { SessionKeys = keys }, new ModelUsageBySession { SessionKeys = keys });

    /// <inheritdoc />
    public List<Problem> QuerySessionIngestProblems(string sessionKey)
    {
        Dictionary<string, List<Problem>> grouped = QuerySessionIngestProblemsBySession([sessionKey]);
        return grouped.TryGetValue(sessionKey, out List<Problem>? problems) ? problems : [];
    }

    /// <inheritdoc />
    public Dictionary<string, IReadOnlyList<StoredSessionTurn>> QuerySessionTurnsBySession(IReadOnlyList<string> sessionKeys)
    {
        Dictionary<string, IReadOnlyList<StoredSessionTurn>> turnsBySession = new(StringComparer.Ordinal);
        if (sessionKeys.Count == 0)
        {
            return turnsBySession;
        }

        Dictionary<string, List<StoredSessionTurn>> grouped = new(StringComparer.Ordinal);
        foreach (StoredSessionTurn turn in database.QueryRows<StoredSessionTurn>(
                     new ProjectedSessionTurns { SessionKeys = sessionKeys },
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
    public Dictionary<string, List<Problem>> QuerySessionIngestProblemsBySession(IReadOnlyList<string> sessionKeys)
    {
        Dictionary<string, List<Problem>> problemsBySession = new(StringComparer.Ordinal);
        if (sessionKeys.Count == 0)
        {
            return problemsBySession;
        }

        foreach ((string SessionId, Problem Problem) row in database.QueryRows<(string SessionId, Problem Problem)>(
                     new SessionProblemRows { SessionKeys = sessionKeys },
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
    /// <param name="reader">Reader positioned on a <see cref="RecordColumnSql.HeaderColumns"/> row.</param>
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
                SqlText.ReadNullableInt64(reader, "declared_context_window"))
            {
                ReportedContextWindow = RecordColumnSql.ReadContextWindow(reader),
            },
            SqlText.ReadNullableInt64(reader, "reported_input"),
            SqlText.ReadNullableInt64(reader, "reported_output"),
            ReadRecordSourceName(reader),
            SqlText.ReadNullableString(reader, "response_id"),
            SqlText.ReadNullableString(reader, "request_id"));
    }

    /// <summary>
    /// Reads the three source columns of a record row into the record's source
    /// name as the projection rules read it: the locator for an OTLP source, or
    /// <see cref="CanonSynth.FileSourcePrefix"/> followed by the source's harness for a file source.
    /// </summary>
    /// <remarks>
    /// The name comes from the stored <c>source</c> row alone, never from record attributes, so a
    /// record's source is exactly the batch source it was written under. The file form uses the
    /// same prefix constant the file synthesizer stamps, which is what the projector's file-source
    /// test reads.
    /// </remarks>
    /// <param name="reader">Reader positioned on a <see cref="RecordColumnSql.HeaderColumns"/> row.</param>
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
        sessionKeys.Count == 0 ? new(StringComparer.Ordinal) : QueryContentFreeRecords(RecordScope.Sessions(sessionKeys));

    /// <inheritdoc />
    public Dictionary<string, List<CollectedRecord>> QueryListFigureRecordsBySession(IReadOnlyList<string> sessionKeys) =>
        QueryFigureRecords(sessionKeys, includeToolNames: false);

    /// <inheritdoc />
    public Dictionary<string, List<CollectedRecord>> QueryReportFigureRecordsBySession(IReadOnlyList<string> sessionKeys) =>
        QueryFigureRecords(sessionKeys, includeToolNames: true);

    private Dictionary<string, List<CollectedRecord>> QueryFigureRecords(IReadOnlyList<string> sessionKeys, bool includeToolNames)
    {
        Dictionary<string, List<CollectedRecord>> recordsBySession = new(StringComparer.Ordinal);
        if (sessionKeys.Count == 0)
        {
            return recordsBySession;
        }

        RecordScope scope = RecordScope.Sessions(sessionKeys);
        Dictionary<string, List<CollectedTokenCount>> tokensBySpan = QueryTokensBySpan(scope);
        Dictionary<string, List<CollectedToolDefinition>> offeredBySpan = includeToolNames ? QueryOfferedToolNames(scope) : [];
        Dictionary<string, CollectedToolCall> callsBySpan = includeToolNames ? QueryCalledToolNames(scope) : [];
        IStoreStatement records = includeToolNames ? new ReportFigureRecords { Scope = scope } : new ListFigureRecords { Scope = scope };
        foreach (CollectedRecord record in database.QueryRows(records, reader => ReadFigureRecord(reader, tokensBySpan, offeredBySpan, callsBySpan, includeToolNames)))
        {
            SqlText.GetOrCreateList(recordsBySession, record.SessionKey!).Add(record);
        }

        return recordsBySession;
    }

    private Dictionary<string, List<CollectedToolDefinition>> QueryOfferedToolNames(RecordScope scope)
    {
        Dictionary<string, List<CollectedToolDefinition>> offeredBySpan = new(StringComparer.Ordinal);
        foreach ((string SpanId, CollectedToolDefinition Tool) row in database.QueryRows<(string SpanId, CollectedToolDefinition Tool)>(
                     new OfferedToolNames { Scope = scope },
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

    private Dictionary<string, CollectedToolCall> QueryCalledToolNames(RecordScope scope) =>
        database.QueryRows<(string SpanId, CollectedToolCall Call)>(
            new CalledToolNames { Scope = scope },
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

    private Dictionary<string, List<CollectedTokenCount>> QueryTokensBySpan(RecordScope? scope)
    {
        Dictionary<string, List<CollectedTokenCount>> tokensBySpan = new(StringComparer.Ordinal);
        foreach ((string SpanId, TokenClass TokenClass, long Count) row in database.QueryRows<(string SpanId, TokenClass TokenClass, long Count)>(
                     RecordStatements.TokenCounts(scope),
                     static reader => (
                         reader.GetString(reader.GetOrdinal("span_id")),
                         StoredVocabulary.ParseTokenClass(reader.GetString(reader.GetOrdinal("token_class"))),
                         reader.GetInt64(reader.GetOrdinal("token_count")))))
        {
            SqlText.GetOrCreateList(tokensBySpan, row.SpanId).Add(new CollectedTokenCount(row.TokenClass, row.Count));
        }

        return tokensBySpan;
    }

    /// <summary>Reads the records in scope, and their tool call metadata, without any content text.</summary>
    /// <param name="scope">Records to read.</param>
    /// <returns>The records by session key; a record without a session is under the empty key.</returns>
    private Dictionary<string, List<CollectedRecord>> QueryContentFreeRecords(RecordScope scope)
    {
        Dictionary<string, List<CollectedRecord>> recordsBySession = new(StringComparer.Ordinal);
        List<RawRecordHeader> rawRecords = [.. database.QueryRows(RecordStatements.Headers(scope), ReadRawRecordHeader)];
        Dictionary<string, List<CollectedTokenCount>> tokensBySpan = QueryTokensBySpan(scope);
        Dictionary<string, List<CollectedToolDefinition>> defsBySpan = QueryToolDefinitionsBySpan(scope);
        Dictionary<string, CollectedToolCall> toolCallsBySpan = new(StringComparer.Ordinal);
        foreach ((string SpanId, CollectedToolCall Call) row in database.QueryRows<(string SpanId, CollectedToolCall Call)>(
                     new RecordToolCallMetadata { Scope = scope },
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

    private Dictionary<string, List<CollectedToolDefinition>> QueryToolDefinitionsBySpan(RecordScope? scope)
    {
        Dictionary<string, List<CollectedToolDefinition>> defsBySpan = new(StringComparer.Ordinal);
        foreach ((string SpanId, CollectedToolDefinition Definition) row in database.QueryRows<(string SpanId, CollectedToolDefinition Definition)>(
                     RecordStatements.ToolDefinitions(scope),
                     static reader => (
                         reader.GetString(reader.GetOrdinal("span_id")),
                         new CollectedToolDefinition(
                             reader.GetInt32(reader.GetOrdinal("position")),
                             reader.GetString(reader.GetOrdinal("tool_name")),
                             SqlText.ReadNullableString(reader, "server_name"),
                             reader.GetInt64(reader.GetOrdinal("schema_tokens")),
                             SqlText.ReadNullableString(reader, "tokenizer"),
                             SqlText.ReadNullableFlag(reader, "tool_definition_tokenizer", "is_model_own") ?? false))))
        {
            SqlText.GetOrCreateList(defsBySpan, row.SpanId).Add(row.Definition);
        }

        return defsBySpan;
    }

    private IReadOnlyList<CollectedRecord> QueryRecords(RecordScope? scope)
    {
        List<RawRecordHeader> rawRecords = [.. database.QueryRows(RecordStatements.Headers(scope), ReadRawRecordHeader)];
        Dictionary<string, List<CollectedTokenCount>> tokensBySpan = QueryTokensBySpan(scope);

        Dictionary<string, List<string>> skillsBySpan = new(StringComparer.Ordinal);
        foreach ((string SpanId, string SkillName) row in database.QueryRows<(string SpanId, string SkillName)>(
                     RecordStatements.SkillInvocations(scope),
                     static reader => (reader.GetString(reader.GetOrdinal("span_id")), reader.GetString(reader.GetOrdinal("skill_name")))))
        {
            SqlText.GetOrCreateList(skillsBySpan, row.SpanId).Add(row.SkillName);
        }

        Dictionary<string, List<string>> listedBySpan = new(StringComparer.Ordinal);
        foreach ((string SpanId, string SkillName) row in database.QueryRows<(string SpanId, string SkillName)>(
                     RecordStatements.SkillListings(scope),
                     static reader => (reader.GetString(reader.GetOrdinal("span_id")), reader.GetString(reader.GetOrdinal("skill_name")))))
        {
            SqlText.GetOrCreateList(listedBySpan, row.SpanId).Add(row.SkillName);
        }

        Dictionary<string, List<CollectedContentPart>> partsBySpan = new(StringComparer.Ordinal);
        foreach ((string SpanId, CollectedContentPart Part) row in database.QueryRows<(string SpanId, CollectedContentPart Part)>(
                     RecordStatements.ContentParts(scope),
                     static reader => (reader.GetString(reader.GetOrdinal("span_id")), RecordColumnSql.ReadContentPartColumns(reader))))
        {
            SqlText.GetOrCreateList(partsBySpan, row.SpanId).Add(row.Part);
        }

        Dictionary<string, List<CollectedToolDefinition>> defsBySpan = QueryToolDefinitionsBySpan(scope);

        Dictionary<string, CollectedToolCall> toolCallsBySpan = new(StringComparer.Ordinal);
        foreach ((string SpanId, CollectedToolCall Call) row in database.QueryRows<(string SpanId, CollectedToolCall Call)>(
                     RecordStatements.ToolCalls(scope),
                     static reader => (reader.GetString(reader.GetOrdinal("span_id")), RecordColumnSql.ReadToolCallColumns(reader))))
        {
            toolCallsBySpan[row.SpanId] = row.Call;
        }

        Dictionary<string, CollectedAgentInvocation> agentCallsBySpan = new(StringComparer.Ordinal);
        foreach ((string SpanId, CollectedAgentInvocation Invocation) row in database.QueryRows<(string SpanId, CollectedAgentInvocation Invocation)>(
                     RecordStatements.AgentInvocations(scope),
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

    private IReadOnlyList<CollectedSession> QuerySessions(IStoreStatement sessionRows, IStoreStatement usageRows)
    {
        List<RawSessionHeader> headers = [.. database.QueryRows<RawSessionHeader>(
            sessionRows,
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
        foreach ((string SessionId, CollectedModelUsage Usage) row in database.QueryRows<(string SessionId, CollectedModelUsage Usage)>(
                     usageRows,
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
            QueryContentFreeRecords(RecordScope.Span(spanId));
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
        return QueryRecords(RecordScope.Sessions([sessionKey]));
    }

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> AllSessionRecordsForMaintenance() => QueryRecords(scope: null);

    /// <inheritdoc />
    public IReadOnlyList<CollectedSession> Sessions(string? harnessId = null) =>
        harnessId is null
            ? QuerySessions(new AllSessions(), new AllModelUsage())
            : QuerySessions(new SessionsOfHarness { HarnessId = harnessId }, new ModelUsageOfHarness { HarnessId = harnessId });

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionModelUsage> SessionModelUsages(string? sessionKey = null)
    {
        IStoreStatement usage = sessionKey is null ? new AllModelUsage() : new ModelUsageBySession { SessionKeys = [sessionKey] };
        return database.QueryRows<StoredSessionModelUsage>(usage, static reader => new StoredSessionModelUsage(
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
        IReadOnlyList<CollectedSession> sessions = QuerySessionsByKeys([sessionKey]);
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
        return database.QueryRows<CollectedRecord>(
            new SessionTimelineRows { SessionKey = sessionKey },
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
                    new CollectedRecordSignals(ErrorMessage: null, EditFailures: null, CorrectionRule: null, SqlText.ReadNullableInt64(reader, "declared_context_window"))
                    {
                        ReportedContextWindow = RecordColumnSql.ReadContextWindow(reader),
                    },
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
