using KyberDash.Data.Collector.Sources;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Harnesses.Devin;

/// <summary>Lists the sessions that have messages, with their message counts.</summary>
[HarnessSql("""
    SELECT s.id AS id, s.last_activity_at AS last_activity_at, COUNT(m.row_id) AS node_count
    FROM sessions s JOIN message_nodes m ON m.session_id = s.id
    GROUP BY s.id, s.last_activity_at ORDER BY s.id
    """)]
internal sealed record DevinConversations : IHarnessQuery
{
    /// <inheritdoc />
    public string Name => "devin.conversations";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
    }
}

/// <summary>Reads one session.</summary>
[HarnessSql("""
    SELECT id, model, title, working_directory, created_at, last_activity_at, metadata FROM sessions WHERE id = $sessionId
    """)]
internal sealed record DevinSession : IHarnessQuery
{
    /// <summary>Session to read.</summary>
    public required string SessionId { get; init; }

    /// <inheritdoc />
    public string Name => "devin.session";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}

/// <summary>Reads a session's messages in the order they were stored.</summary>
[HarnessSql("""
    SELECT node_id, parent_node_id, created_at, chat_message FROM message_nodes WHERE session_id = $sessionId ORDER BY row_id
    """)]
internal sealed record DevinMessageNodes : IHarnessQuery
{
    /// <summary>Session to read.</summary>
    public required string SessionId { get; init; }

    /// <inheritdoc />
    public string Name => "devin.message_nodes";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}
