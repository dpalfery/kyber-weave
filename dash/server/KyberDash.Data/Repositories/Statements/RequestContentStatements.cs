using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>The SQL the reads of captured model calls share.</summary>
internal static class ModelCallSql
{
    /// <summary>Selects Claude Code's captured model calls that started in a period and have token counts.</summary>
    internal const string Calls = """
        SELECT r.span_id, sl.session_key, rt.trace_id, r.started_at_utc, re.ended_at_utc, rd.duration_ms
        FROM record r
        JOIN source s ON s.source_id = r.source_id
        LEFT JOIN record_session_link sl ON sl.span_id = r.span_id
        LEFT JOIN record_trace rt ON rt.span_id = r.span_id
        LEFT JOIN record_end re ON re.span_id = r.span_id
        LEFT JOIN record_reported_duration rd ON rd.span_id = r.span_id
        WHERE r.harness_id = 'claude-code' AND r.op = 'llm.invoke' AND s.source_kind = 'otlp'
        AND r.started_at_utc >= $startedFrom AND r.started_at_utc <= $startedTo
        AND EXISTS (SELECT 1 FROM record_token_count t WHERE t.span_id = r.span_id)
        """;

    /// <summary>The order of the calls.</summary>
    internal const string Order = "ORDER BY r.started_at_utc ASC, r.span_id ASC";
}

/// <summary>Reads the captured model calls of a trace in a period.</summary>
[StoreSql($"""
    {ModelCallSql.Calls}
    AND rt.trace_id = $traceId
    {ModelCallSql.Order}
    """)]
internal sealed record ModelCallsOfTrace : IStoreStatement
{
    /// <summary>Trace to read.</summary>
    public required string TraceId { get; init => field = StoreValue.Key(value); }

    /// <summary>Earliest start.</summary>
    public required DateTimeOffset StartedFrom { get; init; }

    /// <summary>Latest start.</summary>
    public required DateTimeOffset StartedTo { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$traceId", SqliteType.Text).Value = TraceId;
        parameters.Add("$startedFrom", SqliteType.Text).Value = StoredTimestamp.Format(StartedFrom);
        parameters.Add("$startedTo", SqliteType.Text).Value = StoredTimestamp.Format(StartedTo);
    }
}

/// <summary>Reads the captured model calls of a session in a period.</summary>
[StoreSql($"""
    {ModelCallSql.Calls}
    AND sl.session_key = $sessionKey
    {ModelCallSql.Order}
    """)]
internal sealed record ModelCallsOfSession : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <summary>Earliest start.</summary>
    public required DateTimeOffset StartedFrom { get; init; }

    /// <summary>Latest start.</summary>
    public required DateTimeOffset StartedTo { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
        parameters.Add("$startedFrom", SqliteType.Text).Value = StoredTimestamp.Format(StartedFrom);
        parameters.Add("$startedTo", SqliteType.Text).Value = StoredTimestamp.Format(StartedTo);
    }
}

/// <summary>Reads the session of a record and the first position after the content a request body does not fill.</summary>
[StoreSql("""
    SELECT sl.session_key,
    (SELECT COALESCE(MAX(cp.position) + 1, 0) FROM content_part cp
    WHERE cp.span_id = r.span_id AND cp.bucket NOT IN (SELECT value FROM json_each($buckets))) AS next_position
    FROM record r LEFT JOIN record_session_link sl ON sl.span_id = r.span_id
    WHERE r.span_id = $spanId
    """)]
internal sealed record RequestContentTarget : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Key(value); }

    /// <summary>Buckets a captured request body fills.</summary>
    public required IReadOnlyCollection<string> Buckets { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$buckets", SqliteType.Text).Value = StoreValue.JsonArray(Buckets);
    }
}

/// <summary>Deletes the content parts of a record that a request body fills.</summary>
[StoreSql("DELETE FROM content_part WHERE span_id = $spanId AND bucket IN (SELECT value FROM json_each($buckets));")]
internal sealed record DeleteRequestContent : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record", "span_id", value); }

    /// <summary>Buckets a captured request body fills.</summary>
    public required IReadOnlyCollection<string> Buckets { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$buckets", SqliteType.Text).Value = StoreValue.JsonArray(Buckets);
    }
}

/// <summary>Deletes the tool definitions of a record.</summary>
[StoreSql("DELETE FROM tool_definition WHERE span_id = $spanId;")]
internal sealed record DeleteToolDefinitions : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record", "span_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
}
