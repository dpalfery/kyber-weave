using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Lists the sessions that hold captured text and have no record since a moment, by key.</summary>
/// <remarks>
/// Reads only the keys of the text tables, which their primary key indexes hold, never the text. The old records
/// with text are found first, so a pass with nothing to delete looks at no other session.
/// </remarks>
[StoreSql("""
    WITH candidate AS MATERIALIZED (
    SELECT DISTINCT rsl.session_key FROM record r JOIN record_session_link rsl ON rsl.span_id = r.span_id
    WHERE r.started_at_utc < $idleSince AND r.span_id IN (
    SELECT span_id FROM content_part_text
    UNION SELECT span_id FROM tool_call_input_text
    UNION SELECT span_id FROM tool_call_result_text))
    SELECT c.session_key FROM candidate c
    WHERE NOT EXISTS (
    SELECT 1 FROM record_session_link later JOIN record lr ON lr.span_id = later.span_id
    WHERE later.session_key = c.session_key AND lr.started_at_utc >= $idleSince)
    ORDER BY c.session_key ASC;
    """)]
internal sealed record SessionsWithTextIdleSince : IStoreStatement
{
    /// <summary>Moment since which a listed session has no record.</summary>
    public required DateTimeOffset IdleSince { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$idleSince", SqliteType.Text).Value = StoredTimestamp.Format(IdleSince);
}

/// <summary>Lists the records of a session.</summary>
[StoreSql("SELECT span_id FROM record_session_link WHERE session_key = $sessionKey ORDER BY span_id ASC;")]
internal sealed record RecordIdsOfSession : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
}

/// <summary>Lists the records that belong to no session, started before a moment and hold captured text.</summary>
[StoreSql("""
    SELECT r.span_id FROM record r
    WHERE r.started_at_utc < $startedBefore
    AND NOT EXISTS (SELECT 1 FROM record_session_link rsl WHERE rsl.span_id = r.span_id)
    AND r.span_id IN (
    SELECT span_id FROM content_part_text
    UNION SELECT span_id FROM tool_call_input_text
    UNION SELECT span_id FROM tool_call_result_text)
    ORDER BY r.span_id ASC;
    """)]
internal sealed record RecordsWithTextOutsideSessions : IStoreStatement
{
    /// <summary>Moment the records started before.</summary>
    public required DateTimeOffset StartedBefore { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$startedBefore", SqliteType.Text).Value = StoredTimestamp.Format(StartedBefore);
}

/// <summary>
/// Marks every record of a session as having had its text deleted, unless the session went on. The statements that
/// delete run after this one and touch marked records only, so they do nothing when it marks nothing.
/// </summary>
/// <remarks>
/// A mark goes with its record when an import replaces the record. It keeps how many records the session had, so a
/// session that lost a record later is told apart from one that did not change.
/// </remarks>
[StoreSql($"""
    INSERT INTO record_text_deletion (span_id, session_records)
    SELECT rsl.span_id, (SELECT COUNT(*) FROM record_session_link WHERE session_key = $sessionKey)
    FROM record_session_link rsl
    WHERE rsl.session_key = $sessionKey
    AND {AdvanceWriteMarker.Stored} = $writeMarker
    AND NOT EXISTS (
    SELECT 1 FROM record_session_link later JOIN record lr ON lr.span_id = later.span_id
    WHERE later.session_key = $sessionKey AND lr.started_at_utc >= $idleSince)
    ON CONFLICT (span_id) DO UPDATE SET session_records = excluded.session_records;
    """)]
internal sealed record MarkSessionTextDeleted : IStoreStatement
{
    /// <summary>Session to mark.</summary>
    public required string SessionKey { get; init => field = StoreValue.Text("record_session_link", "session_key", value); }

    /// <summary>Moment since which the session must have no record.</summary>
    public required DateTimeOffset IdleSince { get; init; }

    /// <summary>Write marker that must still be the stored one.</summary>
    public required long WriteMarker { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
        parameters.Add("$idleSince", SqliteType.Text).Value = StoredTimestamp.Format(IdleSince);
        parameters.Add("$writeMarker", SqliteType.Integer).Value = WriteMarker;
    }
}

/// <summary>
/// Marks the records of a list that belong to no session and started before a moment as having had their text
/// deleted, unless a record was written meanwhile.
/// </summary>
[StoreSql($"""
    INSERT OR IGNORE INTO record_text_deletion (span_id, session_records)
    SELECT r.span_id, 1 FROM record r
    WHERE r.span_id IN (SELECT value FROM json_each($spanIds))
    AND r.started_at_utc < $startedBefore
    AND NOT EXISTS (SELECT 1 FROM record_session_link rsl WHERE rsl.span_id = r.span_id)
    AND {AdvanceWriteMarker.Stored} = $writeMarker;
    """)]
internal sealed record MarkTextOutsideSessionsDeleted : IStoreStatement
{
    /// <summary>Records to mark.</summary>
    public required IReadOnlyCollection<string> SpanIds { get; init => field = StoreValue.Keys(value); }

