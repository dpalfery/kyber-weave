using System.Globalization;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Repositories;
using KyberDash.Domain;
using KyberDash.Domain.Schema;

namespace KyberDash.Data.Repositories;

/// <summary>
/// Owns the store's life: creates it, refuses a newer one, rebuilds an older one, compacts it, and runs
/// every write one at a time.
/// </summary>
/// <remarks>
/// It holds the only write lock and the only initialized flag. The first write or
/// <see cref="EnsureInitialized"/> opens the store; reads need a store that is already open.
/// </remarks>
internal sealed class StoreLifecycle : IStoreTransactions, IStoreMaintenance
{
    private readonly IRelationalStoreFileSystem fileSystem;
    private readonly Action? onRebuiltFromOlderSchema;
    private readonly Action<string> log;
    private readonly Lock writeGate = new();
    private bool initialized;
    private int pendingRebuildReingest;

    /// <summary>Creates the lifecycle without opening the store.</summary>
    /// <param name="database">Database the store lives in.</param>
    /// <param name="fileSystem">Filesystem seam used to find and delete the database file.</param>
    /// <param name="onRebuiltFromOlderSchema">Optional callback invoked after an older schema is rebuilt.</param>
    /// <param name="log">Optional diagnostic logger; defaults to <c>Console.Error.WriteLine</c> when <see langword="null"/>.</param>
    public StoreLifecycle(
        IStoreDatabase database,
        IRelationalStoreFileSystem fileSystem,
        Action? onRebuiltFromOlderSchema = null,
        Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(fileSystem);
        Database = database;
        this.fileSystem = fileSystem;
        this.onRebuiltFromOlderSchema = onRebuiltFromOlderSchema;

        // The log defaults to Console.Error so a destructive rebuild is never silent.
        this.log = log ?? Console.Error.WriteLine;
    }

    /// <summary>The database the store lives in.</summary>
    public IStoreDatabase Database { get; }

    /// <inheritdoc />
    public string DatabasePath => Database.DatabasePath;

    /// <summary>Whether this store instance rebuilt an incompatible older database during initialization.</summary>
    public bool RebuiltFromOlderSchema { get; private set; }

    /// <summary>Schema version discovered before rebuilding an older database, or <see langword="null"/> when none occurred.</summary>
    public int? RebuiltFromSchemaVersion { get; private set; }

    /// <inheritdoc />
    public StoreRebuildInfo? LastRebuildInfo { get; private set; }

    /// <inheritdoc />
    public bool TryTakePendingRebuildReingest() => Interlocked.Exchange(ref pendingRebuildReingest, 0) != 0;

