using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>The SQL the session statements share.</summary>
internal static class SessionSql
{
    /// <summary>Selects sessions with their workspace and title.</summary>
    internal const string Sessions = """
        SELECT s.session_id, s.harness_id, s.native_session_id,
        sw.working_directory, sr.repo_name, sb.branch_name, st.title
        FROM session s
        LEFT JOIN session_workspace sw ON sw.session_id = s.session_id
        LEFT JOIN session_repository sr ON sr.session_id = s.session_id
        LEFT JOIN session_branch sb ON sb.session_id = s.session_id
        LEFT JOIN session_title st ON st.session_id = s.session_id
        """;

    /// <summary>Selects the model usage snapshots of sessions.</summary>
    internal const string ModelUsage =
        "SELECT u.session_id, u.snapshot_position, u.model_id, u.token_class, u.token_count FROM session_model_usage u";

    /// <summary>The order model usage is read in.</summary>
    internal const string ModelUsageOrder =
        "ORDER BY u.session_id ASC, u.snapshot_position ASC, u.model_id ASC, u.token_class ASC";
}

/// <summary>Reads the sessions with these keys, in storage order.</summary>
[StoreSql($"""
    {SessionSql.Sessions}
    WHERE s.session_id IN (SELECT value FROM json_each($sessionKeys))
    ORDER BY s.rowid ASC
    """)]
internal sealed record SessionsByKey : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads the sessions of one harness, in storage order.</summary>
[StoreSql($"""
    {SessionSql.Sessions}
    WHERE s.harness_id = $harnessId
    ORDER BY s.rowid ASC
    """)]
internal sealed record SessionsOfHarness : IStoreStatement
{
    /// <summary>Harness to read.</summary>
    public required string HarnessId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
}

/// <summary>Reads every session, in storage order.</summary>
[StoreSql($"""
    {SessionSql.Sessions}
    ORDER BY s.rowid ASC
    """)]
internal sealed record AllSessions : IStoreStatement;

/// <summary>Reads the model usage of the sessions with these keys.</summary>
[StoreSql($"""
    {SessionSql.ModelUsage}
    WHERE u.session_id IN (SELECT value FROM json_each($sessionKeys))
    {SessionSql.ModelUsageOrder}
    """)]
internal sealed record ModelUsageBySession : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads the model usage of the sessions of one harness.</summary>
[StoreSql($"""
    {SessionSql.ModelUsage}
    WHERE EXISTS (SELECT 1 FROM session s WHERE s.session_id = u.session_id AND s.harness_id = $harnessId)
    {SessionSql.ModelUsageOrder}
    """)]
internal sealed record ModelUsageOfHarness : IStoreStatement
{
    /// <summary>Harness to read.</summary>
    public required string HarnessId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
}

/// <summary>Reads the model usage of every session.</summary>
[StoreSql($"""
    {SessionSql.ModelUsage}
    {SessionSql.ModelUsageOrder}
    """)]
internal sealed record AllModelUsage : IStoreStatement;

/// <summary>Reads the ingest problems attached to the sessions, or to one of their spans.</summary>
[StoreSql("""
    SELECT att.session_key, ip.severity, ip.code, ip.message,
    ipl.location, ips.span_id AS problem_span_id, ipst.stack
    FROM ingest_problem ip
    LEFT JOIN ingest_problem_location ipl ON ipl.problem_id = ip.problem_id
    LEFT JOIN ingest_problem_span ips ON ips.problem_id = ip.problem_id
    LEFT JOIN ingest_problem_stack ipst ON ipst.problem_id = ip.problem_id
    JOIN (
    SELECT session_id AS session_key, problem_id FROM ingest_problem_session
    WHERE session_id IN (SELECT value FROM json_each($sessionKeys))
    UNION
    SELECT rsl.session_key AS session_key, psp.problem_id FROM ingest_problem_span psp
    JOIN record_session_link rsl ON rsl.span_id = psp.span_id
    WHERE rsl.session_key IN (SELECT value FROM json_each($sessionKeys))) att ON att.problem_id = ip.problem_id
    ORDER BY att.session_key ASC, ip.problem_id ASC
    """)]
internal sealed record SessionProblemRows : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads the record columns the timeline of a session uses.</summary>
[StoreSql("""
    SELECT r.span_id, r.harness_id, r.op, r.kind, r.name, r.started_at_utc, r.status,
    rsl.session_key, rp.parent_span_id, rm.model_id, rrd.duration_ms, rrc.amount, rrc.currency,
    rdcw.declared_context_window, rrcw.context_window, rrcw.window_source, rrid.response_id, rqid.request_id,
    src.source_kind, src.harness_id AS source_harness_id, src.locator
    FROM record r
    JOIN source src ON src.source_id = r.source_id
    LEFT JOIN record_response_id rrid ON rrid.span_id = r.span_id
    LEFT JOIN record_request_id rqid ON rqid.span_id = r.span_id
    LEFT JOIN record_session_link rsl ON rsl.span_id = r.span_id
    LEFT JOIN record_parent rp ON rp.span_id = r.span_id
    LEFT JOIN record_model rm ON rm.span_id = r.span_id
    LEFT JOIN record_reported_duration rrd ON rrd.span_id = r.span_id
    LEFT JOIN record_reported_cost rrc ON rrc.span_id = r.span_id
    LEFT JOIN record_declared_context_window rdcw ON rdcw.span_id = r.span_id
    LEFT JOIN record_reported_context_window rrcw ON rrcw.span_id = r.span_id
    WHERE rsl.session_key = $sessionKey ORDER BY r.rowid ASC
    """)]
internal sealed record SessionTimelineRows : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
}