    /// <summary>Moment the records must have started before.</summary>
    public required DateTimeOffset StartedBefore { get; init; }

    /// <summary>Write marker that must still be the stored one.</summary>
    public required long WriteMarker { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanIds", SqliteType.Text).Value = StoreValue.JsonArray(SpanIds);
        parameters.Add("$startedBefore", SqliteType.Text).Value = StoredTimestamp.Format(StartedBefore);
        parameters.Add("$writeMarker", SqliteType.Integer).Value = WriteMarker;
    }
}

/// <summary>Reads the text of the content parts of some records, with what is needed to measure it.</summary>
[StoreSql("""
    SELECT cpt.span_id, cpt.position, cpt.part_text, rm.model_id, cptr.original_utf8_bytes
    FROM content_part_text cpt
    LEFT JOIN record_model rm ON rm.span_id = cpt.span_id
    LEFT JOIN content_part_truncation cptr ON cptr.span_id = cpt.span_id AND cptr.position = cpt.position
    WHERE cpt.span_id IN (SELECT value FROM json_each($spanIds))
    ORDER BY cpt.span_id ASC, cpt.position ASC;
    """)]
internal sealed record ContentPartTextsOfRecords : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required IReadOnlyCollection<string> SpanIds { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$spanIds", SqliteType.Text).Value = StoreValue.JsonArray(SpanIds);
}

/// <summary>Counts the texts some records hold: content parts, tool inputs and tool results.</summary>
[StoreSql("""
    SELECT (SELECT COUNT(*) FROM content_part_text WHERE span_id IN (SELECT value FROM json_each($spanIds)))
    + (SELECT COUNT(*) FROM tool_call_input_text WHERE span_id IN (SELECT value FROM json_each($spanIds)))
    + (SELECT COUNT(*) FROM tool_call_result_text WHERE span_id IN (SELECT value FROM json_each($spanIds))) AS texts;
    """)]
internal sealed record CountTextsOfRecords : IStoreStatement
{
    /// <summary>Records to count.</summary>
    public required IReadOnlyCollection<string> SpanIds { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$spanIds", SqliteType.Text).Value = StoreValue.JsonArray(SpanIds);
}

/// <summary>
/// Stores the size of a content part whose text is about to be deleted. Stores nothing when the record is not
/// marked, because its text then stays.
/// </summary>
[StoreSql("""
    INSERT INTO content_part_withheld (span_id, position, utf8_bytes, characters, measured_tokens)
    SELECT span_id, position, $utf8Bytes, $characters, $measuredTokens
    FROM content_part_text WHERE span_id = $spanId AND position = $position
    AND span_id IN (SELECT span_id FROM record_text_deletion);
    """)]
internal sealed record KeepContentPartSize : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("content_part_withheld", "span_id", value); }

    /// <summary>Position of the part on the record.</summary>
    public required int Position { get; init; }

    /// <summary>Size in bytes.</summary>
    public required long Utf8Bytes { get; init; }

    /// <summary>Size in characters.</summary>
    public required long Characters { get; init; }

    /// <summary>Size in tokens.</summary>
    public required long MeasuredTokens { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$utf8Bytes", SqliteType.Integer).Value = Utf8Bytes;
        parameters.Add("$characters", SqliteType.Integer).Value = Characters;
        parameters.Add("$measuredTokens", SqliteType.Integer).Value = MeasuredTokens;
    }
}

/// <summary>Stores the tokenizer that measured a content part whose text is about to be deleted.</summary>
[StoreSql("""
    INSERT INTO content_part_withheld_tokenizer (span_id, position, tokenizer, is_model_own)
    SELECT span_id, position, $tokenizer, $isModelOwn
    FROM content_part_text WHERE span_id = $spanId AND position = $position
    AND span_id IN (SELECT span_id FROM record_text_deletion);
    """)]
internal sealed record KeepContentPartTokenizer : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("content_part_withheld_tokenizer", "span_id", value); }

    /// <summary>Position of the part on the record.</summary>
    public required int Position { get; init; }

    /// <summary>Name of the tokenizer.</summary>
    public required string Tokenizer { get; init => field = StoreValue.NonEmptyText("content_part_withheld_tokenizer", "tokenizer", value); }

    /// <summary>Whether it is the model's own tokenizer.</summary>
    public required bool IsModelOwn { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$tokenizer", SqliteType.Text).Value = Tokenizer;
        parameters.Add("$isModelOwn", SqliteType.Integer).Value = IsModelOwn;
    }
}