    /// <summary>
    /// Formats the refusal message emitted when opening a canonical store written by a newer schema version.
    /// </summary>
    /// <param name="path">Path to the SQLite database file.</param>
    /// <param name="fromVersion">Schema version recorded inside the database file.</param>
    /// <param name="toVersion">Maximum schema version supported by this build.</param>
    /// <returns>Human-readable refusal diagnostic.</returns>
    public static string FormatSchemaVersionRefusal(
        string path,
        int fromVersion,
        int toVersion = RelationalStoreVersions.SchemaVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"canon store at {path} was built with schema version {fromVersion}, but this build understands version {toVersion}; upgrade KyberDash");
    }

    /// <summary>
    /// Opens the store: creates a missing one, rebuilds an older one, and stamps its versions. Later calls
    /// do nothing.
    /// </summary>
    public void EnsureInitialized() => RunExclusively(static () => { });

    /// <inheritdoc />
    public void Execute(IReadOnlyList<SqlStatement> statements)
    {
        ArgumentNullException.ThrowIfNull(statements);
        RunExclusively(() => Database.ExecuteStatements(statements));
    }

    /// <summary>
    /// Compacts the store file: checkpoints the write-ahead log with <c>TRUNCATE</c> and then
    /// rebuilds the database with <c>VACUUM</c>, reclaiming the pages freed by deleted records.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>VACUUM</c> refuses to run inside a transaction, so each statement runs through the
    /// plain query helper rather than through the transactional write helper.
    /// </para>
    /// <para>
    /// The checkpoint after <c>VACUUM</c> is not redundant. In WAL mode the rebuilt pages are
    /// written through the write-ahead log, so the database file keeps its previous length until a
    /// checkpoint copies them back and truncates it to the compacted size — the length an operator
    /// reclaims disk from only after that second checkpoint.
    /// </para>
    /// </remarks>
    public void Vacuum()
    {
        EnsureInitialized();

        lock (writeGate)
        {
            Database.QueryRows<long>(
                "PRAGMA wal_checkpoint(TRUNCATE);\n",
                EmptyParameters(),
                reader => reader.GetInt64(reader.GetOrdinal("checkpointed")));
            Database.QueryRows<long>("VACUUM;\n", EmptyParameters(), _ => 0L);
            Database.QueryRows<long>(
                "PRAGMA wal_checkpoint(TRUNCATE);\n",
                EmptyParameters(),
                reader => reader.GetInt64(reader.GetOrdinal("checkpointed")));
        }
    }

    /// <summary>Runs one write in turn, opening the store first when nothing has.</summary>
    /// <remarks>
    /// The rebuild callback runs after the lock is released, so it may write to the store itself. It also runs
    /// when the write fails: the store is already rebuilt and empty, and no later call would invoke it.
    /// </remarks>
    private void RunExclusively(Action write)
    {
        Action? rebuildCallback = null;
        try
        {
            lock (writeGate)
            {
                if (!initialized)
                {
                    rebuildCallback = Initialize();
                    initialized = true;
                }

                write();
            }
        }
        finally
        {
            rebuildCallback?.Invoke();
        }
    }

    private Action? Initialize()
    {
        if (fileSystem.FileExists(DatabasePath))
        {
            int? existingVersion = ProbeExistingDatabaseSchemaVersion();
            if (existingVersion is int version && version != RelationalStoreVersions.SchemaVersion)
            {
                ThrowWhenInvalidOrNewerSchemaVersion(version);
                RebuildOlderStoreUnread(version);
            }
            else if (existingVersion is not null)
            {
                InvalidateCheckpointsWhenSpanClaimsAreNew();
            }

            ApplyWalPragmasAndStoreState();
            ApplyFullSchemaAndStampState();
            return ConsumeRebuildCallback();
        }

        ApplyWalPragmasAndStoreState();
        int? createdVersion = ReadStoredSchemaVersion();
        if (createdVersion is int currentVersion)
        {
            ValidateExistingSchemaVersion(currentVersion);
        }

        ApplyFullSchemaAndStampState();
        return ConsumeRebuildCallback();
    }

    /// <summary>
    /// A store written before <c>record_source_claim</c> existed holds shared spans with no claims, so the first
    /// re-import of their owning file would drop a span another file still holds. Before the schema adds the
    /// table, mark every folder checkpoint stale: the next folder import, whenever it runs, re-reads every file
    /// and records each file's claims. This imports nothing by itself. Runs only while the claim table is
    /// missing, and only when <c>source_checkpoint</c> exists: SQLite refuses an UPDATE on a missing table, and
    /// the schema step that follows recreates it.
    /// </summary>
    private void InvalidateCheckpointsWhenSpanClaimsAreNew()
    {
        IReadOnlyList<string> tableNames = ReadNameRows(
            "SELECT name FROM sqlite_master WHERE type = 'table' AND name IN ('source_checkpoint', 'record_source_claim');\n");

        HashSet<string> present = new(tableNames.Select(static name => name.Trim()), StringComparer.Ordinal);
        if (!present.Contains("source_checkpoint") || present.Contains("record_source_claim"))
        {
            return;
        }

        Database.ExecuteStatements([SqlStatement.Of("UPDATE source_checkpoint SET last_status = 'invalidated';\n")]);
    }

    /// <summary>
    /// Deletes an incompatible older store without reading any data rows, recreates the directory
    /// and schema skeleton state, and records the rebuild so the caller triggers full re-ingest.
    /// </summary>
    /// <param name="version">Schema version discovered in the pre-existing store (<c>1 &lt;= version &lt; <see cref="RelationalStoreVersions.SchemaVersion"/></c>).</param>
    private void RebuildOlderStoreUnread(int version)
    {
        Database.AnnounceFileReplaced();
        fileSystem.DeleteFile(DatabasePath);
        fileSystem.DeleteFile(DatabasePath + "-wal");
        fileSystem.DeleteFile(DatabasePath + "-shm");

        log.Invoke(
            $"Deleted incompatible relational store at '{DatabasePath}' with schema version {version.ToString(CultureInfo.InvariantCulture)} " +
            $"(expected schema version {RelationalStoreVersions.SchemaVersion.ToString(CultureInfo.InvariantCulture)}); removed canon.db, -wal, and -shm unread with no backup. " +
            $"Recreated relational schema version {RelationalStoreVersions.SchemaVersion.ToString(CultureInfo.InvariantCulture)}; operator settings (operator_setting_*) were reset to defaults. " +
            "Unrecoverable history classes: OTLP-only, unevidenced (zcode). Full source re-ingest triggered.");

        bool reingestTriggered = onRebuiltFromOlderSchema is not null;
        LastRebuildInfo = new StoreRebuildInfo(
            Path.GetFullPath(DatabasePath),
            version,
            RelationalStoreVersions.SchemaVersion,
            SettingsResetToDefaults: true,
            UnrecoverableHistoryClasses: ["OTLP-only", "unevidenced (zcode)"],
            ReingestTriggered: reingestTriggered);
        RebuiltFromOlderSchema = true;
        RebuiltFromSchemaVersion = version;

        if (!reingestTriggered)
        {
            Interlocked.Exchange(ref pendingRebuildReingest, 1);
        }
    }

    /// <summary>
    /// Returns the post-rebuild re-ingest callback when a rebuild occurred, or <see langword="null"/>
    /// when no rebuild occurred or the pending re-ingest flag was armed instead.
    /// </summary>
    private Action? ConsumeRebuildCallback() => RebuiltFromOlderSchema ? onRebuiltFromOlderSchema : null;

    /// <summary>
    /// Throws when <paramref name="version"/> is invalid or newer than <see cref="RelationalStoreVersions.SchemaVersion"/>.
    /// </summary>
    /// <param name="version">Schema version discovered in the pre-existing store.</param>
    private void ThrowWhenInvalidOrNewerSchemaVersion(int version)
    {
        if (version <= 0)
        {
            string invalidMessage = $"Relational store at '{DatabasePath}' has invalid schema_version {version.ToString(CultureInfo.InvariantCulture)}.";
            log.Invoke(invalidMessage);
            throw new InvalidOperationException(invalidMessage);
        }

        if (version > RelationalStoreVersions.SchemaVersion)
        {
            string refusalMessage = FormatSchemaVersionRefusal(DatabasePath, version);
            log.Invoke(refusalMessage);
            throw new InvalidOperationException(refusalMessage);
        }
    }

    private int? ProbeExistingDatabaseSchemaVersion()
    {
        IReadOnlyList<string> tableNames = ReadNameRows(
            "SELECT name FROM sqlite_master WHERE type = 'table' AND name IN ('store_state', 'metadata');\n");

        bool hasStoreState = false;
        bool hasMetadata = false;
        foreach (string tableName in tableNames)
        {
            if (string.Equals(tableName.Trim(), "store_state", StringComparison.Ordinal))
            {
                hasStoreState = true;
            }
            else if (string.Equals(tableName.Trim(), "metadata", StringComparison.Ordinal))
            {
                hasMetadata = true;
            }
        }

        if (hasStoreState)
        {
            return ReadStoredSchemaVersion();
        }

        if (hasMetadata)
        {
            return ReadLegacyMetadataSchemaVersion();
        }

        return null;
    }

    private int? ReadStoredSchemaVersion()
    {
        IReadOnlyList<string> rows = ReadSchemaVersionRows(
            "SELECT schema_version, detector_version FROM store_state WHERE singleton_id = 1 LIMIT 1;\n");

        foreach (string line in rows)
        {
            string[] cols = line.Split('\t', StringSplitOptions.None);
            if (cols.Length == 0 || !int.TryParse(cols[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int version) || version <= 0)
            {
                string message = $"Relational store at '{DatabasePath}' has invalid schema_version row '{line}'.";
                log.Invoke(message);
                throw new InvalidOperationException(message);
            }

            return version;
        }

        return null;
    }

    private int ReadLegacyMetadataSchemaVersion()
    {
        IReadOnlyList<string> rows = ReadValueRows(
            "SELECT value FROM metadata WHERE key = 'schema_version' LIMIT 1;\n");

        foreach (string line in rows)
        {
            if (!int.TryParse(line.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int version) || version <= 0)
            {
                string message = $"Relational store at '{DatabasePath}' has invalid legacy metadata schema_version '{line}'.";
                log.Invoke(message);
                throw new InvalidOperationException(message);
            }

            return version;
        }

        string missingMessage = $"Relational store at '{DatabasePath}' has a legacy metadata table without a schema_version row.";
        log.Invoke(missingMessage);
        throw new InvalidOperationException(missingMessage);
    }

    private void ValidateExistingSchemaVersion(int version)
    {
        ThrowWhenInvalidOrNewerSchemaVersion(version);

        if (version < RelationalStoreVersions.SchemaVersion)
        {
            string olderMessage =
                $"Relational store at '{DatabasePath}' is at schema version {version.ToString(CultureInfo.InvariantCulture)} and requires migration to {RelationalStoreVersions.SchemaVersion.ToString(CultureInfo.InvariantCulture)}.";
            log.Invoke(olderMessage);
            throw new InvalidOperationException(olderMessage);
        }
    }

    private void ApplyWalPragmasAndStoreState()
    {
        string storeStateDdl = SchemaDdlGenerator.GenerateTableDdl(RelationalSchemaCatalog.GetTable("store_state"));

        // Journal mode cannot change inside a transaction, so it runs without one; it is stored in the
        // file and holds for every later connection. The per-connection settings are in SqliteStoreDatabase.
        Database.ExecuteStatementsWithoutTransaction([SqlStatement.Of("PRAGMA journal_mode = WAL;\n")]);
        Database.ExecuteStatements([SqlStatement.Of(storeStateDdl)]);
    }

    private void ApplyFullSchemaAndStampState()
    {
        string schemaDdl = SchemaDdlGenerator.GenerateSchemaDdl();
        string stampSql =
            $"INSERT OR IGNORE INTO store_state (singleton_id, schema_version, detector_version) VALUES (1, $schemaVersion, $detectorVersion);\n";

        SqlStatement schemaStatement = SqlStatement.Of(schemaDdl);
        SqlStatement stampStatement = new(
            stampSql,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["$schemaVersion"] = RelationalStoreVersions.SchemaVersion,
                ["$detectorVersion"] = RelationalStoreVersions.DetectorVersion,
            });
        Database.ExecuteStatements([schemaStatement, stampStatement]);
    }

    private IReadOnlyList<string> ReadNameRows(string sql) =>
        Database.QueryRows<string>(
            sql,
            EmptyParameters(),
            static reader => reader.GetString(reader.GetOrdinal("name")));

    private IReadOnlyList<string> ReadSchemaVersionRows(string sql) =>
        Database.QueryRows<string>(
            sql,
            EmptyParameters(),
            static reader =>
            {
                object version = reader.GetValue(reader.GetOrdinal("schema_version"));
                object detectorVersion = reader.GetValue(reader.GetOrdinal("detector_version"));
                return Convert.ToString(version, CultureInfo.InvariantCulture) +
                    "\t" +
                    Convert.ToString(detectorVersion, CultureInfo.InvariantCulture);
            });

    private IReadOnlyList<string> ReadValueRows(string sql) =>
        Database.QueryRows<string>(
            sql,
            EmptyParameters(),
            static reader => Convert.ToString(
                reader.GetValue(reader.GetOrdinal("value")),
                CultureInfo.InvariantCulture) ?? string.Empty);

    private static Dictionary<string, object?> EmptyParameters() => new(StringComparer.Ordinal);
}
