using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Deletes a precomputed session and, by cascade, its details.</summary>
[StoreSql("DELETE FROM session_projection WHERE session_id = $sessionId;")]
internal sealed record DeleteSessionProjection : IStoreStatement
{
    /// <summary>Session to delete.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_projection", "session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}

/// <summary>Deletes the turns of a session.</summary>
[StoreSql("DELETE FROM session_turn WHERE session_id = $sessionId;")]
internal sealed record DeleteSessionTurns : IStoreStatement
{
    /// <summary>Session to clear.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_turn", "session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}

/// <summary>Stores a precomputed session.</summary>
[StoreSql("""
    INSERT INTO session_projection (session_id, label, is_subagent, span_count, started_at_utc, ended_at_utc)
    VALUES ($sessionId, $label, $isSubagent, $spanCount, $startedAtUtc, $endedAtUtc);
    """)]
internal sealed record InsertSessionProjection : IStoreStatement
{
    /// <summary>The session.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_projection", "session_id", value); }

    /// <summary>Label to show.</summary>
    public required string Label { get; init => field = StoreValue.Text("session_projection", "label", value); }

    /// <summary>Whether it is a subagent.</summary>
    public required bool IsSubagent { get; init; }

    /// <summary>Number of spans.</summary>
    public required int SpanCount { get; init; }

    /// <summary>When it started.</summary>
    public required string StartedAtUtc { get; init => field = StoreValue.NonEmptyText("session_projection", "started_at_utc", value); }

    /// <summary>When it ended.</summary>
    public required string EndedAtUtc { get; init => field = StoreValue.NonEmptyText("session_projection", "ended_at_utc", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$label", SqliteType.Text).Value = Label;
        parameters.Add("$isSubagent", SqliteType.Integer).Value = IsSubagent;
        parameters.Add("$spanCount", SqliteType.Integer).Value = SpanCount;
        parameters.Add("$startedAtUtc", SqliteType.Text).Value = StartedAtUtc;
        parameters.Add("$endedAtUtc", SqliteType.Text).Value = EndedAtUtc;
    }
}

/// <summary>Stores the parent of a session.</summary>
[StoreSql("INSERT INTO session_projection_parent (session_id, parent_session_id) VALUES ($sessionId, $parentSessionId);")]
internal sealed record InsertSessionProjectionParent : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_projection_parent", "session_id", value); }

    /// <summary>The parent.</summary>
    public required string ParentSessionId { get; init => field = StoreValue.Text("session_projection_parent", "parent_session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$parentSessionId", SqliteType.Text).Value = ParentSessionId;
    }
}

/// <summary>Stores the agent that ran a session.</summary>
[StoreSql("INSERT INTO session_projection_agent (session_id, agent_name) VALUES ($sessionId, $agentName);")]
internal sealed record InsertSessionProjectionAgent : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_projection_agent", "session_id", value); }

    /// <summary>Name of the agent.</summary>
    public required string AgentName { get; init => field = StoreValue.Text("session_projection_agent", "agent_name", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$agentName", SqliteType.Text).Value = AgentName;
    }
}

/// <summary>Marks a session as counted in its parent.</summary>
[StoreSql("INSERT INTO session_projection_included_in_parent (session_id) VALUES ($sessionId);")]
internal sealed record InsertSessionProjectionIncludedInParent : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_projection_included_in_parent", "session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}

/// <summary>Stores one request of a session.</summary>
[StoreSql("INSERT INTO session_request (session_id, position, request_span_id) VALUES ($sessionId, $position, $requestSpanId);")]
internal sealed record InsertSessionRequest : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_request", "session_id", value); }

    /// <summary>Position of the request.</summary>
    public required int Position { get; init; }

    /// <summary>Span of the request.</summary>
    public required string RequestSpanId { get; init => field = StoreValue.Text("session_request", "request_span_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$requestSpanId", SqliteType.Text).Value = RequestSpanId;
    }
}

/// <summary>Stores one turn of a session.</summary>
[StoreSql("INSERT INTO session_turn (session_id, position, span_id) VALUES ($sessionId, $position, $spanId);")]
internal sealed record InsertSessionTurn : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_turn", "session_id", value); }

    /// <summary>Position of the turn in the session.</summary>
    public required int Position { get; init; }

    /// <summary>Span of the turn.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("session_turn", "span_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
    }
}

