using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Reads the spans of a session, in storage order.</summary>
[StoreSql("""
    SELECT r.span_id, r.harness_id, r.op, r.started_at_utc
    FROM record r
    JOIN record_session_link rsl ON rsl.span_id = r.span_id
    WHERE rsl.session_key = $sessionKey ORDER BY r.rowid ASC
    """)]
internal sealed record SessionSpanRows : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
}

/// <summary>Reads one projected turn of a session.</summary>
[StoreSql("""
    SELECT st.position, st.span_id FROM session_turn st
    WHERE st.session_id = $sessionKey AND EXISTS (
    SELECT 1 FROM record_session_link rsl WHERE rsl.span_id = st.span_id AND rsl.session_key = $sessionKey)
    ORDER BY st.position ASC LIMIT 1 OFFSET $turnIndex
    """)]
internal sealed record SessionTurnAt : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <summary>Zero-based turn index.</summary>
    public required int TurnIndex { get; init => field = StoreValue.NotNegative(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
        parameters.Add("$turnIndex", SqliteType.Integer).Value = TurnIndex;
    }
}
