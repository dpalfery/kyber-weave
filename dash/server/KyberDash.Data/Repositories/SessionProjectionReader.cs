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
            static reader => new StoredSessionTurn(reader.GetString(0), reader.GetInt32(1), reader.GetString(2)));
    }

    /// <summary>
    /// Reads the eleven projection header columns <see cref="SessionProjectionSql.HeaderColumns"/>
    /// selects, starting at <paramref name="startIndex"/>.
    /// </summary>
    /// <param name="reader">Reader positioned on a header row.</param>
    /// <param name="startIndex">Index of the session id column.</param>
    /// <returns>The projection header.</returns>
    internal static StoredSessionHeader ReadHeader(SqliteDataReader reader, int startIndex) => new(
        reader.GetString(startIndex),
        reader.GetString(startIndex + 1),
        reader.GetInt64(startIndex + 2) == 1L,
        reader.GetInt32(startIndex + 3),
        reader.GetString(startIndex + 4),
        reader.GetString(startIndex + 5),
        reader.IsDBNull(startIndex + 6) ? null : reader.GetString(startIndex + 6),
        reader.IsDBNull(startIndex + 7) ? null : reader.GetString(startIndex + 7),
        reader.GetInt64(startIndex + 8) == 1L,
        reader.IsDBNull(startIndex + 9) ? null : reader.GetString(startIndex + 9),
        reader.IsDBNull(startIndex + 10) ? null : reader.GetString(startIndex + 10));

    private Dictionary<TKey, List<TValue>> ReadGroups<TKey, TValue>(IStoreStatement statement, Func<SqliteDataReader, (TKey Key, TValue Value)> map)
        where TKey : notnull =>
        SqlText.Group(database.QueryRows(statement, map));

    private List<StoredSessionProjection> Read(IStoreStatement statement)
    {
        IReadOnlyList<StoredSessionHeader> headers = database.QueryRows(statement, static reader => ReadHeader(reader, 0));
        if (headers.Count == 0)
        {
            return [];
        }

        string[] keys = [.. headers.Select(static header => header.SessionId)];
        SessionProjectionRowSets rows = new(
            ReadGroups(new ProjectedSessionRequests { SessionKeys = keys }, static reader => (reader.GetString(0), reader.GetString(1))),
            ReadGroups(
                new ProjectedSessionTurns { SessionKeys = keys },
                static reader => (reader.GetString(0), new StoredSessionTurn(reader.GetString(0), reader.GetInt32(1), reader.GetString(2)))),
            ReadContextRows(keys),
            database.QueryRows(new ProjectedSchemas { SessionKeys = keys }, ReadSchemaHeader).ToDictionary(StringComparer.Ordinal),
            ReadGroups(new ProjectedRankedTools { SessionKeys = keys }, ReadRankedTool),
            ReadGroups(
                new ProjectedSchemaServers { SessionKeys = keys },
                static reader => (reader.GetString(0), new StoredSchemaServerTokens(reader.GetString(1), reader.GetInt64(2)))),
            ReadGroups(new ProjectedTimelineSubagents { SessionKeys = keys }, static reader => (reader.GetString(0), reader.GetString(1))),
            ReadGroups(new ProjectedTimelineAuxiliaries { SessionKeys = keys }, static reader => (reader.GetString(0), reader.GetString(1))));
        return BuildSessionProjections(headers, rows);
    }

    private ContextRowSets ReadContextRows(string[] keys) =>
        new(
            database.QueryRows(new ProjectedContexts { SessionKeys = keys }, ReadContextHeader).ToDictionary(StringComparer.Ordinal),
            ReadGroups(new ProjectedObservedBuckets { SessionKeys = keys }, static reader => (reader.GetString(0), reader.GetString(1))),
            ReadGroups(
                new ProjectedDerivedCounts { SessionKeys = keys },
                static reader => (reader.GetString(0), new StoredSessionContextDerivedCount(reader.GetString(1), reader.GetInt64(2)))),
            ReadGroups(new ProjectedFlaggedTurns { SessionKeys = keys }, static reader => (reader.GetString(0), reader.GetInt32(1))),
            ReadGroups(new ProjectedContextTurns { SessionKeys = keys }, ReadContextTurn),
            ReadGroups(
                new ProjectedTurnBuckets { SessionKeys = keys },
                static reader => (ReadTurnKey(reader), new StoredTurnBucketTokens(reader.GetString(2), reader.GetInt64(3)))),
            ReadGroups(
                new ProjectedTurnServerDefinitions { SessionKeys = keys },
                static reader => (ReadTurnKey(reader), new StoredTurnServerDefinitionTokens(reader.GetString(2), reader.GetInt64(3)))),
            ReadGroups(
                new ProjectedTurnTokenizers { SessionKeys = keys },
                static reader => (ReadTurnKey(reader), new TokenizerLabel(reader.GetString(2), reader.GetInt64(3) == 1L))));

    private static (string SessionId, int Position) ReadTurnKey(SqliteDataReader reader) => (reader.GetString(0), reader.GetInt32(1));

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
            reader.GetInt64(reader.GetOrdinal("invoked")) == 1L,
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