/// <summary>Deletes the text of one content part. The part itself stays.</summary>
[StoreSql("DELETE FROM content_part_text WHERE span_id = $spanId AND position = $position AND span_id IN (SELECT span_id FROM record_text_deletion);")]
internal sealed record DeleteContentPartText : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("content_part_text", "span_id", value); }

    /// <summary>Position of the part on the record.</summary>
    public required int Position { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
    }
}

/// <summary>Deletes the text of the tool inputs of some records. Their sizes and fingerprints stay.</summary>
[StoreSql("DELETE FROM tool_call_input_text WHERE span_id IN (SELECT value FROM json_each($spanIds)) AND span_id IN (SELECT span_id FROM record_text_deletion);")]
internal sealed record DeleteToolInputTexts : IStoreStatement
{
    /// <summary>Records to change.</summary>
    public required IReadOnlyCollection<string> SpanIds { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$spanIds", SqliteType.Text).Value = StoreValue.JsonArray(SpanIds);
}

/// <summary>Deletes the text of the tool results of some records. Their sizes stay.</summary>
[StoreSql("DELETE FROM tool_call_result_text WHERE span_id IN (SELECT value FROM json_each($spanIds)) AND span_id IN (SELECT span_id FROM record_text_deletion);")]
internal sealed record DeleteToolResultTexts : IStoreStatement
{
    /// <summary>Records to change.</summary>
    public required IReadOnlyCollection<string> SpanIds { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$spanIds", SqliteType.Text).Value = StoreValue.JsonArray(SpanIds);
}

/// <summary>Saves up to when text was deleted, unless a record was written or the operator changed the setting meanwhile.</summary>
[StoreSql($"""
    INSERT OR REPLACE INTO content_purge_mark (singleton_id, purged_through_utc)
    SELECT 1, $cutoffUtc WHERE {StillHolds};
    """)]
internal sealed record RecordTextDeletedThrough : IStoreStatement
{
    /// <summary>Whether deletion is still on for these days and no record was written after the marker.</summary>
    internal const string StillHolds =
        $"{AdvanceWriteMarker.Stored} = $writeMarker AND EXISTS (SELECT 1 FROM operator_setting_text_retention WHERE singleton_id = 1 AND enabled = 1 AND days = $days)";

    /// <summary>The cutoff, as stored text.</summary>
    public required string CutoffUtc { get; init => field = StoreValue.NonEmptyText("content_purge_mark", "purged_through_utc", value); }

    /// <summary>Days of text that deletion must still be set to keep.</summary>
    public required int Days { get; init => field = StoreValue.PositiveInteger("content_retention", "retention_days", value); }

    /// <summary>Write marker that must still be the stored one.</summary>
    public required long WriteMarker { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$cutoffUtc", SqliteType.Text).Value = CutoffUtc;
        parameters.Add("$days", SqliteType.Integer).Value = Days;
        parameters.Add("$writeMarker", SqliteType.Integer).Value = WriteMarker;
    }
}

/// <summary>Saves how many days of text the deletion kept, under the conditions of <see cref="RecordTextDeletedThrough"/>.</summary>
[StoreSql($"""
    INSERT OR REPLACE INTO content_retention (singleton_id, retention_days)
    SELECT 1, $days WHERE {RecordTextDeletedThrough.StillHolds};
    """)]
internal sealed record RecordTextDeletionDays : IStoreStatement
{
    /// <summary>Days of text that were kept, and that deletion must still be set to keep.</summary>
    public required int Days { get; init => field = StoreValue.PositiveInteger("content_retention", "retention_days", value); }

    /// <summary>Write marker that must still be the stored one.</summary>
    public required long WriteMarker { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$days", SqliteType.Integer).Value = Days;
        parameters.Add("$writeMarker", SqliteType.Integer).Value = WriteMarker;
    }
}

/// <summary>Removes the mark of a record that gets text again. A marked record never holds text.</summary>
[StoreSql("DELETE FROM record_text_deletion WHERE span_id = $spanId;")]
internal sealed record UnmarkTextDeleted : IStoreStatement
{
    /// <summary>Record to unmark.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_text_deletion", "span_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
}

/// <summary>
/// Raises the record count kept in the marks of a file's records. It then never equals the session's record count,
/// so the projection rebuilds the session although its text is deleted.
/// </summary>
[StoreSql("""
    UPDATE record_text_deletion SET session_records = session_records + 1 WHERE span_id IN (
    SELECT r.span_id FROM record r JOIN source s ON s.source_id = r.source_id
    WHERE s.harness_id = $harnessId AND s.source_kind = 'file' AND s.locator = $locator);
    """)]
internal sealed record RebuildTextDeletedSessionsOfFile : IStoreStatement
{
    /// <summary>Harness the file belongs to.</summary>
    public required string HarnessId { get; init => field = StoreValue.Text("source", "harness_id", value); }

    /// <summary>Path of the file.</summary>
    public required string Locator { get; init => field = StoreValue.Text("source", "locator", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$locator", SqliteType.Text).Value = Locator;
    }
}
