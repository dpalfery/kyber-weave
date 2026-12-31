using System.Globalization;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories.Statements;
using KyberDash.Domain;

namespace KyberDash.Data.Repositories;

/// <summary>Reads the tools and skills a session used, from its records alone.</summary>
internal sealed class SessionToolReader : ISessionToolReader
{
    private readonly IStoreDatabase database;
    private readonly ISessionProjectionReads projections;

    /// <summary>Creates the reader.</summary>
    /// <param name="database">Database the reads run against.</param>
    /// <param name="projections">Reads the precomputed session rows.</param>
    public SessionToolReader(
        IStoreDatabase database,
        ISessionProjectionReads projections)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(projections);
        this.database = database;
        this.projections = projections;
    }

    /// <summary>
    /// Resolves whether a paired Droid session's tool rows must come only from the transcript file
    /// (<see langword="true"/>) or only from the plugin (<see langword="false"/>).
    /// </summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <returns><see langword="null"/> when no Droid pairing applies.</returns>
    private bool? ResolveDroidFileSourceOnly(string sessionKey)
    {
        IReadOnlyList<(int FileRecords, int OtlpRecords, int FileToolRecords)> rows =
            database.QueryRows<(int FileRecords, int OtlpRecords, int FileToolRecords)>(
                new DroidSourceCounts { SessionKey = sessionKey },
                static reader => (
                    reader.GetInt32(reader.GetOrdinal("file_records")),
                    reader.GetInt32(reader.GetOrdinal("otlp_records")),
                    reader.GetInt32(reader.GetOrdinal("file_tool_records"))));
        if (rows.Count != 1)
        {
            throw new StoredDataException($"Expected 1 Droid source row for session {sessionKey}, got {rows.Count.ToString(CultureInfo.InvariantCulture)}.");
        }

        (int fileRecords, int otlpRecords, int fileToolRecords) = rows[0];
        if (fileRecords == 0 || otlpRecords == 0)
        {
            return null;
        }

        return fileToolRecords > 0;
    }

    private static bool CountsAsDroidToolCall(bool? fileSourceOnly, string harnessId, bool isFileSource) =>
        fileSourceOnly is null
        || (string.Equals(harnessId, ToolCallSourceRule.DroidHarnessId, StringComparison.Ordinal)
            && fileSourceOnly.Value == isFileSource);

    /// <inheritdoc />
    public SessionToolFigureSet SessionToolFigures(string sessionKey, IModelPricingLookup? pricing = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);

        // One query per tagged select: the two identity columns the unused-range pricing
        // resolves (the session's harness and its first turn model), the tool-call metadata, the
        // tool-definition metadata, and the stored schema projection. No content column, no
        // content-text table, no timeline, and no context row is touched.
        string? harnessId = QuerySingleNullableString(new SessionHarnessId { SessionKey = sessionKey }, "harness_id");
        string? primaryModel = QuerySingleNullableString(new SessionFirstModel { SessionKey = sessionKey }, "model_id");

        SessionToolCallAggregate toolCalls = ReadSessionToolCalls(sessionKey);
        SessionToolDefinitionAggregate definitions = ReadSessionToolDefinitions(sessionKey);
        (StoredSessionSchema? schema, string? schemaUnmeasurableReason) = ReadSessionSchema(sessionKey);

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

    private string? QuerySingleNullableString(IStoreStatement statement, string columnName)
    {
        IReadOnlyList<string?> rows = database.QueryRows<string?>(
            statement,
            reader => SqlText.ReadNullableString(reader, columnName));
        return rows.Count == 0 ? null : rows[0];
    }

    private SessionToolCallAggregate ReadSessionToolCalls(string sessionKey)
    {
        bool? fileSourceOnly = ResolveDroidFileSourceOnly(sessionKey);
        IReadOnlyList<(string CallId, string ToolName, bool? Succeeded, string? Error, string HarnessId, SourceKind Kind)> rows =
            database.QueryRows<(string CallId, string ToolName, bool? Succeeded, string? Error, string HarnessId, SourceKind Kind)>(
                new SessionToolCallOutcomes { SessionKey = sessionKey },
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

    private SessionToolDefinitionAggregate ReadSessionToolDefinitions(string sessionKey)
    {
        Dictionary<string, (long SchemaTokens, string? Server, HashSet<string> SpanIds)> defStats = new(StringComparer.Ordinal);
        List<string> toolsOffered = [];
        HashSet<string> seenOfferedTools = new(StringComparer.Ordinal);
        string? definitionsSpanId = null;
        foreach ((string SpanId, string ToolName, long SchemaTokens, string? Server) row in database.QueryRows<(string SpanId, string ToolName, long SchemaTokens, string? Server)>(
                     new SessionToolDefinitionSizes { SessionKey = sessionKey },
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

    private IReadOnlyList<StoredSchemaRankedTool> ReadSessionSchemaRankedTools(string sessionKey) =>
        database.QueryRows<StoredSchemaRankedTool>(
            new SessionSchemaRankedTools { SessionKey = sessionKey },
            static reader => new StoredSchemaRankedTool(
                Position: reader.GetInt32(reader.GetOrdinal("position")),
                ToolName: reader.GetString(reader.GetOrdinal("tool_name")),
                CostTokens: reader.GetInt64(reader.GetOrdinal("cost_tokens")),
                Invoked: reader.GetInt64(reader.GetOrdinal("invoked")) == 1L,
                ServerName: SqlText.ReadNullableString(reader, "server_name")));

    private IReadOnlyList<StoredSchemaServerTokens> ReadSessionSchemaServers(string sessionKey) =>
        database.QueryRows<StoredSchemaServerTokens>(
            new SessionSchemaServers { SessionKey = sessionKey },
            static reader => new StoredSchemaServerTokens(
                ServerName: reader.GetString(reader.GetOrdinal("server_name")),
                Tokens: reader.GetInt64(reader.GetOrdinal("tokens"))));

    private (StoredSessionSchema? Schema, string? UnmeasurableReason) ReadSessionSchema(string sessionKey)
    {
        IReadOnlyList<StoredSchemaRankedTool> rankedTools = ReadSessionSchemaRankedTools(sessionKey);
        IReadOnlyList<StoredSchemaServerTokens> servers = ReadSessionSchemaServers(sessionKey);
        IReadOnlyList<StoredSessionSchema> schemas = database.QueryRows<StoredSessionSchema>(
            new SessionSchemaTotals { SessionKey = sessionKey },
            reader => new StoredSessionSchema(
                InvocationCount: reader.GetInt32(reader.GetOrdinal("invocation_count")),
                TurnCount: reader.GetInt32(reader.GetOrdinal("turn_count")),
                RankedTools: rankedTools,
                Servers: servers,
                UnusedTokenResidencies: SqlText.ReadNullableInt64(reader, "token_residencies")));
        string? reason = QuerySingleNullableString(new SessionSchemaUnmeasurableReason { SessionKey = sessionKey }, "reason");
        return (schemas.Count == 0 ? null : schemas[0], reason);
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSkillInvocation> SessionSkillFigures(string sessionKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        return database.QueryRows<StoredSkillInvocation>(
            RecordStatements.SkillInvocations(RecordScope.Sessions([sessionKey])),
            static reader => new StoredSkillInvocation(
                SpanId: reader.GetString(reader.GetOrdinal("span_id")),
                SkillName: reader.GetString(reader.GetOrdinal("skill_name"))));
    }

    /// <inheritdoc />
    public TurnSkillFigure? SessionTurnSkillFigure(string sessionKey, int turnIndex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);

        SessionSpans spans = SessionSpans.Read(database, projections, sessionKey);
        IReadOnlyList<(int Position, SessionSpan Record)> turnEntries = spans.Turns;
        if (turnIndex < 0 || turnIndex >= turnEntries.Count)
        {
            return null;
        }

        SessionSpan turnRecord = turnEntries[turnIndex].Record;
        HashSet<string> turnSpans = new(turnEntries.Select(static entry => entry.Record.SpanId), StringComparer.Ordinal);
        IReadOnlyList<StoredSkillListing> listings = SessionSkillListings(sessionKey);
        IReadOnlyList<StoredSkillInvocation> invocations = SessionSkillFigures(sessionKey);

        List<string> listedNames = [.. listings
            .Where(listing => string.Equals(listing.SpanId, turnRecord.SpanId, StringComparison.Ordinal))
            .Select(static listing => listing.SkillName)];
        List<string> invokedNames = [.. invocations
            .Where(invocation => string.Equals(invocation.SpanId, turnRecord.SpanId, StringComparison.Ordinal))
            .Select(static invocation => invocation.SkillName)];

        bool listingOnUnprojected = listings.Any(listing => !turnSpans.Contains(listing.SpanId));

        // The off-turn rows the application judges: each invocation's owning record op decides
        // whether it is a model call the projection may have merged away. The ops come from the
        // spans already read, so the number of off-turn invocations adds no query.
        HashSet<string> modelCallSpans = new(
            spans.All.Where(static span => span.Op == RecordOp.LlmInvoke).Select(static span => span.SpanId),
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
        return database.QueryRows<StoredSkillListing>(new SessionSkillListingRows { SessionKey = sessionKey }, static reader =>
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
        PageWindow window = new(page, limit);
        bool? droidFromFile = ResolveDroidFileSourceOnly(sessionKey);
        IStoreStatement loads = SectionSortOrder.IsAscending(order)
            ? new SessionSkillLoadsAscending { SessionKey = sessionKey, DroidFromFile = droidFromFile, Page = window }
            : new SessionSkillLoadsDescending { SessionKey = sessionKey, DroidFromFile = droidFromFile, Page = window };

        IReadOnlyList<StoredKwSkillLoad> results = database.QueryRows<StoredKwSkillLoad>(
            loads,
            static reader => new StoredKwSkillLoad(
                SpanId: reader.GetString(reader.GetOrdinal("span_id")),
                ToolName: reader.GetString(reader.GetOrdinal("tool_name")),
                McpServerName: SqlText.ReadNullableString(reader, "server_name"),
                McpToolName: SqlText.ReadNullableString(reader, "server_tool_name"),
                ReplyHead: SqlText.ReadNullableString(reader, "reply_head"),
                StartedAtUtc: SqlText.ParseTimestampRequired(reader.GetString(reader.GetOrdinal("started_at_utc")), "record.started_at_utc")));

        IReadOnlyList<int> countRows = database.QueryRows<int>(
            new CountSessionSkillLoads { SessionKey = sessionKey, DroidFromFile = droidFromFile },
            static reader => reader.GetInt32(reader.GetOrdinal("page_total")));
        if (countRows.Count != 1)
        {
            throw new StoredDataException($"Expected 1 count row for the session KW skill load page, got {countRows.Count.ToString(CultureInfo.InvariantCulture)}.");
        }

        return new SessionKwSkillLoadPageResult(results, countRows[0]);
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
