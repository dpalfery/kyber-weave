using KyberDash.Data.Collector.Sources;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Harnesses.Kilo;

/// <summary>SQL that several Kilo queries share.</summary>
internal static class KiloSql
{
    /// <summary>Defines <c>session_tree</c>: the session <c>$sessionId</c> and its descendants that are not archived.</summary>
    internal const string SessionTree = """
        WITH RECURSIVE session_tree(id) AS (
        SELECT id FROM session WHERE id = $sessionId
        UNION
        SELECT child.id FROM session child JOIN session_tree parent ON child.parent_id = parent.id
        WHERE child.time_archived IS NULL)
        """;
}

/// <summary>Lists the root sessions that are not archived.</summary>
[HarnessSql("""
    SELECT id, title FROM session WHERE parent_id IS NULL AND time_archived IS NULL ORDER BY id
    """)]
internal sealed record KiloRootSessions : IHarnessQuery
{
    /// <inheritdoc />
    public string Name => "kilo-roots";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
    }
}

/// <summary>Reads the latest update and the message count of a session tree.</summary>
[HarnessSql($"""
    {KiloSql.SessionTree}
    SELECT MAX(m.time_updated) AS max_updated, COUNT(m.id) AS message_count
    FROM message m WHERE m.session_id IN (SELECT id FROM session_tree)
    """)]
internal sealed record KiloTreeRevision : IHarnessQuery
{
    /// <summary>Root session of the tree.</summary>
    public required string SessionId { get; init; }

    /// <inheritdoc />
    public string Name => "kilo-revision";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}

/// <summary>Reads one session.</summary>
[HarnessSql("""
    SELECT id, title FROM session WHERE id = $sessionId
    """)]
internal sealed record KiloSession : IHarnessQuery
{
    /// <summary>Session to read.</summary>
    public required string SessionId { get; init; }

    /// <inheritdoc />
    public string Name => "kilo-root";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}

/// <summary>Reads the messages of a session tree, the oldest first.</summary>
[HarnessSql($"""
    {KiloSql.SessionTree}
    SELECT m.id, m.session_id, m.time_created, m.data
    FROM message m WHERE m.session_id IN (SELECT id FROM session_tree)
    ORDER BY m.time_created, m.id
    """)]
internal sealed record KiloTreeMessages : IHarnessQuery
{
    /// <summary>Root session of the tree.</summary>
    public required string SessionId { get; init; }

    /// <inheritdoc />
    public string Name => "kilo-messages";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}

/// <summary>Reads the message parts of a session tree, by message.</summary>
[HarnessSql($"""
    {KiloSql.SessionTree}
    SELECT p.id, p.message_id, p.session_id, p.time_created, p.data
    FROM part p WHERE p.session_id IN (SELECT id FROM session_tree)
    ORDER BY p.message_id, p.id
    """)]
internal sealed record KiloTreeParts : IHarnessQuery
{
    /// <summary>Root session of the tree.</summary>
    public required string SessionId { get; init; }

    /// <inheritdoc />
    public string Name => "kilo-parts";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}
