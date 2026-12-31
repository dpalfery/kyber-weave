using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>The SQL that decides which sessions are roots and which attach to a parent.</summary>
internal static class SessionTreeSql
{
    /// <summary>Opens the set of sessions the rule looks at, each with its parent link.</summary>
    internal const string Scope = """
        WITH RECURSIVE scope(session_id, parent_session_id) AS (
        SELECT sp.session_id, spp.parent_session_id FROM session_projection sp
        LEFT JOIN session_projection_parent spp ON spp.session_id = sp.session_id
        """;

    /// <summary>
    /// Closes <see cref="Scope"/> and drops, round by round, each session that is no longer the parent of a session
    /// that stood at the round before.
    /// </summary>
    /// <remarks>
    /// A session on a chain without a loop loses its last standing child within as many rounds as its longest chain
    /// of descendants, which cannot exceed the number of projections. The round after that count holds only the
    /// sessions on a loop. Links are followed over the whole scope, so a loop is found even when its members fall
    /// on different pages.
    /// </remarks>
    internal const string Rounds = """
        ), keep(session_id, round) AS (
        SELECT session_id, 0 FROM scope
        UNION ALL
        SELECT spp.parent_session_id, k.round + 1 FROM keep k
        JOIN session_projection_parent spp ON spp.session_id = k.session_id
        WHERE spp.parent_session_id IN (SELECT session_id FROM scope) AND k.round < (SELECT COUNT(*) FROM session_projection) + 1)
        """;

    /// <summary>The sessions still standing after the last round: exactly those whose parent chain loops back to them.</summary>
    internal const string Cyclic = "(SELECT session_id FROM keep WHERE round = (SELECT COUNT(*) FROM session_projection) + 1)";

    /// <summary>Whether the session in <c>sp</c> attaches to its parent: the parent is projected, and the session is on no cycle.</summary>
    internal const string Attaches = $"spp.parent_session_id IN (SELECT session_id FROM scope) AND sp.session_id NOT IN {Cyclic}";

    /// <summary>Makes <c>page_set</c> the root sessions of a harness whose label or id matches a pattern.</summary>
    internal const string Roots = $"""
        {Scope}
        WHERE $harnessId IS NULL OR EXISTS (SELECT 1 FROM session s WHERE s.session_id = sp.session_id AND s.harness_id = $harnessId)
        {Rounds},
        page_set AS (
        SELECT sc.session_id, sp.started_at_utc FROM scope sc
        JOIN session_projection sp ON sp.session_id = sc.session_id
        WHERE (sc.parent_session_id IS NULL OR sc.parent_session_id = ''
        OR NOT EXISTS (SELECT 1 FROM scope p WHERE p.session_id = sc.parent_session_id) OR sc.session_id IN {Cyclic})
        AND ($labelPattern IS NULL OR sp.label LIKE $labelPattern ESCAPE '\' OR sp.session_id LIKE $labelPattern ESCAPE '\'))
        """;

    /// <summary>Makes <c>page_set</c> the sessions that attach to one parent.</summary>
    internal const string Children = $"""
        {Scope}
        {Rounds},
        page_set AS (
        SELECT sp.session_id, sp.started_at_utc FROM session_projection_parent spp
        JOIN session_projection sp ON sp.session_id = spp.session_id
        WHERE spp.parent_session_id = $parentSessionId AND {Attaches})
        """;
}

/// <summary>Reads one page of root sessions, newest start first, with the number there are.</summary>
[StoreSql($"""
    {SessionTreeSql.Roots}
    SELECT (SELECT COUNT(*) FROM page_set) AS page_total, {SessionProjectionSql.HeaderColumns}
    FROM (SELECT session_id FROM page_set ORDER BY started_at_utc DESC, session_id ASC {PageWindow.Sql}) page
    JOIN session_projection sp ON sp.session_id = page.session_id
    {SessionProjectionSql.HeaderJoins}
    ORDER BY sp.started_at_utc DESC, sp.session_id ASC
    """)]
internal sealed record RootSessionPage : IStoreStatement
{
    /// <summary>Harness to read, or <see langword="null"/> for all.</summary>
    public required string? HarnessId { get; init => field = value is null ? null : StoreValue.Key(value); }

    /// <summary>Pattern the label or session id must match, with a backslash as its escape character, or <see langword="null"/> for any.</summary>
    public required string? LabelPattern { get; init => field = value is null ? null : StoreValue.Key(value); }

