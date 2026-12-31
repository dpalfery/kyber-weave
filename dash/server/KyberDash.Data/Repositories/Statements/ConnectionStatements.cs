using KyberDash.Core.Repositories;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Syncs the write-ahead log at checkpoints only.</summary>
[StoreSql("PRAGMA synchronous = NORMAL;\n")]
internal sealed record SetNormalSynchronous : IStoreStatement;

/// <summary>Cuts the write-ahead log back to <see cref="SqliteStoreDatabase.WalSizeLimitBytes"/> after a checkpoint.</summary>
[StoreSql("PRAGMA journal_size_limit = 33554432;\n")]
internal sealed record LimitJournalSize : IStoreStatement;

/// <summary>Makes SQLite check foreign keys on this connection.</summary>
[StoreSql("PRAGMA foreign_keys = ON;")]
internal sealed record EnforceForeignKeys : IStoreStatement;

/// <summary>Starts a transaction that takes the write lock at once.</summary>
[StoreSql("BEGIN IMMEDIATE;")]
internal sealed record BeginWrite : IStoreStatement;

/// <summary>Commits the open transaction.</summary>
[StoreSql("COMMIT;")]
internal sealed record CommitWrite : IStoreStatement;

/// <summary>Undoes the open transaction.</summary>
[StoreSql("ROLLBACK;")]
internal sealed record RollBackWrite : IStoreStatement;
