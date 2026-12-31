using KyberDash.Data.Collector;
using KyberDash.Data.Repositories.TextSql;

namespace KyberDash.Data.Repositories;

/// <summary>What the turn order needs of a session's record: its span, harness, operation and start time.</summary>
internal readonly record struct SessionSpan(string SpanId, string HarnessId, RecordOp Op, DateTimeOffset StartedAt);

/// <summary>A session's spans in storage order, and the ones that are its turns in turn order.</summary>
internal sealed record SessionSpans(
    IReadOnlyList<SessionSpan> All,
    IReadOnlyList<(int Position, SessionSpan Record)> Turns)
{
    private const string Sql =
        "SELECT r.span_id, r.harness_id, r.op, r.started_at_utc " +
        "FROM record r " +
        "JOIN record_session_link rsl ON rsl.span_id = r.span_id " +
        "WHERE rsl.session_key = $sessionKey ORDER BY r.rowid ASC";

    private const string TurnSql =
        "SELECT st.position, st.span_id FROM session_turn st " +
        "WHERE st.session_id = $sessionKey AND EXISTS (" +
        "SELECT 1 FROM record_session_link rsl WHERE rsl.span_id = st.span_id AND rsl.session_key = $sessionKey) " +
        "ORDER BY st.position ASC LIMIT 1 OFFSET $turnIndex";

    /// <summary>
    /// Finds one turn of a session. A projected session answers from its stored turns; one not projected yet
    /// has to number all its model calls first.
    /// </summary>
    /// <param name="database">Database the read runs against.</param>
    /// <param name="projections">Reads the precomputed turns.</param>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <param name="turnIndex">Zero-based turn index.</param>
    /// <returns>The turn's position and span, or <see langword="null"/> when the session has no such turn.</returns>
    internal static (int Position, string SpanId)? TurnAt(
        IStoreDatabase database,
        ISessionProjectionReads projections,
        string sessionKey,
        int turnIndex)
    {
        if (turnIndex < 0)
        {
            return null;
        }

        Dictionary<string, object?> parameters = new(StringComparer.Ordinal)
        {
            ["$sessionKey"] = sessionKey,
            ["$turnIndex"] = turnIndex,
        };
        IReadOnlyList<(int Position, string SpanId)> stored = database.QueryRows(TurnSql, parameters, static reader => (
            reader.GetInt32(reader.GetOrdinal("position")),
            reader.GetString(reader.GetOrdinal("span_id"))));
        if (stored.Count > 0)
        {
            return stored[0];
        }

        IReadOnlyList<(int Position, SessionSpan Record)> turns = Read(database, projections, sessionKey).Turns;
        return turnIndex < turns.Count ? (turns[turnIndex].Position, turns[turnIndex].Record.SpanId) : null;
    }

    /// <summary>
    /// Reads which span is which turn without loading the session's records. The turns are the ones every
    /// whole-session figure numbers.
    /// </summary>
    /// <param name="database">Database the read runs against.</param>
    /// <param name="projections">Reads the precomputed turns.</param>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <returns>The session's spans; empty when it has none.</returns>
    internal static SessionSpans Read(IStoreDatabase database, ISessionProjectionReads projections, string sessionKey)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal) { ["$sessionKey"] = sessionKey };
        IReadOnlyList<SessionSpan> spans = database.QueryRows(Sql, parameters, static reader => new SessionSpan(
            reader.GetString(reader.GetOrdinal("span_id")),
            reader.GetString(reader.GetOrdinal("harness_id")),
            StoredVocabulary.ParseRecordOp(reader.GetString(reader.GetOrdinal("op"))),
            SqlText.ParseTimestampRequired(reader.GetString(reader.GetOrdinal("started_at_utc")), "record.started_at_utc")));
        return new SessionSpans(
            spans,
            SessionFigureMath.ResolveTurnEntries(projections.GetSessionTurns(sessionKey), spans, static span => span));
    }
}
