namespace KyberDash.Contracts.Repositories;

/// <summary>Finds and deletes the captured text of sessions the operator no longer wants to keep it for.</summary>
/// <remarks>
/// Text goes a whole session at a time, once the session has been idle long enough. A session's findings, outcome
/// and context figures are worked out from its text, so removing part of a session that still grows would change them.
/// </remarks>
public interface ITextRetentionStore
{
    /// <summary>Lists the sessions that still hold captured text and have no record since a moment.</summary>
    /// <param name="idleSince">Moment since which a listed session has no record.</param>
    /// <returns>Session keys (<c>record_session_link.session_key</c>).</returns>
    IReadOnlyList<string> SessionsWithTextIdleSince(DateTimeOffset idleSince);

    /// <summary>
    /// Deletes the captured text of a session, in one write: its content parts, tool inputs and tool results.
    /// Each content part keeps its size and token count (<c>content_part_withheld</c>), and each record is marked
    /// (<c>record_text_deletion</c>), so the projection keeps what it worked out from the text. The records, their
    /// reported tokens and costs stay, and the session is not marked for projection again.
    /// </summary>
    /// <param name="sessionKey">Session to change; one without text gets only the marks.</param>
    /// <param name="idleSince">Nothing is deleted when the session has a record since this moment.</param>
    /// <param name="writeMarker">Nothing is deleted when a record was written after this write marker.</param>
    /// <returns>How many texts were deleted.</returns>
    /// <remarks>Both conditions are checked inside the write, so a session that goes on meanwhile keeps its text.</remarks>
    int DeleteSessionText(string sessionKey, DateTimeOffset idleSince, long writeMarker);

    /// <summary>Lists the records that belong to no session, started before a moment and hold captured text.</summary>
    /// <param name="startedBefore">Moment the records started before.</param>
    /// <returns>Record ids (<c>record.span_id</c>).</returns>
    IReadOnlyList<string> RecordsWithTextOutsideSessions(DateTimeOffset startedBefore);

    /// <summary>
    /// Deletes the captured text of some records that belong to no session, in one write, as
    /// <see cref="DeleteSessionText"/> does for a session. The caller bounds the write by the number of records.
    /// </summary>
    /// <param name="recordIds">Records to change. One that joined a session or started later keeps its text.</param>
    /// <param name="startedBefore">Moment the records started before.</param>
    /// <param name="writeMarker">Nothing is deleted when a record was written after this write marker.</param>
    /// <returns>How many texts were deleted.</returns>
    int DeleteTextOutsideSessions(IReadOnlyList<string> recordIds, DateTimeOffset startedBefore, long writeMarker);

    /// <summary>
    /// Records, in one write, that no text from before a cutoff is left (<c>content_purge_mark</c>) and how many days
    /// of text were kept (<c>content_retention</c>).
    /// </summary>
    /// <param name="days">Nothing is recorded unless deletion is on and set to this many days.</param>
    /// <param name="cutoffUtc">The cutoff, as ISO-8601 UTC text.</param>
    /// <param name="writeMarker">Nothing is recorded when a record was written after this write marker.</param>
    /// <returns>Whether it was recorded.</returns>
    /// <remarks>
    /// Both conditions are checked inside the write, so what the caller found at that write marker still holds.
    /// </remarks>
    bool RecordTextDeleted(int days, string cutoffUtc, long writeMarker);
}
