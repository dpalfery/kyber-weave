using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Finds which of the sessions have a projection.</summary>
[StoreSql("SELECT session_id FROM session_projection WHERE session_id IN (SELECT value FROM json_each($sessionKeys))")]
internal sealed record ProjectedSessionIds : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads one row per projected request of the sessions, in request order.</summary>
[StoreSql("""
    SELECT session_id, request_span_id FROM session_request
    WHERE session_id IN (SELECT value FROM json_each($sessionKeys))
    ORDER BY session_id ASC, position ASC
    """)]
internal sealed record ProjectedSessionRequests : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads the projected turns of the sessions, in turn order.</summary>
[StoreSql("""
    SELECT session_id, position, span_id FROM session_turn
    WHERE session_id IN (SELECT value FROM json_each($sessionKeys))
    ORDER BY session_id ASC, position ASC
    """)]
internal sealed record ProjectedSessionTurns : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}
