using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>The SQL the reads of precomputed sessions share.</summary>
internal static class SessionProjectionSql
{
    /// <summary>The columns of a session's header, in the order <see cref="SessionProjectionReader"/> reads them.</summary>
    internal const string HeaderColumns = """
        sp.session_id, sp.label, sp.is_subagent, sp.span_count, sp.started_at_utc, sp.ended_at_utc,
        spp.parent_session_id, spa.agent_name, CASE WHEN spip.session_id IS NOT NULL THEN 1 ELSE 0 END AS included_in_parent,
        scu.reason AS context_unmeasurable_reason, ssu.reason AS schema_unmeasurable_reason
        """;

    /// <summary>The tables <see cref="HeaderColumns"/> reads, each with at most one row per session.</summary>
    internal const string HeaderJoins = """
        LEFT JOIN session_projection_parent spp ON spp.session_id = sp.session_id
        LEFT JOIN session_projection_agent spa ON spa.session_id = sp.session_id
        LEFT JOIN session_projection_included_in_parent spip ON spip.session_id = sp.session_id
        LEFT JOIN session_context_unmeasurable scu ON scu.session_id = sp.session_id
        LEFT JOIN session_schema_unmeasurable ssu ON ssu.session_id = sp.session_id
        """;

    /// <summary>Selects the headers of sessions.</summary>
    internal const string Headers = $"""
        SELECT {HeaderColumns}
        FROM session_projection sp
        {HeaderJoins}
        """;

    /// <summary>Selects the highest pressure of each session. 9e999 reads as infinity, so only finite pressures count.</summary>
    internal const string ContextPeaks = """
        SELECT sc.session_id, sc.context_limit_source,
        EXISTS (SELECT 1 FROM session_context_derived_count dc WHERE dc.session_id = sc.session_id) AS has_derived,
        (SELECT MAX(h.pressure) FROM session_context_turn_headroom h WHERE h.session_id = sc.session_id AND ABS(h.pressure) < 9e999) AS peak_pressure
        FROM session_context sc
        """;
}

/// <summary>Reads every session's header, newest start first and then in storage order.</summary>
[StoreSql($"""
    {SessionProjectionSql.Headers}
    ORDER BY sp.started_at_utc DESC, sp.rowid ASC
    """)]
internal sealed record AllSessionProjections : IStoreStatement;

/// <summary>Reads the headers of one harness's sessions, newest start first and then in storage order.</summary>
[StoreSql($"""
    {SessionProjectionSql.Headers}
    WHERE EXISTS (SELECT 1 FROM session s WHERE s.session_id = sp.session_id AND s.harness_id = $harnessId)
    ORDER BY sp.started_at_utc DESC, sp.rowid ASC
    """)]
internal sealed record SessionProjectionsOfHarness : IStoreStatement
{
    /// <summary>Harness to read.</summary>
    public required string HarnessId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
}

/// <summary>Reads every session's header, newest start first and then by session id.</summary>
[StoreSql($"""
    {SessionProjectionSql.Headers}
    ORDER BY sp.started_at_utc DESC, sp.session_id ASC
    """)]
internal sealed record AllSessionHeaders : IStoreStatement;

/// <summary>Reads the headers of some sessions, newest start first and then by session id.</summary>
[StoreSql($"""
    {SessionProjectionSql.Headers}
    WHERE sp.session_id IN (SELECT value FROM json_each($sessionKeys))
    ORDER BY sp.started_at_utc DESC, sp.session_id ASC
    """)]
internal sealed record SessionHeadersByKey : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Counts the precomputed sessions.</summary>
[StoreSql("SELECT COUNT(*) AS session_count FROM session_projection")]
internal sealed record CountSessionProjections : IStoreStatement;

/// <summary>Reads the highest context pressure of every session.</summary>
[StoreSql(SessionProjectionSql.ContextPeaks)]
internal sealed record AllContextPeaks : IStoreStatement;

/// <summary>Reads the highest context pressure of some sessions.</summary>
[StoreSql($"""
    {SessionProjectionSql.ContextPeaks}
    WHERE sc.session_id IN (SELECT value FROM json_each($sessionKeys))
    """)]
internal sealed record ContextPeaksOfSessions : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}
