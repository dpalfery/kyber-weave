using KyberDash.Application.Tests.Fakes;
using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using KyberDash.Core.Resilience;
using KyberDash.Data.Repositories;
using KyberDash.Data.Repositories.Statements;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>
/// Verifies that <see cref="SqliteStoreDatabase"/> reuses its connection and gives it up when the file
/// behind it is replaced. A temporary table lives as long as the connection that made it, so whether it is
/// still there tells whether the connection was reused.
/// </summary>
public sealed class StoreConnectionPoolTests : IDisposable
{
    private readonly string directory;
    private readonly string databasePath;
    private readonly SqliteStoreDatabase database;

    /// <summary>Creates a store file with one table and marks the connection that made it.</summary>
    public StoreConnectionPoolTests()
    {
        directory = Path.Combine(Path.GetTempPath(), "kyberdash-pool-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        databasePath = Path.Combine(directory, "store.db");
        database = new SqliteStoreDatabase(databasePath, new SqliteCircuitBreaker(), PhysicalRelationalStoreFileSystem.Instance);
        database.ExecuteStatementsWithoutTransaction([new UseWriteAheadLog()]);
        database.ExecuteStatements(
        [
            new CreateRows(),
            new MarkConnection(),
        ]);
    }

    /// <summary>Closes the pooled connections and deletes the store.</summary>
    public void Dispose()
    {
        database.AnnounceFileReplaced();
        Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public void Operations_ReuseOneConnection_AndItKeepsItsSettings()
    {
        SkipWithoutPooling();

        Assert.True(ConnectionWasReused());
        Assert.Equal(1, Scalar(new ReadSynchronous()));
        Assert.Equal(SqliteStoreDatabase.WalSizeLimitBytes, Scalar(new ReadJournalSizeLimit()));
    }

    [Fact]
    public void AnnounceFileReplaced_ClosesTheIdleConnection()
    {
        SkipWithoutPooling();

        database.AnnounceFileReplaced();

        Assert.False(ConnectionWasReused());
    }

    [Fact]
    public void AnnounceFileReplaced_DuringARead_ClosesThatConnectionAfterIt()
    {
        SkipWithoutPooling();

        IReadOnlyList<long> rows = database.QueryRows(new SelectSeven(), reader =>
        {
            database.AnnounceFileReplaced();
            return reader.GetInt64(0);
        });

        Assert.Equal([7L], rows);
        Assert.False(ConnectionWasReused());
    }

    [Fact]
    public void Write_AfterAnotherProcessReplacedTheFile_GoesToTheNewFile()
    {
        SkipWithoutPooling();
        int raised = 0;
        database.FileReplaced += (_, _) => raised++;
        ReplaceFileFromOutside();

        database.ExecuteStatements([new InsertFortyTwo()]);

        using SqliteConnection reader = OpenFromOutside();
        using SqliteCommand sum = reader.CreateCommand();
        sum.CommandText = "SELECT SUM(id) FROM x;";
        Assert.Equal(83L, sum.ExecuteScalar());
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Retry_AfterAnotherProcessReplacedTheFile_ReadsTheNewFile()
    {
        SkipWithoutPooling();
        database.ExecuteStatements([new InsertOne()]);
        int attempts = 0;

        IReadOnlyList<long> rows = database.QueryRows(new SelectIds(), reader =>
        {
            if (++attempts == 1)
            {
                ReplaceFileFromOutside();
                throw new SqliteException("database is locked", 5);
            }

            return reader.GetInt64(0);
        });

        Assert.Equal([41L], rows);
    }

    [Fact]
    public void AFileCreatedAgain_IsAnnouncedOnce()
    {
        FakeRelationalStoreFileSystem files = new();
        SqliteStoreDatabase watched = new(Path.Combine(directory, "watched.db"), new SqliteCircuitBreaker(), files);
        files.AddExistingFile(watched.DatabasePath);
        int raised = 0;
        watched.FileReplaced += (_, _) => raised++;
        void Read() => _ = watched.QueryRows(new SelectOne(), static reader => reader.GetInt64(0));

        Read();
        files.AddExistingFile(watched.DatabasePath);
        Read();
        Assert.Equal(0, raised);

        files.DeleteFile(watched.DatabasePath);
        files.AddExistingFile(watched.DatabasePath);
        Read();
        Read();
        Assert.Equal(1, raised);
        watched.AnnounceFileReplaced();
    }

    [Fact]
    public void FailedRollback_DoesNotReturnTheConnectionToThePool()
    {
        SkipWithoutPooling();

        Assert.Throws<SqliteExecutionException>(() => database.ExecuteStatements(
        [
            new EndTransactionEarly(),
            new InsertIntoMissingTable(),
        ]));

        Assert.False(ConnectionWasReused());
    }

    private void ReplaceFileFromOutside()
    {
        foreach (string suffix in (string[])["", "-wal", "-shm"])
        {
            File.Delete(databasePath + suffix);
        }

        using SqliteConnection other = OpenFromOutside();
        using SqliteCommand create = other.CreateCommand();
        create.CommandText = "CREATE TABLE x (id INTEGER PRIMARY KEY); INSERT INTO x (id) VALUES (41);";
        create.ExecuteNonQuery();
    }

    private static void SkipWithoutPooling()
    {
        if (!SqliteStoreDatabase.PoolsConnections)
        {
            Assert.Skip("Windows refuses to delete an open file, so the store does not pool there.");
        }
    }

    private bool ConnectionWasReused() =>
        Scalar(new CountMarkers()) == 1;

    private long Scalar(IStoreStatement statement) => database.QueryRows(statement, static reader => reader.GetInt64(0))[0];

    private SqliteConnection OpenFromOutside()
    {
        SqliteConnection connection = new(
            new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    [StoreSql("CREATE TABLE x (id INTEGER PRIMARY KEY);")]
    private sealed record CreateRows : IStoreStatement;

    [StoreSql("CREATE TEMP TABLE marker (id INTEGER);")]
    private sealed record MarkConnection : IStoreStatement;

    [StoreSql("INSERT INTO x (id) VALUES (42);")]
    private sealed record InsertFortyTwo : IStoreStatement;

    [StoreSql("INSERT INTO x (id) VALUES (1);")]
    private sealed record InsertOne : IStoreStatement;

    [StoreSql("COMMIT;")]
    private sealed record EndTransactionEarly : IStoreStatement;

    [StoreSql("INSERT INTO missing_table (id) VALUES (1);")]
    private sealed record InsertIntoMissingTable : IStoreStatement;

    [StoreSql("SELECT 7;")]
    private sealed record SelectSeven : IStoreStatement;

    [StoreSql("SELECT id FROM x;")]
    private sealed record SelectIds : IStoreStatement;

    [StoreSql("SELECT 1;")]
    private sealed record SelectOne : IStoreStatement;

    [StoreSql("PRAGMA synchronous;")]
    private sealed record ReadSynchronous : IStoreStatement;

    [StoreSql("PRAGMA journal_size_limit;")]
    private sealed record ReadJournalSizeLimit : IStoreStatement;

    [StoreSql("SELECT COUNT(*) FROM sqlite_temp_master WHERE name = 'marker';")]
    private sealed record CountMarkers : IStoreStatement;
}
