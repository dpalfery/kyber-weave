using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Reads the context totals of the sessions.</summary>
[StoreSql("""
    SELECT session_id, context_limit, context_limit_source, residual_total, fresh_jump_factor, accumulation_rate
    FROM session_context
    WHERE session_id IN (SELECT value FROM json_each($sessionKeys))
    """)]
internal sealed record ProjectedContexts : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads the kinds of content seen in the sessions, in storage order.</summary>
[StoreSql("""
    SELECT session_id, bucket
    FROM session_context_observed_part
    WHERE session_id IN (SELECT value FROM json_each($sessionKeys))
    ORDER BY session_id ASC, rowid ASC
    """)]
internal sealed record ProjectedObservedBuckets : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads the counts of derived figures in the sessions, in storage order.</summary>
[StoreSql("""
    SELECT session_id, counter, count
    FROM session_context_derived_count
    WHERE session_id IN (SELECT value FROM json_each($sessionKeys))
    ORDER BY session_id ASC, rowid ASC
    """)]
internal sealed record ProjectedDerivedCounts : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads the turns the sessions' context flags, in turn order.</summary>
[StoreSql("""
    SELECT session_id, turn_index
    FROM session_context_flagged_turn
    WHERE session_id IN (SELECT value FROM json_each($sessionKeys))
    ORDER BY session_id ASC, turn_index ASC
    """)]
internal sealed record ProjectedFlaggedTurns : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads the context figures of each turn of the sessions, in turn order.</summary>
[StoreSql("""
    SELECT t.session_id, t.position, t.input_tokens, t.bucketed_tokens, t.residual_tokens,
    t.residual_attribution, t.builtin_tool_definition_tokens, t.fresh_input,
    h.headroom, h.pressure, a.rate, si.block_count, si.tokens,
    fj.previous_fresh_input, fj.factor, nr.tokens AS non_resident_tokens
    FROM session_context_turn t
    LEFT JOIN session_context_turn_headroom h ON h.session_id = t.session_id AND h.position = t.position
    LEFT JOIN session_context_turn_accumulation a ON a.session_id = t.session_id AND a.position = t.position
    LEFT JOIN session_context_turn_stripped_instructions si ON si.session_id = t.session_id AND si.position = t.position
    LEFT JOIN session_context_turn_fresh_jump fj ON fj.session_id = t.session_id AND fj.position = t.position
    LEFT JOIN session_context_turn_non_resident nr ON nr.session_id = t.session_id AND nr.position = t.position
    WHERE t.session_id IN (SELECT value FROM json_each($sessionKeys))
    ORDER BY t.session_id ASC, t.position ASC
    """)]
internal sealed record ProjectedContextTurns : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads the tokens of each kind of content per turn, in turn and storage order.</summary>
[StoreSql("""
    SELECT session_id, position, bucket, tokens
    FROM session_context_turn_bucket
    WHERE session_id IN (SELECT value FROM json_each($sessionKeys))
    ORDER BY session_id ASC, position ASC, rowid ASC
    """)]
internal sealed record ProjectedTurnBuckets : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads the tokens of each server's tool definitions per turn, in turn and storage order.</summary>
[StoreSql("""
    SELECT session_id, position, server, tokens
    FROM session_context_turn_server_definitions
    WHERE session_id IN (SELECT value FROM json_each($sessionKeys))
    ORDER BY session_id ASC, position ASC, rowid ASC
    """)]
internal sealed record ProjectedTurnServerDefinitions : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads the tokenizers that measured each turn, in turn order and by name.</summary>
[StoreSql("""
    SELECT session_id, position, tokenizer, is_model_own
    FROM session_context_turn_tokenizer
    WHERE session_id IN (SELECT value FROM json_each($sessionKeys))
    ORDER BY session_id ASC, position ASC, tokenizer ASC
    """)]
internal sealed record ProjectedTurnTokenizers : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads the tool schema totals of the sessions.</summary>
[StoreSql("""
    SELECT t.session_id, t.invocation_count, t.turn_count, u.token_residencies
    FROM session_schema t
    LEFT JOIN session_schema_unused u ON u.session_id = t.session_id
    WHERE t.session_id IN (SELECT value FROM json_each($sessionKeys))
    """)]
internal sealed record ProjectedSchemas : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads the tools of the sessions by rank.</summary>
[StoreSql("""
    SELECT t.session_id, t.position, t.tool_name, t.cost_tokens, t.invoked, s.server_name
    FROM session_schema_ranked_tool t
    LEFT JOIN session_schema_ranked_tool_server s ON s.session_id = t.session_id AND s.position = t.position
    WHERE t.session_id IN (SELECT value FROM json_each($sessionKeys))
    ORDER BY t.session_id ASC, t.position ASC
    """)]
internal sealed record ProjectedRankedTools : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads the tokens of each server's tool schemas in the sessions, in storage order.</summary>
[StoreSql("""
    SELECT session_id, server_name, tokens
    FROM session_schema_server
    WHERE session_id IN (SELECT value FROM json_each($sessionKeys))
    ORDER BY session_id ASC, rowid ASC
    """)]
internal sealed record ProjectedSchemaServers : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads the subagent spans of the sessions' timelines, in storage order.</summary>
[StoreSql("""
    SELECT session_id, span_id
    FROM session_timeline_subagent
    WHERE session_id IN (SELECT value FROM json_each($sessionKeys))
    ORDER BY session_id ASC, rowid ASC
    """)]
internal sealed record ProjectedTimelineSubagents : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads the auxiliary spans of the sessions' timelines, in storage order.</summary>
[StoreSql("""
    SELECT session_id, span_id
    FROM session_timeline_auxiliary
    WHERE session_id IN (SELECT value FROM json_each($sessionKeys))
    ORDER BY session_id ASC, rowid ASC
    """)]
internal sealed record ProjectedTimelineAuxiliaries : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}
