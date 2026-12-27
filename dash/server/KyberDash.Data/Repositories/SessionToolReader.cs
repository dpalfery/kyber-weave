using System.Globalization;
using System.Text;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Data.Collector;
using KyberDash.Domain;

namespace KyberDash.Data.Repositories;

/// <summary>Reads the tools and skills a session used, from its records alone.</summary>
internal sealed class SessionToolReader : ISessionToolReader
{
    /// <summary>
    /// The unsplit tool names a KW skill load is recorded under (D17). Together with the MCP
    /// split rule in <see cref="AppendSessionKwLoadPredicate"/>, this list is the statement's
    /// whole load filter, so the page and the total answer from SQL.
    /// </summary>
    private static readonly string[] KwSkillLoadToolNames =
    [
        "mcp__kw-docs__load_skill",
        "mcp__kw_docs__load_skill",
        "kw-docs_load_skill",
        "kw-docs__load_skill",
        "kw-docs/load_skill",
        "mcp__kyber-weave__load_skill",
        "mcp__kyber_weave__load_skill",
    ];

    private readonly IStoreDatabase database;
    private readonly ISessionRecordReader sessionRecords;
    private readonly ISessionProjectionReads projections;

    /// <summary>Creates the reader.</summary>
    /// <param name="database">Database the reads run against.</param>
    /// <param name="sessionRecords">Loads one session's records.</param>
    /// <param name="projections">Reads the precomputed session rows.</param>
    public SessionToolReader(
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

    /// <summary>
    /// Resolves whether a paired Droid session's tool rows must come only from the transcript file
    /// (<see langword="true"/>) or only from the plugin (<see langword="false"/>).
    /// </summary>
    /// <param name="parameters">Bound statement parameters, extended with the harness marker.</param>
    /// <param name="sessionKeyMarker">The bound session key marker.</param>
    /// <returns><see langword="null"/> when no Droid pairing applies.</returns>
    private bool? ResolveDroidFileSourceOnly(Dictionary<string, object?> parameters, string sessionKeyMarker)
    {
        string harnessMarker = SqlText.Bind(parameters, ToolCallSourceRule.DroidHarnessId);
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
            database.QueryRows<(int FileRecords, int OtlpRecords, int FileToolRecords)>(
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

    private static void AppendDroidToolSourcePredicate(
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

    private static bool CountsAsDroidToolCall(bool? fileSourceOnly, string harnessId, bool isFileSource) =>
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
    private static void AppendPairedToolCallPredicate(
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

    /// <summary>Appends the D17 load condition over one tool-call row's aliases.</summary>
    private static void AppendKwSkillLoadCondition(
        StringBuilder sql,
        string callAlias,
        string mcpAlias,
        Dictionary<string, object?> parameters)
    {
        string unsplitNames = string.Join(", ", KwSkillLoadToolNames.Select(name => SqlText.Bind(parameters, name)));
        sql.Append(" AND (((").Append(mcpAlias).Append(".server_name IS NOT NULL OR ").Append(mcpAlias).Append(".server_tool_name IS NOT NULL) ");
        sql.Append("AND LOWER(REPLACE(COALESCE(").Append(mcpAlias).Append(".server_name, ''), '_', '-')) IN ('kw-docs', 'kyber-weave') ");
        sql.Append("AND ").Append(mcpAlias).Append(".server_tool_name = 'load_skill') ");
        sql.Append(CultureInfo.InvariantCulture, $"OR ({mcpAlias}.server_name IS NULL AND {mcpAlias}.server_tool_name IS NULL AND {callAlias}.tool_name IN ({unsplitNames}))");
        sql.Append(')');
    }

    /// <inheritdoc />
    public SessionToolFigureSet SessionToolFigures(string sessionKey, IModelPricingLookup? pricing = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string key = SqlText.Bind(parameters, sessionKey);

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

    private string? QuerySingleNullableString(string sql, Dictionary<string, object?> parameters)
    {
        IReadOnlyList<string?> rows = database.QueryRows<string?>(
            sql,
            parameters,
            static reader => reader.IsDBNull(0) ? null : reader.GetString(0));
        return rows.Count == 0 ? null : rows[0];
    }

    private SessionToolCallAggregate ReadSessionToolCalls(Dictionary<string, object?> parameters, string key)
    {
        bool? fileSourceOnly = ResolveDroidFileSourceOnly(parameters, key);
        IReadOnlyList<(string CallId, string ToolName, bool? Succeeded, string? Error, string HarnessId, SourceKind Kind)> rows =
            database.QueryRows<(string CallId, string ToolName, bool? Succeeded, string? Error, string HarnessId, SourceKind Kind)>(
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
                    StoredVocabulary.ParseSourceKind(reader.GetString(reader.GetOrdinal("source_kind")))));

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

    private SessionToolDefinitionAggregate ReadSessionToolDefinitions(Dictionary<string, object?> parameters, string key)
    {
        Dictionary<string, (long SchemaTokens, string? Server, HashSet<string> SpanIds)> defStats = new(StringComparer.Ordinal);
        List<string> toolsOffered = [];
        HashSet<string> seenOfferedTools = new(StringComparer.Ordinal);
        string? definitionsSpanId = null;
        foreach ((string SpanId, string ToolName, long SchemaTokens, string? Server) row in database.QueryRows<(string SpanId, string ToolName, long SchemaTokens, string? Server)>(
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

    private List<StoredSchemaRankedTool> ReadSessionSchemaRankedTools(Dictionary<string, object?> parameters, string key)
    {
        List<StoredSchemaRankedTool> rankedTools = [];
        foreach (StoredSchemaRankedTool ranked in database.QueryRows<StoredSchemaRankedTool>(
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

    private List<StoredSchemaServerTokens> ReadSessionSchemaServers(Dictionary<string, object?> parameters, string key)
    {
        List<StoredSchemaServerTokens> schemaServers = [];
        foreach (StoredSchemaServerTokens server in database.QueryRows<StoredSchemaServerTokens>(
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

    private (StoredSessionSchema? Schema, string? UnmeasurableReason) ReadSessionSchema(
        Dictionary<string, object?> parameters,
        string key,
        List<StoredSchemaRankedTool> rankedTools,
        List<StoredSchemaServerTokens> schemaServers)
    {
        StoredSessionSchema? schema = null;
        IReadOnlyList<(int InvocationCount, int TurnCount, long? Unused)> schemaRows = database.QueryRows<(int InvocationCount, int TurnCount, long? Unused)>(
            "SELECT t.invocation_count, t.turn_count, u.token_residencies FROM session_schema t " +
            $"LEFT JOIN session_schema_unused u ON u.session_id = t.session_id WHERE t.session_id = {key}",
            parameters,
            static reader => (
                reader.GetInt32(reader.GetOrdinal("invocation_count")),
                reader.GetInt32(reader.GetOrdinal("turn_count")),
                SqlText.ReadNullableInt64(reader, "token_residencies")));
        if (schemaRows.Count > 0)
        {
            schema = new StoredSessionSchema(
                InvocationCount: schemaRows[0].InvocationCount,
                TurnCount: schemaRows[0].TurnCount,
                RankedTools: rankedTools,
                Servers: schemaServers,
                UnusedTokenResidencies: schemaRows[0].Unused);
        }

        IReadOnlyList<string?> reasonRows = database.QueryRows<string?>(
            $"SELECT r.reason FROM session_schema_unmeasurable r WHERE r.session_id = {key}",
            parameters,
            static reader => reader.IsDBNull(0) ? null : reader.GetString(0));
        return (schema, reasonRows.Count == 0 ? null : reasonRows[0]);
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSkillInvocation> SessionSkillFigures(string sessionKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string key = SqlText.Bind(parameters, sessionKey);
        string sql =
            "SELECT rsi.span_id, rsi.skill_name " +
            "FROM record_skill_invocation rsi " +
            "JOIN record_session_link rsl ON rsl.span_id = rsi.span_id " +
            $"WHERE rsl.session_key = {key} ORDER BY rsi.rowid ASC";
        return database.QueryRows<StoredSkillInvocation>(sql, parameters, static reader => new StoredSkillInvocation(
            SpanId: reader.GetString(reader.GetOrdinal("span_id")),
            SkillName: reader.GetString(reader.GetOrdinal("skill_name"))));
    }

    /// <inheritdoc />
    public TurnSkillFigure? SessionTurnSkillFigure(string sessionKey, int turnIndex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);

        IReadOnlyList<CollectedRecord> records = sessionRecords.SessionRecordsContentFree(sessionKey);
        IReadOnlyList<(int Position, CollectedRecord Record)> turnEntries =
            SessionFigureMath.ResolveTurnEntries(projections.GetSessionTurns(sessionKey), records);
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
        string key = SqlText.Bind(parameters, sessionKey);
        string sql =
            "SELECT rsk.span_id, rsk.skill_name, COALESCE(st.position, -1) AS turn_position " +
            "FROM record_skill_listing rsk " +
            "JOIN record_session_link rsl ON rsl.span_id = rsk.span_id " +
            "JOIN record r ON r.span_id = rsk.span_id " +
            $"LEFT JOIN session_turn st ON st.span_id = rsk.span_id AND st.session_id = {key} " +
            $"WHERE rsl.session_key = {key} ORDER BY r.rowid ASC, rsk.position ASC";
        return database.QueryRows<StoredSkillListing>(sql, parameters, static reader =>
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
        string sqlOrder = SqlText.NormalizeSortOrderSql(order);
        // The statement reads the tool-call header, its MCP split, the first 1024 characters of
        // its reply and its record's start time for the session's load rows on the page only: the
        // D17 load rule is the statement's filter and the page answers from LIMIT/OFFSET, so a
        // page never reads the reply head of a load outside it. The call's input is never joined:
        // the skill is read from the reply header (D17).
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string key = SqlText.Bind(parameters, sessionKey);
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
        string limitMarker = SqlText.Bind(parameters, limit);
        string offsetMarker = SqlText.Bind(parameters, ((long)page - 1) * limit);
        sql.Append(CultureInfo.InvariantCulture, $" ORDER BY r.started_at_utc {sqlOrder}, tc.rowid {sqlOrder} LIMIT {limitMarker} OFFSET {offsetMarker}");

        IReadOnlyList<StoredKwSkillLoad> results = database.QueryRows<StoredKwSkillLoad>(
            sql.ToString(),
            parameters,
            static reader => new StoredKwSkillLoad(
                SpanId: reader.GetString(reader.GetOrdinal("span_id")),
                ToolName: reader.GetString(reader.GetOrdinal("tool_name")),
                McpServerName: SqlText.ReadNullableString(reader, "server_name"),
                McpToolName: SqlText.ReadNullableString(reader, "server_tool_name"),
                ReplyHead: SqlText.ReadNullableString(reader, "reply_head"),
                StartedAtUtc: SqlText.ParseTimestampRequired(reader.GetString(reader.GetOrdinal("started_at_utc")), "record.started_at_utc")));

        StringBuilder countSql = new();
        countSql.Append("SELECT COUNT(*) AS page_total FROM (SELECT tc.span_id FROM tool_call tc ");
        countSql.Append("JOIN record r ON r.span_id = tc.span_id ");
        countSql.Append("JOIN source src ON src.source_id = r.source_id ");
        countSql.Append("LEFT JOIN tool_call_mcp tcm ON tcm.span_id = tc.span_id ");
        AppendSessionKwLoadPredicate(countSql, key, parameters);
        AppendDroidToolSourcePredicate(countSql, fileSourceOnly);
        AppendPairedToolCallPredicate(countSql, key, preferFile: true, fileSourceOnly, parameters);
        countSql.Append(')');
        IReadOnlyList<int> countRows = database.QueryRows<int>(countSql.ToString(), parameters, static reader => reader.GetInt32(reader.GetOrdinal("page_total")));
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
    private static void AppendSessionKwLoadPredicate(StringBuilder sql, string sessionMarker, Dictionary<string, object?> parameters)
    {
        sql.Append(CultureInfo.InvariantCulture, $"WHERE EXISTS (SELECT 1 FROM record_session_link rsl WHERE rsl.span_id = tc.span_id AND rsl.session_key = {sessionMarker}) ");
        AppendKwSkillLoadCondition(sql, callAlias: "tc", mcpAlias: "tcm", parameters);
    }

    private sealed record SessionToolCallAggregate(
        int ToolCallTotal,
        List<string> ToolsInvoked,
        Dictionary<string, int> InvCounts,
        Dictionary<string, int> ErrCounts);

    private sealed record SessionToolDefinitionAggregate(
        List<string> ToolsOffered,
        Dictionary<string, (long SchemaTokens, string? Server, HashSet<string> SpanIds)> DefStats,
        string? DefinitionsSpanId);
}