/// <summary>Stores why a session's context cannot be measured.</summary>
[StoreSql("INSERT INTO session_context_unmeasurable (session_id, reason) VALUES ($sessionId, $reason);")]
internal sealed record InsertSessionContextUnmeasurable : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_context_unmeasurable", "session_id", value); }

    /// <summary>The reason.</summary>
    public required string Reason { get; init => field = StoreValue.Text("session_context_unmeasurable", "reason", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$reason", SqliteType.Text).Value = Reason;
    }
}

/// <summary>Stores why a session's tool schemas cannot be measured.</summary>
[StoreSql("INSERT INTO session_schema_unmeasurable (session_id, reason) VALUES ($sessionId, $reason);")]
internal sealed record InsertSessionSchemaUnmeasurable : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_schema_unmeasurable", "session_id", value); }

    /// <summary>The reason.</summary>
    public required string Reason { get; init => field = StoreValue.Text("session_schema_unmeasurable", "reason", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$reason", SqliteType.Text).Value = Reason;
    }
}

/// <summary>Stores one subagent span of a session's timeline.</summary>
[StoreSql("INSERT INTO session_timeline_subagent (session_id, span_id) VALUES ($sessionId, $spanId);")]
internal sealed record InsertSessionTimelineSubagent : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_timeline_subagent", "session_id", value); }

    /// <summary>The span.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("session_timeline_subagent", "span_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
    }
}

/// <summary>Stores one auxiliary span of a session's timeline.</summary>
[StoreSql("INSERT INTO session_timeline_auxiliary (session_id, span_id) VALUES ($sessionId, $spanId);")]
internal sealed record InsertSessionTimelineAuxiliary : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_timeline_auxiliary", "session_id", value); }

    /// <summary>The span.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("session_timeline_auxiliary", "span_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
    }
}

/// <summary>Stores the context totals of a session.</summary>
[StoreSql("""
    INSERT INTO session_context (session_id, context_limit, context_limit_source, residual_total, fresh_jump_factor, accumulation_rate)
    VALUES ($sessionId, $contextLimit, $contextLimitSource, $residualTotal, $freshJumpFactor, $accumulationRate);
    """)]
internal sealed record InsertSessionContext : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_context", "session_id", value); }

    /// <summary>Size of the context window in tokens.</summary>
    public required long ContextLimit { get; init; }

    /// <summary>Where the size came from.</summary>
    public required string ContextLimitSource { get; init => field = StoreValue.Text("session_context", "context_limit_source", value); }

    /// <summary>Tokens no part explains.</summary>
    public required long ResidualTotal { get; init; }

    /// <summary>Factor that flags a jump in fresh input.</summary>
    public required double FreshJumpFactor { get; init => field = StoreValue.Finite("session_context", "fresh_jump_factor", value); }

    /// <summary>Tokens added per turn.</summary>
    public required double AccumulationRate { get; init => field = StoreValue.Finite("session_context", "accumulation_rate", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$contextLimit", SqliteType.Integer).Value = ContextLimit;
        parameters.Add("$contextLimitSource", SqliteType.Text).Value = ContextLimitSource;
        parameters.Add("$residualTotal", SqliteType.Integer).Value = ResidualTotal;
        parameters.Add("$freshJumpFactor", SqliteType.Real).Value = FreshJumpFactor;
        parameters.Add("$accumulationRate", SqliteType.Real).Value = AccumulationRate;
    }
}

/// <summary>Stores one kind of content seen in a session.</summary>
[StoreSql("INSERT INTO session_context_observed_part (session_id, bucket) VALUES ($sessionId, $bucket);")]
internal sealed record InsertSessionContextObservedPart : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_context_observed_part", "session_id", value); }

    /// <summary>The kind of content.</summary>
    public required string Bucket { get; init => field = StoreValue.Text("session_context_observed_part", "bucket", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$bucket", SqliteType.Text).Value = Bucket;
    }
}