    /// <summary>Rows to read.</summary>
    public required PageWindow Page { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$harnessId", SqliteType.Text).Value = StoreValue.OrNull(HarnessId);
        parameters.Add("$labelPattern", SqliteType.Text).Value = StoreValue.OrNull(LabelPattern);
        Page.Bind(parameters);
    }
}

/// <summary>Counts the root sessions, for a page past the last one.</summary>
[StoreSql($"""
    {SessionTreeSql.Roots}
    SELECT COUNT(*) AS page_total FROM page_set
    """)]
internal sealed record CountRootSessions : IStoreStatement
{
    /// <summary>Harness to read, or <see langword="null"/> for all.</summary>
    public required string? HarnessId { get; init => field = value is null ? null : StoreValue.Key(value); }

    /// <summary>Pattern the label or session id must match, with a backslash as its escape character, or <see langword="null"/> for any.</summary>
    public required string? LabelPattern { get; init => field = value is null ? null : StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$harnessId", SqliteType.Text).Value = StoreValue.OrNull(HarnessId);
        parameters.Add("$labelPattern", SqliteType.Text).Value = StoreValue.OrNull(LabelPattern);
    }
}

/// <summary>Reads one page of the sessions attached to a parent, oldest start first, with the number there are.</summary>
[StoreSql($"""
    {SessionTreeSql.Children}
    SELECT (SELECT COUNT(*) FROM page_set) AS page_total, {SessionProjectionSql.HeaderColumns}
    FROM (SELECT session_id FROM page_set ORDER BY started_at_utc ASC, session_id ASC {PageWindow.Sql}) page
    JOIN session_projection sp ON sp.session_id = page.session_id
    {SessionProjectionSql.HeaderJoins}
    ORDER BY sp.started_at_utc ASC, sp.session_id ASC
    """)]
internal sealed record ChildSessionPage : IStoreStatement
{
    /// <summary>Parent of the sessions.</summary>
    public required string ParentSessionId { get; init => field = StoreValue.Key(value); }

    /// <summary>Rows to read.</summary>
    public required PageWindow Page { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$parentSessionId", SqliteType.Text).Value = ParentSessionId;
        Page.Bind(parameters);
    }
}

/// <summary>Counts the sessions attached to a parent, for a page past the last one.</summary>
[StoreSql($"""
    {SessionTreeSql.Children}
    SELECT COUNT(*) AS page_total FROM page_set
    """)]
internal sealed record CountChildSessions : IStoreStatement
{
    /// <summary>Parent of the sessions.</summary>
    public required string ParentSessionId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$parentSessionId", SqliteType.Text).Value = ParentSessionId;
}

/// <summary>Reads the first sessions attached to each of some parents, with the number each parent has.</summary>
[StoreSql($"""
    {SessionTreeSql.Scope}
    {SessionTreeSql.Rounds},
    ranked AS (
    SELECT spp.parent_session_id, sp.session_id,
    row_number() OVER (PARTITION BY spp.parent_session_id ORDER BY sp.started_at_utc ASC, sp.session_id ASC) AS child_rank,
    COUNT(*) OVER (PARTITION BY spp.parent_session_id) AS child_total
    FROM session_projection_parent spp
    JOIN session_projection sp ON sp.session_id = spp.session_id
    WHERE spp.parent_session_id IN (SELECT value FROM json_each($parentSessionIds)) AND {SessionTreeSql.Attaches})
    SELECT r.parent_session_id, r.child_total, r.child_rank, r.session_id FROM ranked r
    JOIN session_projection p ON p.session_id = r.parent_session_id
    WHERE r.child_rank <= $perParent
    ORDER BY p.started_at_utc DESC, r.parent_session_id ASC, r.child_rank ASC
    """)]
internal sealed record ChildSessionPreview : IStoreStatement
{
    /// <summary>Parents to read.</summary>
    public required IReadOnlyCollection<string> ParentSessionIds { get; init => field = StoreValue.Keys(value); }

    /// <summary>The most sessions to read for one parent.</summary>
    public required int PerParent { get; init => field = StoreValue.Positive(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$parentSessionIds", SqliteType.Text).Value = StoreValue.JsonArray(ParentSessionIds);
        parameters.Add("$perParent", SqliteType.Integer).Value = PerParent;
    }
}
