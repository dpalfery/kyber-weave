using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Saves the versions of the store.</summary>
[StoreSql("INSERT OR REPLACE INTO store_state (singleton_id, schema_version, detector_version) VALUES (1, $schemaVersion, $detectorVersion);")]
internal sealed record ReplaceStoreState : IStoreStatement
{
    /// <summary>Version of the tables.</summary>
    public required int SchemaVersion { get; init => field = StoreValue.PositiveInteger("store_state", "schema_version", value); }

    /// <summary>Version of the detectors.</summary>
    public required int DetectorVersion { get; init => field = StoreValue.PositiveInteger("store_state", "detector_version", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$schemaVersion", SqliteType.Integer).Value = SchemaVersion;
        parameters.Add("$detectorVersion", SqliteType.Integer).Value = DetectorVersion;
    }
}

/// <summary>Reads the number of the last write.</summary>
[StoreSql("SELECT records_write_seq FROM store_write_marker WHERE singleton_id = 1;")]
internal sealed record StoredWriteMarker : IStoreStatement;

/// <summary>Saves the number of the last write.</summary>
[StoreSql("INSERT OR REPLACE INTO store_write_marker (singleton_id, records_write_seq) VALUES (1, $recordsWriteSeq);")]
internal sealed record ReplaceWriteMarker : IStoreStatement
{
    /// <summary>Number of the write.</summary>
    public required long RecordsWriteSeq { get; init => field = StoreValue.NonNegativeInteger("store_write_marker", "records_write_seq", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$recordsWriteSeq", SqliteType.Integer).Value = RecordsWriteSeq;
}

/// <summary>Reads when the store was last cleaned.</summary>
[StoreSql("SELECT last_clean_at_utc FROM store_clean_stamp WHERE singleton_id = 1;")]
internal sealed record LastClean : IStoreStatement;

/// <summary>Saves when the store was last cleaned.</summary>
[StoreSql("INSERT OR REPLACE INTO store_clean_stamp (singleton_id, last_clean_at_utc) VALUES (1, $lastCleanAtUtc);")]
internal sealed record ReplaceLastClean : IStoreStatement
{
    /// <summary>Time of the clean, as stored text.</summary>
    public required string LastCleanAtUtc { get; init => field = StoreValue.NonEmptyText("store_clean_stamp", "last_clean_at_utc", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$lastCleanAtUtc", SqliteType.Text).Value = LastCleanAtUtc;
}

/// <summary>Reads how long content is kept.</summary>
[StoreSql("SELECT retention_days FROM content_retention WHERE singleton_id = 1;")]
internal sealed record ContentRetention : IStoreStatement;

/// <summary>Saves how long content is kept.</summary>
[StoreSql("INSERT OR REPLACE INTO content_retention (singleton_id, retention_days) VALUES (1, $retentionDays);")]
internal sealed record ReplaceContentRetention : IStoreStatement
{
    /// <summary>Days to keep it.</summary>
    public required int RetentionDays { get; init => field = StoreValue.PositiveInteger("content_retention", "retention_days", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$retentionDays", SqliteType.Integer).Value = RetentionDays;
}

/// <summary>Reads the time up to which content was removed.</summary>
[StoreSql("SELECT purged_through_utc FROM content_purge_mark WHERE singleton_id = 1;")]
internal sealed record ContentPurgeMark : IStoreStatement;

/// <summary>Saves the time up to which content was removed.</summary>
[StoreSql("INSERT OR REPLACE INTO content_purge_mark (singleton_id, purged_through_utc) VALUES (1, $purgedThroughUtc);")]
internal sealed record ReplaceContentPurgeMark : IStoreStatement
{
    /// <summary>The time, as stored text.</summary>
    public required string PurgedThroughUtc { get; init => field = StoreValue.NonEmptyText("content_purge_mark", "purged_through_utc", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$purgedThroughUtc", SqliteType.Text).Value = PurgedThroughUtc;
}

/// <summary>Reads which write the precomputed rows cover.</summary>
[StoreSql("SELECT projection_schema_version, records_marker FROM projection_state WHERE singleton_id = 1;")]
internal sealed record StoredProjectionState : IStoreStatement;

/// <summary>Saves which write the precomputed rows cover.</summary>
[StoreSql("""
    INSERT OR REPLACE INTO projection_state (singleton_id, projection_schema_version, records_marker) VALUES (1, $projectionSchemaVersion, $recordsMarker);
    """)]
internal sealed record ReplaceProjectionState : IStoreStatement
{
    /// <summary>Version of the precomputed rows.</summary>
    public required int ProjectionSchemaVersion { get; init; }

    /// <summary>Number of the write.</summary>
    public required long RecordsMarker { get; init => field = StoreValue.NonNegativeInteger("projection_state", "records_marker", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$projectionSchemaVersion", SqliteType.Integer).Value = ProjectionSchemaVersion;
        parameters.Add("$recordsMarker", SqliteType.Integer).Value = RecordsMarker;
    }
}

/// <summary>Reads the stale range, tagged RNG, and then the stale sessions in storage order, tagged SES.</summary>
[StoreSql("""
    SELECT 'RNG' AS tag, 0 AS sort_ord, from_seq AS value_a, to_seq AS value_b FROM projection_dirty_range WHERE singleton_id = 1
    UNION ALL
    SELECT 'SES', rowid, session_id, '' FROM projection_dirty_session
    ORDER BY 1 ASC, 2 ASC;
    """)]
internal sealed record StaleSessions : IStoreStatement;

/// <summary>Saves the range of writes the precomputed rows miss.</summary>
[StoreSql("INSERT OR REPLACE INTO projection_dirty_range (singleton_id, from_seq, to_seq) VALUES (1, $fromSeq, $toSeq);")]
internal sealed record ReplaceDirtyRange : IStoreStatement
{
    /// <summary>Write the range starts after.</summary>
    public required long FromSeq { get; init => field = StoreValue.NonNegativeInteger("projection_dirty_range", "from_seq", value); }

    /// <summary>Last write of the range.</summary>
    public required long ToSeq { get; init => field = StoreValue.NonNegativeInteger("projection_dirty_range", "to_seq", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$fromSeq", SqliteType.Integer).Value = FromSeq;
        parameters.Add("$toSeq", SqliteType.Integer).Value = ToSeq;
    }
}

/// <summary>Forgets the range of writes the precomputed rows miss.</summary>
[StoreSql("DELETE FROM projection_dirty_range;")]
internal sealed record ClearDirtyRange : IStoreStatement;

/// <summary>Marks one session stale.</summary>
[StoreSql("INSERT INTO projection_dirty_session (session_id) VALUES ($sessionId);")]
internal sealed record InsertDirtySession : IStoreStatement
{
    /// <summary>The session.</summary>
    public required string SessionId { get; init => field = StoreValue.NonEmptyText("projection_dirty_session", "session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}
