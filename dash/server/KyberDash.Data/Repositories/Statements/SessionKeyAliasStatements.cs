using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Reads every other name of a session, in storage order.</summary>
[StoreSql("""
    SELECT alias_key, session_id FROM session_key_alias
    ORDER BY rowid ASC;
    """)]
internal sealed record AllSessionKeyAliases : IStoreStatement;

/// <summary>Reads the other names of one session, in storage order.</summary>
[StoreSql("""
    SELECT alias_key, session_id FROM session_key_alias
    WHERE session_id = $sessionId
    ORDER BY rowid ASC;
    """)]
internal sealed record SessionKeyAliasesOfSession : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}

/// <summary>Deletes every other name of a session.</summary>
[StoreSql("DELETE FROM session_key_alias;")]
internal sealed record ClearSessionKeyAliases : IStoreStatement;

/// <summary>Stores another name of a session.</summary>
[StoreSql("INSERT INTO session_key_alias (alias_key, session_id) VALUES ($aliasKey, $sessionId);")]
internal sealed record InsertSessionKeyAlias : IStoreStatement
{
    /// <summary>The other name.</summary>
    public required string AliasKey { get; init => field = StoreValue.NonEmptyText("session_key_alias", "alias_key", value); }

    /// <summary>Session it names.</summary>
    public required string SessionId { get; init => field = StoreValue.NonEmptyText("session_key_alias", "session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$aliasKey", SqliteType.Text).Value = AliasKey;
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
    }
}
