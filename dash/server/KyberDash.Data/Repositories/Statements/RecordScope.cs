using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Which records a statement reads: those of some sessions, one span, or one span of a session.</summary>
internal sealed record RecordScope
{
    /// <summary>
    /// Selects the span ids in scope. The two branches with a session start from an index, and the one with a
    /// span alone returns that span. A branch the scope does not use is empty, so one text serves every scope
    /// without scanning a table.
    /// </summary>
    internal const string SpanIds = """
        SELECT rsl.span_id FROM record_session_link rsl
        WHERE rsl.session_key IN (SELECT value FROM json_each($sessionKeys)) AND $spanId IS NULL
        UNION ALL
        SELECT $spanId WHERE $sessionKeys IS NULL
        UNION ALL
        SELECT rsl.span_id FROM record_session_link rsl
        WHERE rsl.span_id = $spanId AND rsl.session_key IN (SELECT value FROM json_each($sessionKeys))
        """;

    private readonly IReadOnlyCollection<string>? sessionKeys;
    private readonly string? spanId;

    private RecordScope(IReadOnlyCollection<string>? sessionKeys, string? spanId)
    {
        this.sessionKeys = sessionKeys is null ? null : StoreValue.Keys(sessionKeys);
        this.spanId = spanId is null ? null : StoreValue.Key(spanId);
    }

    /// <summary>Scopes a read to the records of some sessions.</summary>
    /// <param name="sessionKeys">Session keys; an empty list matches nothing.</param>
    /// <returns>The scope.</returns>
    internal static RecordScope Sessions(IReadOnlyCollection<string> sessionKeys)
    {
        ArgumentNullException.ThrowIfNull(sessionKeys);
        return new RecordScope(sessionKeys, spanId: null);
    }

    /// <summary>Scopes a read to one record.</summary>
    /// <param name="spanId">Span of the record.</param>
    /// <returns>The scope.</returns>
    internal static RecordScope Span(string spanId)
    {
        ArgumentNullException.ThrowIfNull(spanId);
        return new RecordScope(sessionKeys: null, spanId);
    }

    /// <summary>Scopes a read by the filters given.</summary>
    /// <param name="spanId">Span the record must have, or <see langword="null"/> for any.</param>
    /// <param name="sessionKey">Session the record must belong to, or <see langword="null"/> for any.</param>
    /// <returns>The scope, or <see langword="null"/> when neither filter is given and every record is read.</returns>
    internal static RecordScope? Of(string? spanId, string? sessionKey) =>
        spanId is null && sessionKey is null ? null : new RecordScope(sessionKey is null ? null : [sessionKey], spanId);

    /// <summary>Adds the parameters <see cref="SpanIds"/> names.</summary>
    /// <param name="parameters">Parameters of the command.</param>
    internal void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionKeys", SqliteType.Text).Value = sessionKeys is null ? DBNull.Value : StoreValue.JsonArray(sessionKeys);
        parameters.Add("$spanId", SqliteType.Text).Value = StoreValue.OrNull(spanId);
    }
}
