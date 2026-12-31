using KyberDash.Contracts.Repositories;
using KyberDash.Core.Repositories;
using KyberDash.Data.Repositories.Statements;
using KyberDash.Domain;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories;

/// <summary>Reads whole precomputed sessions: the header, and the rows of each detail table.</summary>
internal sealed class SessionProjectionReader : ISessionProjectionReads
{
    private readonly IStoreDatabase database;

    /// <summary>Creates the reader.</summary>
    /// <param name="database">Database the reads run against.</param>
    public SessionProjectionReader(IStoreDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        this.database = database;
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionProjection> ListSessionProjections(string? harnessId = null) =>
        Read(harnessId is null ? new AllSessionProjections() : new SessionProjectionsOfHarness { HarnessId = harnessId });

    /// <inheritdoc />
    public StoredSessionProjection? GetSessionProjection(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        return Read(new SessionHeadersByKey { SessionKeys = [sessionId] }) is [StoredSessionProjection found, ..] ? found : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionTurn> GetSessionTurns(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        return database.QueryRows(
            new ProjectedSessionTurns { SessionKeys = [sessionId] },
            ReadTurn);
    }

    /// <summary>Reads the columns <see cref="SessionProjectionSql.HeaderColumns"/> selects.</summary>
    /// <param name="reader">Reader positioned on a header row.</param>
    /// <returns>The projection header.</returns>
    internal static StoredSessionHeader ReadHeader(SqliteDataReader reader) => new(
        Text(reader, "session_id"),
        Text(reader, "label"),
        SqlText.ReadFlag(reader, "session_projection", "is_subagent"),
        Int32(reader, "span_count"),
        Text(reader, "started_at_utc"),
        Text(reader, "ended_at_utc"),
        SqlText.ReadNullableString(reader, "parent_session_id"),
        SqlText.ReadNullableString(reader, "agent_name"),
        Int64(reader, "included_in_parent") == 1L,
        SqlText.ReadNullableString(reader, "context_unmeasurable_reason"),
        SqlText.ReadNullableString(reader, "schema_unmeasurable_reason"));

    private static string Text(SqliteDataReader reader, string column) => reader.GetString(reader.GetOrdinal(column));

    private static long Int64(SqliteDataReader reader, string column) => reader.GetInt64(reader.GetOrdinal(column));

    private static int Int32(SqliteDataReader reader, string column) => reader.GetInt32(reader.GetOrdinal(column));

    private static StoredSessionTurn ReadTurn(SqliteDataReader reader) =>
        new(Text(reader, "session_id"), Int32(reader, "position"), Text(reader, "span_id"));

    private Dictionary<TKey, List<TValue>> ReadGroups<TKey, TValue>(IStoreStatement statement, Func<SqliteDataReader, (TKey Key, TValue Value)> map)
        where TKey : notnull =>
        SqlText.Group(database.QueryRows(statement, map));

    private List<StoredSessionProjection> Read(IStoreStatement statement)
    {
        IReadOnlyList<StoredSessionHeader> headers = database.QueryRows(statement, ReadHeader);
        if (headers.Count == 0)
        {
            return [];
        }

        string[] keys = [.. headers.Select(static header => header.SessionId)];
        SessionProjectionRowSets rows = new(
            ReadGroups(new ProjectedSessionRequests { SessionKeys = keys }, static reader => (Text(reader, "session_id"), Text(reader, "request_span_id"))),
            ReadGroups(
                new ProjectedSessionTurns { SessionKeys = keys },
                static reader => (Text(reader, "session_id"), ReadTurn(reader))),
            ReadContextRows(keys),
            database.QueryRows(new ProjectedSchemas { SessionKeys = keys }, ReadSchemaHeader).ToDictionary(StringComparer.Ordinal),
            ReadGroups(new ProjectedRankedTools { SessionKeys = keys }, ReadRankedTool),
            ReadGroups(
                new ProjectedSchemaServers { SessionKeys = keys },
                static reader => (Text(reader, "session_id"), new StoredSchemaServerTokens(Text(reader, "server_name"), Int64(reader, "tokens")))),
            ReadGroups(new ProjectedTimelineSubagents { SessionKeys = keys }, static reader => (Text(reader, "session_id"), Text(reader, "span_id"))),
            ReadGroups(new ProjectedTimelineAuxiliaries { SessionKeys = keys }, static reader => (Text(reader, "session_id"), Text(reader, "span_id"))));
        return BuildSessionProjections(headers, rows);
    }

    private ContextRowSets ReadContextRows(string[] keys) =>
        new(
            database.QueryRows(new ProjectedContexts { SessionKeys = keys }, ReadContextHeader).ToDictionary(StringComparer.Ordinal),
            ReadGroups(new ProjectedObservedBuckets { SessionKeys = keys }, static reader => (Text(reader, "session_id"), Text(reader, "bucket"))),
            ReadGroups(
                new ProjectedDerivedCounts { SessionKeys = keys },
                static reader => (Text(reader, "session_id"), new StoredSessionContextDerivedCount(Text(reader, "counter"), Int64(reader, "count")))),
            ReadGroups(new ProjectedFlaggedTurns { SessionKeys = keys }, static reader => (Text(reader, "session_id"), Int32(reader, "turn_index"))),
            ReadGroups(new ProjectedContextTurns { SessionKeys = keys }, ReadContextTurn),
            ReadGroups(
                new ProjectedTurnBuckets { SessionKeys = keys },
                static reader => (ReadTurnKey(reader), new StoredTurnBucketTokens(Text(reader, "bucket"), Int64(reader, "tokens")))),
            ReadGroups(
                new ProjectedTurnServerDefinitions { SessionKeys = keys },
                static reader => (ReadTurnKey(reader), new StoredTurnServerDefinitionTokens(Text(reader, "server"), Int64(reader, "tokens")))),
            ReadGroups(
                new ProjectedTurnTokenizers { SessionKeys = keys },
                static reader => (ReadTurnKey(reader), new TokenizerLabel(Text(reader, "tokenizer"), SqlText.ReadFlag(reader, "session_context_turn_tokenizer", "is_model_own")))));

    private static (string SessionId, int Position) ReadTurnKey(SqliteDataReader reader) => (Text(reader, "session_id"), Int32(reader, "position"));

    private static (string SessionId, RawContextHeader Header) ReadContextHeader(SqliteDataReader reader) => (
        reader.GetString(reader.GetOrdinal("session_id")),
        new RawContextHeader(
            reader.GetInt64(reader.GetOrdinal("context_limit")),
            reader.GetString(reader.GetOrdinal("context_limit_source")),
            reader.GetInt64(reader.GetOrdinal("residual_total")),
            reader.GetDouble(reader.GetOrdinal("fresh_jump_factor")),
            reader.GetDouble(reader.GetOrdinal("accumulation_rate"))));

    private static (string SessionId, RawContextTurnHeader Header) ReadContextTurn(SqliteDataReader reader) => (
        reader.GetString(reader.GetOrdinal("session_id")),
        new RawContextTurnHeader(
            reader.GetInt32(reader.GetOrdinal("position")),
            reader.GetInt64(reader.GetOrdinal("input_tokens")),
            reader.GetInt64(reader.GetOrdinal("bucketed_tokens")),
            reader.GetInt64(reader.GetOrdinal("residual_tokens")),
            reader.GetString(reader.GetOrdinal("residual_attribution")),
            reader.GetInt64(reader.GetOrdinal("builtin_tool_definition_tokens")),
            reader.GetInt64(reader.GetOrdinal("fresh_input")),
            SqlText.ReadNullableInt64(reader, "headroom"),
            SqlText.ReadNullableDouble(reader, "pressure"),
            SqlText.ReadNullableDouble(reader, "rate"),
            SqlText.ReadNullableInt64(reader, "block_count"),
            SqlText.ReadNullableInt64(reader, "tokens"),
            SqlText.ReadNullableInt64(reader, "previous_fresh_input"),
            SqlText.ReadNullableDouble(reader, "factor"),
            SqlText.ReadNullableInt64(reader, "non_resident_tokens")));

    private static (string SessionId, (int InvocationCount, int TurnCount, long? Unused) Header) ReadSchemaHeader(SqliteDataReader reader) => (
        reader.GetString(reader.GetOrdinal("session_id")),
        (reader.GetInt32(reader.GetOrdinal("invocation_count")),
        reader.GetInt32(reader.GetOrdinal("turn_count")),
        SqlText.ReadNullableInt64(reader, "token_residencies")));

    private static (string SessionId, StoredSchemaRankedTool Tool) ReadRankedTool(SqliteDataReader reader) => (
        reader.GetString(reader.GetOrdinal("session_id")),
        new StoredSchemaRankedTool(
            reader.GetInt32(reader.GetOrdinal("position")),
            reader.GetString(reader.GetOrdinal("tool_name")),
            reader.GetInt64(reader.GetOrdinal("cost_tokens")),
            SqlText.ReadFlag(reader, "session_schema_ranked_tool", "invoked"),
            SqlText.ReadNullableString(reader, "server_name")));

    private static List<StoredSessionProjection> BuildSessionProjections(
        IReadOnlyList<StoredSessionHeader> projHeaders,
        SessionProjectionRowSets rows)
    {
        List<StoredSessionProjection> projections = new(projHeaders.Count);
        foreach (StoredSessionHeader header in projHeaders)
        {
            StoredSessionSchema? schema = null;
            if (rows.SchemaHeadersBySess.TryGetValue(header.SessionId, out (int InvocationCount, int TurnCount, long? Unused) schHeader))
            {
                schema = new StoredSessionSchema(
                    schHeader.InvocationCount,
                    schHeader.TurnCount,
                    rows.RankedToolsBySess.TryGetValue(header.SessionId, out List<StoredSchemaRankedTool>? rtList) ? rtList : [],
                    rows.SchemaServersBySess.TryGetValue(header.SessionId, out List<StoredSchemaServerTokens>? ssList) ? ssList : [],
                    schHeader.Unused);
            }

            IReadOnlyList<string>? timelineSubagents = rows.SubagentsBySess.TryGetValue(header.SessionId, out List<string>? subList) && subList.Count > 0
                ? subList
                : null;
            IReadOnlyList<string>? timelineAuxiliaries = rows.AuxiliariesBySess.TryGetValue(header.SessionId, out List<string>? auxList) && auxList.Count > 0
                ? auxList
                : null;

            projections.Add(new StoredSessionProjection(
                header.SessionId,
                header.Label,
                header.IsSubagent,
                header.SpanCount,
                header.StartedAtUtc,
                header.EndedAtUtc,
                header.ParentSessionId,
                header.AgentName,
                header.IncludedInParent,
                rows.RequestsBySess.TryGetValue(header.SessionId, out List<string>? reqList) ? reqList : [],
                rows.TurnsBySess.TryGetValue(header.SessionId, out List<StoredSessionTurn>? turnList) ? turnList : [],
                BuildContext(header.SessionId, rows.Context),
                header.ContextUnmeasurableReason,
                schema,
                header.SchemaUnmeasurableReason,
                timelineSubagents,
                timelineAuxiliaries));
        }

        return projections;
    }

    private static StoredSessionContext? BuildContext(string sessionId, ContextRowSets rows)
    {
        if (!rows.CtxHeadersBySess.TryGetValue(sessionId, out RawContextHeader? ctxHeader))
        {
            return null;
        }

        List<RawContextTurnHeader> rawTurns = rows.CtxTurnsBySess.TryGetValue(sessionId, out List<RawContextTurnHeader>? ct)
            ? ct
            : [];
        List<StoredSessionContextTurn> ctxTurns = new(rawTurns.Count);
        foreach (RawContextTurnHeader rt in rawTurns)
        {
            (string, int) turnKey = (sessionId, rt.Position);
            // A turn with no label rows means its figures came only from harness-reported
            // counts — the schema-29 rebuild leaves no unlabelled measured row — so it is
            // shown as reported, never as not measured.
            ctxTurns.Add(new StoredSessionContextTurn(
                rt.Position,
                rt.InputTokens,
                rt.BucketedTokens,
                rt.ResidualTokens,
                rt.ResidualAttribution,
                rt.BuiltinToolDefinitionTokens,
                rt.FreshInput,
                rows.CtxBucketsByTurn.TryGetValue(turnKey, out List<StoredTurnBucketTokens>? bkts) ? bkts : [],
                rows.CtxServersByTurn.TryGetValue(turnKey, out List<StoredTurnServerDefinitionTokens>? srvs) ? srvs : [],
                rt.Headroom,
                rt.Pressure,
                rt.AccumulationRate,
                rt.StrippedBlockCount,
                rt.StrippedTokens,
                rt.PreviousFreshInput,
                rt.FreshJumpFactor,
                rt.NonResidentTokens)
            {
                Tokenizers = rows.CtxTokenizersByTurn.TryGetValue(turnKey, out List<TokenizerLabel>? labels) ? labels : [],
            });
        }

        return new StoredSessionContext(
            ctxHeader.ContextLimit,
            ctxHeader.ContextLimitSource,
            ctxHeader.ResidualTotal,
            ctxHeader.FreshJumpFactor,
            ctxHeader.AccumulationRate,
            rows.ObsBucketsBySess.TryGetValue(sessionId, out List<string>? obs) ? obs : [],
            rows.DerivedBySess.TryGetValue(sessionId, out List<StoredSessionContextDerivedCount>? der) ? der : [],
            rows.FlaggedBySess.TryGetValue(sessionId, out List<int>? flg) ? flg : [],
            ctxTurns);
    }

    private sealed record RawContextHeader(
        long ContextLimit,
        string ContextLimitSource,
        long ResidualTotal,
        double FreshJumpFactor,
        double AccumulationRate);

    private sealed record RawContextTurnHeader(
        int Position,
        long InputTokens,
        long BucketedTokens,
        long ResidualTokens,
        string ResidualAttribution,
        long BuiltinToolDefinitionTokens,
        long FreshInput,
        long? Headroom,
        double? Pressure,
        double? AccumulationRate,
        long? StrippedBlockCount,
        long? StrippedTokens,
        long? PreviousFreshInput,
        double? FreshJumpFactor,
        long? NonResidentTokens);

    private sealed record ContextRowSets(
        Dictionary<string, RawContextHeader> CtxHeadersBySess,
        Dictionary<string, List<string>> ObsBucketsBySess,
        Dictionary<string, List<StoredSessionContextDerivedCount>> DerivedBySess,
        Dictionary<string, List<int>> FlaggedBySess,
        Dictionary<string, List<RawContextTurnHeader>> CtxTurnsBySess,
        Dictionary<(string SessionId, int Position), List<StoredTurnBucketTokens>> CtxBucketsByTurn,
        Dictionary<(string SessionId, int Position), List<StoredTurnServerDefinitionTokens>> CtxServersByTurn,
        Dictionary<(string SessionId, int Position), List<TokenizerLabel>> CtxTokenizersByTurn);

    private sealed record SessionProjectionRowSets(
        Dictionary<string, List<string>> RequestsBySess,
        Dictionary<string, List<StoredSessionTurn>> TurnsBySess,
        ContextRowSets Context,
        Dictionary<string, (int InvocationCount, int TurnCount, long? Unused)> SchemaHeadersBySess,
        Dictionary<string, List<StoredSchemaRankedTool>> RankedToolsBySess,
        Dictionary<string, List<StoredSchemaServerTokens>> SchemaServersBySess,
        Dictionary<string, List<string>> SubagentsBySess,
        Dictionary<string, List<string>> AuxiliariesBySess);
}
