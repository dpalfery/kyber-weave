using System.Globalization;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Core.Repositories;
using KyberDash.Data.Repositories;
using KyberDash.Data.Repositories.Statements;
using KyberDash.Domain.Schema;
using Xunit;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>
/// Verifies destructive rebuild of incompatible older relational stores: unread deletion of
/// <c>canon.db</c>, <c>-wal</c>, and <c>-shm</c> without backup, fresh schema creation stamped
/// at <c>v26</c>, rebuild diagnostics logging, and full source re-ingest triggering, all over
/// an in-memory <see cref="IRelationalStoreFileSystem"/> seam without opening real SQLite files.
/// </summary>
[Collection(ConsoleErrorStatics.Name)]
public class StoreRebuildTests
{
    [Theory]
    [InlineData("store_state", "25\t5", 25)]
    [InlineData("store_state", "24\t5", 24)]
    [InlineData("store_state", "1\t5", 1)]
    [InlineData("metadata", "25", 25)]
    [InlineData("metadata", "24", 24)]
    [InlineData("metadata", "1", 1)]
    public void EnsureInitialized_RebuildsOlderStoreUnread_DeletesFilesStampsV26AndTriggersCallback(
        string discoveredTable,
        string versionQueryResponse,
        int expectedOldVersion)
    {
        string rootDir = NewNonExistentRoot();
        string dbPath = Path.Combine(rootDir, "canon.db");
        FakeRelationalStoreFileSystem fakeFs = FakeRelationalStoreFileSystem.WithDatabaseSet(dbPath);
        List<string> logs = [];
        bool rebuildCallbackInvoked = false;

        ScriptedStoreDatabase database = new(dbPath, fakeFs);
        TestStore store = new(
            database,
            fakeFs,
            onRebuiltFromOlderSchema: () => rebuildCallbackInvoked = true,
            log: logs.Add);
        database.EnqueueResponse(discoveredTable);
        database.EnqueueResponse(versionQueryResponse);

        store.EnsureInitialized();

        Assert.False(Directory.Exists(rootDir));
        Assert.False(File.Exists(dbPath));
        Assert.Equal(
            [Path.GetFullPath(dbPath), Path.GetFullPath(dbPath + "-wal"), Path.GetFullPath(dbPath + "-shm")],
            fakeFs.DeletedFiles);
        Assert.False(fakeFs.FileExists(dbPath));
        Assert.False(fakeFs.FileExists(dbPath + "-wal"));
        Assert.False(fakeFs.FileExists(dbPath + "-shm"));

        Assert.True(store.RebuiltFromOlderSchema);
        Assert.Equal(expectedOldVersion, store.RebuiltFromSchemaVersion);
        Assert.NotNull(store.LastRebuildInfo);
        Assert.Equal(Path.GetFullPath(dbPath), store.LastRebuildInfo.DatabasePath);
        Assert.Equal(expectedOldVersion, store.LastRebuildInfo.OldSchemaVersion);
        Assert.Equal(RelationalStoreVersions.SchemaVersion, store.LastRebuildInfo.NewSchemaVersion);
        Assert.True(store.LastRebuildInfo.SettingsResetToDefaults);
        Assert.Equal(["OTLP-only", "unevidenced (zcode)"], store.LastRebuildInfo.UnrecoverableHistoryClasses);
        Assert.True(store.LastRebuildInfo.ReingestTriggered);

        Assert.True(rebuildCallbackInvoked);
        Assert.False(store.TryTakePendingRebuildReingest());

        Assert.Single(logs);
        Assert.Contains(Path.GetFullPath(dbPath), logs[0], StringComparison.Ordinal);
        Assert.Contains($"schema version {expectedOldVersion.ToString(CultureInfo.InvariantCulture)}", logs[0], StringComparison.Ordinal);
        Assert.Contains($"schema version {RelationalStoreVersions.SchemaVersion.ToString(CultureInfo.InvariantCulture)}", logs[0], StringComparison.Ordinal);
        Assert.Contains("operator_setting", logs[0], StringComparison.Ordinal);
        Assert.Contains("reset to defaults", logs[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OTLP-only", logs[0], StringComparison.Ordinal);
        Assert.Contains("unevidenced (zcode)", logs[0], StringComparison.Ordinal);
        Assert.Contains("re-ingest", logs[0], StringComparison.OrdinalIgnoreCase);

        Assert.Equal(5, database.ExecutedSql.Count);
        AssertZeroDataRowReads(database);
        string probeSql = NormalizeLineEndings(database.ExecutedSql[0]);
        Assert.Contains("sqlite_master", probeSql, StringComparison.Ordinal);
        string pragmaSql = NormalizeLineEndings(database.ExecutedSql[2]);
        Assert.Contains("PRAGMA journal_mode = WAL;", pragmaSql, StringComparison.Ordinal);
        string ddlSql = NormalizeLineEndings(database.ExecutedSql[4]);
        Assert.Contains(NormalizeLineEndings(SchemaDdlGenerator.GenerateSchemaDdl()).Trim(), ddlSql, StringComparison.Ordinal);
        Assert.Contains(
            $"INSERT OR IGNORE INTO store_state (singleton_id, schema_version, detector_version) VALUES (1, {RelationalStoreVersions.SchemaVersion.ToString(CultureInfo.InvariantCulture)}, {RelationalStoreVersions.DetectorVersion.ToString(CultureInfo.InvariantCulture)});",
            ddlSql,
            StringComparison.Ordinal);
    }

    [Fact]
    public void EnsureInitialized_RebuildAnnouncesTheReplacementBeforeDeletingTheFile()
    {
        string dbPath = Path.Combine(NewNonExistentRoot(), "canon.db");
        FakeRelationalStoreFileSystem fakeFs = FakeRelationalStoreFileSystem.WithDatabaseSet(dbPath);
        ScriptedStoreDatabase database = new(dbPath, fakeFs);
        List<int> deletedWhenAnnounced = [];
        database.FileReplaced += (_, _) => deletedWhenAnnounced.Add(fakeFs.DeletedFiles.Count);
        TestStore store = new(database, fakeFs, log: static _ => { });
        database.EnqueueResponse("store_state");
        database.EnqueueResponse("24\t5");

        store.EnsureInitialized();

        Assert.Equal([0], deletedWhenAnnounced);
        Assert.Equal(3, fakeFs.DeletedFiles.Count);
    }

    [Fact]
    public void EnsureInitialized_RebuildCallbackRunsOutsideWriteGateAfterInitialization()
    {
        string rootDir = NewNonExistentRoot();
        string dbPath = Path.Combine(rootDir, "canon.db");
        FakeRelationalStoreFileSystem fakeFs = FakeRelationalStoreFileSystem.WithDatabaseSet(dbPath);
        List<string> logs = [];
        ScriptedStoreDatabase database = new(dbPath, fakeFs);
        TestStore? store = null;
        bool callbackRan = false;

        store = new TestStore(
            database,
            fakeFs,
            onRebuiltFromOlderSchema: () =>
            {
                callbackRan = true;
                store!.EnsureInitialized();
            },
            log: logs.Add);
        database.EnqueueResponse("store_state");
        database.EnqueueResponse("24\t5");

        store.EnsureInitialized();

        Assert.True(callbackRan);
        Assert.True(store.RebuiltFromOlderSchema);
        Assert.Equal(5, database.ExecutedSql.Count);
        Assert.False(Directory.Exists(rootDir));
    }

    [Fact]
    public void Execute_RebuildCallbackMayWriteToTheStoreItself()
    {
        string dbPath = Path.Combine(NewNonExistentRoot(), "canon.db");
        FakeRelationalStoreFileSystem fakeFs = FakeRelationalStoreFileSystem.WithDatabaseSet(dbPath);
        ScriptedStoreDatabase database = new(dbPath, fakeFs);
        database.EnqueueResponse("store_state");
        database.EnqueueResponse("24\t5");
        StoreLifecycle? lifecycle = null;
        lifecycle = new StoreLifecycle(
            database,
            fakeFs,
            onRebuiltFromOlderSchema: () => Task.Run(() => lifecycle!.Execute([new WriteFromCallback()]))
                .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken)
                .GetAwaiter()
                .GetResult(),
            log: static _ => { });

        lifecycle.Execute([new Write()]);

        Assert.Contains("'write'", database.ExecutedSql[^2], StringComparison.Ordinal);
        Assert.Contains("'callback'", database.ExecutedSql[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void Execute_RunsTheRebuildCallbackWhenTheFirstWriteFails()
    {
        string dbPath = Path.Combine(NewNonExistentRoot(), "canon.db");
        FakeRelationalStoreFileSystem fakeFs = FakeRelationalStoreFileSystem.WithDatabaseSet(dbPath);
        ScriptedStoreDatabase database = new(dbPath, fakeFs);
        database.EnqueueResponse("store_state");
        database.EnqueueResponse("24\t5");
        database.FailWritesContaining("'write'", new InvalidOperationException("busy"));
        int callbacks = 0;
        StoreLifecycle lifecycle = new(database, fakeFs, onRebuiltFromOlderSchema: () => callbacks++, log: static _ => { });

        Assert.Throws<InvalidOperationException>(() => lifecycle.Execute([new Write()]));

        Assert.Equal(1, callbacks);
    }

    [Fact]
    public async Task Execute_ConcurrentFirstWritesOpenTheStoreOnce()
    {
        string dbPath = Path.Combine(NewNonExistentRoot(), "canon.db");
        FakeRelationalStoreFileSystem fakeFs = new();
        ScriptedStoreDatabase database = new(dbPath, fakeFs);
        StoreLifecycle lifecycle = new(database, fakeFs);
        using Barrier barrier = new(2);

        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(
            () =>
            {
                barrier.SignalAndWait(TestContext.Current.CancellationToken);
                lifecycle.Execute([new Write()]);
            },
            TestContext.Current.CancellationToken)));

        Assert.Single(database.ExecutedSql, static sql => sql.Contains("journal_mode = WAL", StringComparison.Ordinal));
        Assert.All(database.ExecutedSql.TakeLast(2), static sql => Assert.Contains("'write'", sql, StringComparison.Ordinal));
        Assert.Equal(6, database.ExecutedSql.Count);
    }

    [Fact]
    public void EnsureInitialized_RebuildWithoutCallback_ArmsPendingReingestFlag()
    {
        string rootDir = NewNonExistentRoot();
        string dbPath = Path.Combine(rootDir, "canon.db");
        FakeRelationalStoreFileSystem fakeFs = FakeRelationalStoreFileSystem.WithDatabaseSet(dbPath);
        List<string> logs = [];

        ScriptedStoreDatabase database = new(dbPath, fakeFs);
        TestStore store = new(
            database,
            fakeFs,
            log: logs.Add);
        database.EnqueueResponse("metadata");
        database.EnqueueResponse("24");

        store.EnsureInitialized();

        Assert.True(store.RebuiltFromOlderSchema);
        Assert.Equal(24, store.RebuiltFromSchemaVersion);
        Assert.NotNull(store.LastRebuildInfo);
        Assert.False(store.LastRebuildInfo.ReingestTriggered);
        Assert.True(store.TryTakePendingRebuildReingest());
        Assert.False(store.TryTakePendingRebuildReingest());
        Assert.Single(logs);
        Assert.False(Directory.Exists(rootDir));
    }

    [Fact]
    public void EnsureInitialized_RebuildToleratesAbsentWalAndShm()
    {
        string rootDir = NewNonExistentRoot();
        string dbPath = Path.Combine(rootDir, "canon.db");
        FakeRelationalStoreFileSystem fakeFs = new();
        fakeFs.AddExistingFile(dbPath);
        bool rebuildCallbackInvoked = false;

        ScriptedStoreDatabase database = new(dbPath, fakeFs);
        TestStore store = new(
            database,
            fakeFs,
            onRebuiltFromOlderSchema: () => rebuildCallbackInvoked = true);
        database.EnqueueResponse("store_state");
        database.EnqueueResponse("24\t5");

        store.EnsureInitialized();

        Assert.True(rebuildCallbackInvoked);
        Assert.True(store.RebuiltFromOlderSchema);
        Assert.Equal(
            [Path.GetFullPath(dbPath), Path.GetFullPath(dbPath + "-wal"), Path.GetFullPath(dbPath + "-shm")],
            fakeFs.DeletedFiles);
        Assert.False(Directory.Exists(rootDir));
    }

    [Fact]
    public void EnsureInitialized_CurrentV26Store_OpensWithoutDeletingOrReingesting()
    {
        string rootDir = NewNonExistentRoot();
        string dbPath = Path.Combine(rootDir, "canon.db");
        FakeRelationalStoreFileSystem fakeFs = FakeRelationalStoreFileSystem.WithDatabaseSet(dbPath);
        List<string> logs = [];
        bool rebuildCallbackInvoked = false;

        ScriptedStoreDatabase database = new(dbPath, fakeFs);
        TestStore store = new(
            database,
            fakeFs,
            onRebuiltFromOlderSchema: () => rebuildCallbackInvoked = true,
            log: logs.Add);
        database.EnqueueResponse("store_state");
        database.EnqueueResponse($"{RelationalStoreVersions.SchemaVersion.ToString(CultureInfo.InvariantCulture)}\t{RelationalStoreVersions.DetectorVersion.ToString(CultureInfo.InvariantCulture)}");
        database.EnqueueResponse(string.Empty);
        database.EnqueueResponse(string.Empty);

        store.EnsureInitialized();

        Assert.Empty(fakeFs.DeletedFiles);
        Assert.False(rebuildCallbackInvoked);
        Assert.False(store.RebuiltFromOlderSchema);
        Assert.Null(store.RebuiltFromSchemaVersion);
        Assert.Null(store.LastRebuildInfo);
        Assert.False(store.TryTakePendingRebuildReingest());
        Assert.Empty(logs);
        Assert.True(fakeFs.FileExists(dbPath));
        Assert.False(Directory.Exists(rootDir));
    }

    [Theory]
    [InlineData("store_state", "0\t5")]
    [InlineData("metadata", "0")]
    public void EnsureInitialized_InvalidSchemaVersionStillThrows_WithoutDeletingFiles(
        string discoveredTable,
        string versionQueryResponse)
    {
        string rootDir = NewNonExistentRoot();
        string dbPath = Path.Combine(rootDir, "canon.db");
        FakeRelationalStoreFileSystem fakeFs = FakeRelationalStoreFileSystem.WithDatabaseSet(dbPath);
        bool rebuildCallbackInvoked = false;

        ScriptedStoreDatabase database = new(dbPath, fakeFs);
        TestStore store = new(
            database,
            fakeFs,
            onRebuiltFromOlderSchema: () => rebuildCallbackInvoked = true);
        database.EnqueueResponse(discoveredTable);
        database.EnqueueResponse(versionQueryResponse);

        Assert.Throws<InvalidOperationException>(() => store.EnsureInitialized());

        Assert.Empty(fakeFs.DeletedFiles);
        Assert.False(rebuildCallbackInvoked);
        Assert.False(store.RebuiltFromOlderSchema);
        Assert.Null(store.LastRebuildInfo);
        Assert.False(Directory.Exists(rootDir));
    }

    [Fact]
    public void EnsureInitialized_RebuildLogsToConsoleErrorByDefaultPerD15()
    {
        string rootDir = NewNonExistentRoot();
        string dbPath = Path.Combine(rootDir, "canon.db");
        FakeRelationalStoreFileSystem fakeFs = FakeRelationalStoreFileSystem.WithDatabaseSet(dbPath);

        // D15: the store's diagnostic log defaults to Console.Error, so a destructive rebuild is
        // never silent even when no host or test supplies a logger. The capture is installed
        // before the store is constructed because the default binds the Console.Error instance it
        // finds at construction time — a swap made afterwards cannot intercept its writes.
        using StringWriter captured = new();
        TextWriter originalError = Console.Error;
        Console.SetError(captured);
        try
        {
            ScriptedStoreDatabase database = new(dbPath, fakeFs);
            TestStore store = new(
                database,
                fakeFs);
            database.EnqueueResponse("store_state");
            database.EnqueueResponse("24\t5");
            database.EnqueueResponse(string.Empty);
            database.EnqueueResponse(string.Empty);

            store.EnsureInitialized();

            Assert.True(store.RebuiltFromOlderSchema);
        }
        finally
        {
            Console.SetError(originalError);
        }

        string logged = captured.ToString();
        Assert.Contains("Deleted incompatible relational store", logged, StringComparison.Ordinal);
        Assert.Contains("schema version 24", logged, StringComparison.Ordinal);
        Assert.Contains(
            $"schema version {RelationalStoreVersions.SchemaVersion.ToString(CultureInfo.InvariantCulture)}",
            logged,
            StringComparison.Ordinal);
        Assert.Contains("re-ingest", logged, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertZeroDataRowReads(ScriptedStoreDatabase database)
    {
        foreach (string sql in database.ExecutedSql)
        {
            if (!sql.Contains("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Assert.DoesNotContain("FROM records", sql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("FROM session", sql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("FROM settings", sql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("operator_setting", sql, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string NewNonExistentRoot() =>
        Path.Combine(Path.GetTempPath(), $"kyberdash-t52-rebuild-{Guid.NewGuid():N}");

    private static string NormalizeLineEndings(string sql) =>
        sql.Replace("\r\n", "\n", StringComparison.Ordinal);

    [StoreSql("SELECT 'write';\n")]
    private sealed record Write : IStoreStatement;

    [StoreSql("SELECT 'callback';\n")]
    private sealed record WriteFromCallback : IStoreStatement;
}

/// <summary>
/// Runs the tests that replace <see cref="Console.Error"/> with no other test alongside: a store built
/// meanwhile would bind the replacement and fail when it logs after the replacement is disposed.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ConsoleErrorStatics
{
    /// <summary>Collection name.</summary>
    public const string Name = "Console.Error statics";
}
