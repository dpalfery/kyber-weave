namespace KyberDash.Data.Repositories;

public partial class SqliteRelationalStore
{
    /// <summary>Whether this store instance rebuilt an incompatible older database during initialization.</summary>
    public bool RebuiltFromOlderSchema => lifecycle.RebuiltFromOlderSchema;

    /// <summary>Schema version discovered before rebuilding an older database, or <see langword="null"/> when none occurred.</summary>
    public int? RebuiltFromSchemaVersion => lifecycle.RebuiltFromSchemaVersion;

    /// <inheritdoc />
    public StoreRebuildInfo? LastRebuildInfo => lifecycle.LastRebuildInfo;

    /// <summary>Whether a post-rebuild re-ingest notification is still pending consumption.</summary>
    public bool HasPendingRebuildReingest => lifecycle.HasPendingRebuildReingest;

    /// <inheritdoc />
    public bool TryTakePendingRebuildReingest() => lifecycle.TryTakePendingRebuildReingest();

    /// <inheritdoc cref="StoreLifecycle.FormatSchemaVersionRefusal" />
    public static string FormatSchemaVersionRefusal(
        string path,
        int fromVersion,
        int toVersion = SchemaVersion) => StoreLifecycle.FormatSchemaVersionRefusal(path, fromVersion, toVersion);
}