/// <summary>Stores how often a figure of a session was derived.</summary>
[StoreSql("INSERT INTO session_context_derived_count (session_id, counter, count) VALUES ($sessionId, $counter, $count);")]
internal sealed record InsertSessionContextDerivedCount : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_context_derived_count", "session_id", value); }

    /// <summary>Name of the counter.</summary>
    public required string Counter { get; init => field = StoreValue.Text("session_context_derived_count", "counter", value); }

    /// <summary>The count.</summary>
    public required long Count { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$counter", SqliteType.Text).Value = Counter;
        parameters.Add("$count", SqliteType.Integer).Value = Count;
    }
}

/// <summary>Stores one turn a session's context flags.</summary>
[StoreSql("INSERT INTO session_context_flagged_turn (session_id, turn_index) VALUES ($sessionId, $turnIndex);")]
internal sealed record InsertSessionContextFlaggedTurn : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_context_flagged_turn", "session_id", value); }

    /// <summary>Index of the turn.</summary>
    public required int TurnIndex { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$turnIndex", SqliteType.Integer).Value = TurnIndex;
    }
}

/// <summary>Stores the tool schema totals of a session.</summary>
[StoreSql("INSERT INTO session_schema (session_id, invocation_count, turn_count) VALUES ($sessionId, $invocationCount, $turnCount);")]
internal sealed record InsertSessionSchema : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_schema", "session_id", value); }

    /// <summary>Number of tool calls.</summary>
    public required int InvocationCount { get; init; }

    /// <summary>Number of turns.</summary>
    public required int TurnCount { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$invocationCount", SqliteType.Integer).Value = InvocationCount;
        parameters.Add("$turnCount", SqliteType.Integer).Value = TurnCount;
    }
}

/// <summary>Stores one tool of a session by rank.</summary>
[StoreSql("""
    INSERT INTO session_schema_ranked_tool (session_id, position, tool_name, cost_tokens, invoked)
    VALUES ($sessionId, $position, $toolName, $costTokens, $invoked);
    """)]
internal sealed record InsertSessionSchemaRankedTool : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_schema_ranked_tool", "session_id", value); }

    /// <summary>Rank of the tool.</summary>
    public required int Position { get; init; }

    /// <summary>Name of the tool.</summary>
    public required string ToolName { get; init => field = StoreValue.Text("session_schema_ranked_tool", "tool_name", value); }

    /// <summary>What its schema cost in tokens.</summary>
    public required long CostTokens { get; init; }

    /// <summary>Whether it was called.</summary>
    public required bool Invoked { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$toolName", SqliteType.Text).Value = ToolName;
        parameters.Add("$costTokens", SqliteType.Integer).Value = CostTokens;
        parameters.Add("$invoked", SqliteType.Integer).Value = Invoked;
    }
}

/// <summary>Stores the server of a ranked tool.</summary>
[StoreSql("INSERT INTO session_schema_ranked_tool_server (session_id, position, server_name) VALUES ($sessionId, $position, $serverName);")]
internal sealed record InsertSessionSchemaRankedToolServer : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_schema_ranked_tool_server", "session_id", value); }

    /// <summary>Rank of the tool.</summary>
    public required int Position { get; init; }

    /// <summary>Name of the server.</summary>
    public required string ServerName { get; init => field = StoreValue.Text("session_schema_ranked_tool_server", "server_name", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$serverName", SqliteType.Text).Value = ServerName;
    }
}

/// <summary>Stores the tokens of one server's tool schemas.</summary>
[StoreSql("INSERT INTO session_schema_server (session_id, server_name, tokens) VALUES ($sessionId, $serverName, $tokens);")]
internal sealed record InsertSessionSchemaServer : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_schema_server", "session_id", value); }

    /// <summary>Name of the server.</summary>
    public required string ServerName { get; init => field = StoreValue.Text("session_schema_server", "server_name", value); }

    /// <summary>The tokens.</summary>
    public required long Tokens { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$serverName", SqliteType.Text).Value = ServerName;
        parameters.Add("$tokens", SqliteType.Integer).Value = Tokens;
    }
}

/// <summary>Stores the tokens spent on tools a session never called.</summary>
[StoreSql("INSERT INTO session_schema_unused (session_id, token_residencies) VALUES ($sessionId, $tokenResidencies);")]
internal sealed record InsertSessionSchemaUnused : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_schema_unused", "session_id", value); }

    /// <summary>The tokens.</summary>
    public required long TokenResidencies { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$tokenResidencies", SqliteType.Integer).Value = TokenResidencies;
    }
}
