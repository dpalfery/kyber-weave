using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Keeps the store's journal as a write-ahead log. SQLite stores this in the file.</summary>
[StoreSql("PRAGMA journal_mode = WAL;\n")]
internal sealed record UseWriteAheadLog : IStoreStatement;

/// <summary>Copies the write-ahead log into the database file and empties it.</summary>
[StoreSql("PRAGMA wal_checkpoint(TRUNCATE);\n")]
internal sealed record TruncateWriteAheadLog : IStoreStatement;

/// <summary>Rebuilds the database file without its free pages.</summary>
[StoreSql("VACUUM;\n")]
internal sealed record CompactStore : IStoreStatement;

/// <summary>Finds which of the tables that hold a schema version exist.</summary>
[StoreSql("SELECT name FROM sqlite_master WHERE type = 'table' AND name IN ('store_state', 'metadata');\n")]
internal sealed record VersionTableNames : IStoreStatement;

/// <summary>Finds which of the tables that folder imports keep their claims and checkpoints in exist.</summary>
[StoreSql("SELECT name FROM sqlite_master WHERE type = 'table' AND name IN ('source_checkpoint', 'record_source_claim');\n")]
internal sealed record ClaimTableNames : IStoreStatement;

/// <summary>Reads the versions the store was written with.</summary>
[StoreSql("SELECT schema_version, detector_version FROM store_state WHERE singleton_id = 1 LIMIT 1;\n")]
internal sealed record StoredVersions : IStoreStatement;

/// <summary>Reads the schema version of a store older than the relational schema.</summary>
[StoreSql("SELECT value FROM metadata WHERE key = 'schema_version' LIMIT 1;\n")]
internal sealed record LegacySchemaVersion : IStoreStatement;

/// <summary>Marks every folder checkpoint stale, so the next import reads every file again.</summary>
[StoreSql("UPDATE source_checkpoint SET last_status = 'invalidated';\n")]
internal sealed record InvalidateCheckpoints : IStoreStatement;

/// <summary>Records the versions of this build in a store that has none.</summary>
[StoreSql("INSERT OR IGNORE INTO store_state (singleton_id, schema_version, detector_version) VALUES (1, $schemaVersion, $detectorVersion);\n")]
internal sealed record StampVersions : IStoreStatement
{
    /// <summary>Schema version of this build.</summary>
    public required int SchemaVersion { get; init => field = StoreValue.Positive(value); }

    /// <summary>Detector version of this build.</summary>
    public required int DetectorVersion { get; init => field = StoreValue.Positive(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$schemaVersion", SqliteType.Integer).Value = SchemaVersion;
        parameters.Add("$detectorVersion", SqliteType.Integer).Value = DetectorVersion;
    }
}
