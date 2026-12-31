using KyberDash.Data.Collector;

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

    /// <summary>
    /// Reads which span is which turn without loading the session's records, so a view of one turn pays for one
    /// record. The turns are the ones every whole-session figure numbers.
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
