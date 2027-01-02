using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Forgets which sessions are stale, which marks every session stale.</summary>
[StoreSql("DELETE FROM projection_dirty_session;")]
internal sealed record ClearDirtySessions : IStoreStatement;

/// <summary>Forgets the stale sessions of a range this write does not continue.</summary>
[StoreSql($"DELETE FROM projection_dirty_session WHERE NOT {AdvanceDirtyRange.IsContinued};")]
internal sealed record ClearEndedDirtySessions : IStoreStatement;

/// <summary>Forgets the stale sessions of a range this write does not continue, when the replaced source owns any record.</summary>
[StoreSql($"""
    DELETE FROM projection_dirty_session
    WHERE NOT {AdvanceDirtyRange.IsContinued}
      AND EXISTS (SELECT 1 FROM record WHERE source_id = $sourceId);
    """)]
internal sealed record ClearEndedDirtySessionsIfSourceHasRecords : IStoreStatement
{
    /// <summary>Source being replaced.</summary>
    public required string SourceId { get; init => field = StoreValue.Text("source", "source_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sourceId", SqliteType.Text).Value = SourceId;
}

/// <summary>Marks every session owned by a source stale before the source is replaced, unless the range already covers every session.</summary>
[StoreSql($"""
    INSERT OR IGNORE INTO projection_dirty_session (session_id)
    SELECT DISTINCT rsl.session_key
    FROM record r
    JOIN record_session_link rsl ON rsl.span_id = r.span_id
    WHERE r.source_id = $sourceId
      AND (NOT {AdvanceDirtyRange.IsContinued} OR EXISTS (SELECT 1 FROM projection_dirty_session));
    """)]
internal sealed record MarkSourceSessionsDirty : IStoreStatement
{
    /// <summary>Source whose existing sessions become stale.</summary>
    public required string SourceId { get; init => field = StoreValue.Text("source", "source_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sourceId", SqliteType.Text).Value = SourceId;
}

/// <summary>Marks the range wildcard when the source being replaced owns a record with no session link.</summary>
[StoreSql("""
    DELETE FROM projection_dirty_session
    WHERE EXISTS (
        SELECT 1 FROM record r
        WHERE r.source_id = $sourceId
          AND NOT EXISTS (SELECT 1 FROM record_session_link rsl WHERE rsl.span_id = r.span_id)
    );
    """)]
internal sealed record ClearDirtySessionsIfSourceUnlinked : IStoreStatement
{
    /// <summary>Source whose records are checked for missing session links.</summary>
    public required string SourceId { get; init => field = StoreValue.Text("source", "source_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sourceId", SqliteType.Text).Value = SourceId;
}

/// <summary>Marks one session stale, unless the range already covers every session.</summary>
[StoreSql($"""
    INSERT OR IGNORE INTO projection_dirty_session (session_id)
    SELECT $sessionId WHERE NOT {AdvanceDirtyRange.IsContinued} OR EXISTS (SELECT 1 FROM projection_dirty_session);
    """)]
internal sealed record MarkSessionDirty : IStoreStatement
{
    /// <summary>Session the write changed.</summary>
    public required string SessionId { get; init => field = StoreValue.NonEmptyText("projection_dirty_session", "session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}

/// <summary>Marks the session a span belongs to stale, unless the range already covers every session.</summary>
[StoreSql("""
    INSERT OR IGNORE INTO projection_dirty_session (session_id)
    SELECT rsl.session_key FROM record_session_link rsl
    WHERE rsl.span_id = $spanId AND EXISTS (SELECT 1 FROM projection_dirty_session);
    """)]
internal sealed record MarkPreviousOwnerDirty : IStoreStatement
{
    /// <summary>Span the write replaces.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record", "span_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
}

/// <summary>Extends the stale range by one write, or starts a new range when it does not end at the stored marker.</summary>
[StoreSql($"""
    INSERT OR REPLACE INTO projection_dirty_range (singleton_id, from_seq, to_seq)
    SELECT 1,
    CASE WHEN {IsContinued} THEN (SELECT from_seq FROM projection_dirty_range WHERE singleton_id = 1) ELSE {AdvanceWriteMarker.Stored} END,
    {AdvanceWriteMarker.Stored} + 1;
    """)]
internal sealed record AdvanceDirtyRange : IStoreStatement
{
    /// <summary>Whether the stored range ends at the stored marker, so this write continues it.</summary>
    internal const string IsContinued =
        $"EXISTS (SELECT 1 FROM projection_dirty_range WHERE singleton_id = 1 AND to_seq = {AdvanceWriteMarker.Stored})";
}

/// <summary>Extends or restarts the stale range when the replaced source owns any record.</summary>
[StoreSql($"""
    INSERT OR REPLACE INTO projection_dirty_range (singleton_id, from_seq, to_seq)
    SELECT 1,
    CASE WHEN {AdvanceDirtyRange.IsContinued} THEN (SELECT from_seq FROM projection_dirty_range WHERE singleton_id = 1) ELSE {AdvanceWriteMarker.Stored} END,
    {AdvanceWriteMarker.Stored} + 1
    WHERE EXISTS (SELECT 1 FROM record WHERE source_id = $sourceId);
    """)]
internal sealed record AdvanceDirtyRangeIfSourceHasRecords : IStoreStatement
{
    /// <summary>Source being replaced.</summary>
    public required string SourceId { get; init => field = StoreValue.Text("source", "source_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sourceId", SqliteType.Text).Value = SourceId;
}

/// <summary>Moves the write marker on by one.</summary>
[StoreSql($"INSERT OR REPLACE INTO store_write_marker (singleton_id, records_write_seq) SELECT 1, {Stored} + 1;")]
internal sealed record AdvanceWriteMarker : IStoreStatement
{
    /// <summary>The stored marker, or 0 in a store without one.</summary>
    internal const string Stored =
        "(SELECT COALESCE((SELECT records_write_seq FROM store_write_marker WHERE singleton_id = 1), 0))";
}

/// <summary>Moves the write marker on by one when the replaced source owns any record.</summary>
[StoreSql($"""
    INSERT OR REPLACE INTO store_write_marker (singleton_id, records_write_seq)
    SELECT 1, {AdvanceWriteMarker.Stored} + 1
    WHERE EXISTS (SELECT 1 FROM record WHERE source_id = $sourceId);
    """)]
internal sealed record AdvanceWriteMarkerIfSourceHasRecords : IStoreStatement
{
    /// <summary>Source being replaced.</summary>
    public required string SourceId { get; init => field = StoreValue.Text("source", "source_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sourceId", SqliteType.Text).Value = SourceId;
}
