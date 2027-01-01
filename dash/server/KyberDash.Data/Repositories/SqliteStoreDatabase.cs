using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using KyberDash.Core.Resilience;
using KyberDash.Data.Repositories.Statements;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories;

/// <summary>
/// The store's SQLite file: takes a pooled connection per operation, applies the per-connection settings,
/// retries while the file is busy, and fails fast through the circuit breaker when it keeps failing.
/// </summary>
/// <remarks>
/// A pooled connection keeps its file open, and a deleted file stays writable to whoever has it open. Each
/// operation, and each retry, therefore checks that the file is still the one the pool was opened on, and raises
/// <see cref="FileReplaced"/> when it is not; the handler empties the pool.
/// </remarks>
internal sealed class SqliteStoreDatabase : IStoreDatabase
{
    /// <summary>Maximum retained WAL journal size in bytes after checkpoint (32 MiB).</summary>
    public const int WalSizeLimitBytes = 32 * 1024 * 1024;

    private const int SqliteBusyResultCode = 5;
    private const int SqliteLockedResultCode = 6;
    private const int BusyTimeoutMilliseconds = 5000;
    private const int BusyAttempts = 3;
    private const int BatchTimeoutSeconds = 120;

    private readonly ICircuitBreaker circuitBreaker;
    private readonly IRelationalStoreFileSystem fileSystem;
    private readonly string connectionString;
    private readonly Lock fileGate = new();
    private DateTime? pooledFileCreatedAt;

    /// <summary>Creates the database access for one file; nothing is opened until the first operation.</summary>
    /// <param name="databasePath">Path to the SQLite database file, created when absent.</param>
    /// <param name="circuitBreaker">Circuit breaker guarding every operation.</param>
    /// <param name="fileSystem">Filesystem seam.</param>
    public SqliteStoreDatabase(
        string databasePath,
        ICircuitBreaker circuitBreaker,
        IRelationalStoreFileSystem fileSystem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentNullException.ThrowIfNull(circuitBreaker);
        ArgumentNullException.ThrowIfNull(fileSystem);
        DatabasePath = Path.GetFullPath(databasePath);
        this.circuitBreaker = circuitBreaker;
        this.fileSystem = fileSystem;
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = PoolsConnections,
            DefaultTimeout = BusyTimeoutMilliseconds / 1000,
        }.ToString();
        FileReplaced += (_, _) => CloseIdleConnections();
    }

    /// <inheritdoc />
    public event EventHandler? FileReplaced;

    /// <inheritdoc />
    public string DatabasePath { get; }

    /// <summary>
    /// Whether connections are pooled. Windows refuses to delete an open file, so there a running server's
    /// idle connections would stop a newer build from replacing an older store.
    /// </summary>
    internal static bool PoolsConnections { get; } = !OperatingSystem.IsWindows();

    /// <summary>
    /// Settings SQLite keeps per connection rather than in the file, so every connection applies them
    /// before its statements run.
    /// </summary>
    internal static IReadOnlyList<IStoreStatement> ConnectionPragmas { get; } =
    [
        new SetNormalSynchronous(),
        new LimitJournalSize(),
    ];

    /// <inheritdoc />
    public IReadOnlyList<T> QueryRows<T>(IStoreStatement statement, Func<SqliteDataReader, T> map)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(map);
        PrepareFile();
        return circuitBreaker.Execute(() => QueryCore(statement, map));
    }

    /// <inheritdoc />
    public int ExecuteStatements(IReadOnlyList<IStoreStatement> statements)
    {
        ArgumentNullException.ThrowIfNull(statements);
        PrepareFile();
        return circuitBreaker.Execute(() => ExecuteStatementsCore(statements));
    }

    /// <inheritdoc />
    public void ExecuteStatementsWithoutTransaction(IReadOnlyList<IStoreStatement> statements)
    {
        ArgumentNullException.ThrowIfNull(statements);
        PrepareFile();
        circuitBreaker.Execute(() => ExecuteStatementsWithoutTransactionCore(statements));
    }

    /// <inheritdoc />
    public void AnnounceFileReplaced() => FileReplaced?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Raises <see cref="FileReplaced"/> when the file is not the one the last operation used, and creates
    /// the parent directory before SQLite creates a missing file in it.
    /// </summary>
    private void PrepareFile()
    {
        DateTime? createdAt = fileSystem.FileCreatedAtUtc(DatabasePath);
        bool replaced;
        lock (fileGate)
        {
            replaced = pooledFileCreatedAt is not null && pooledFileCreatedAt != createdAt;
            pooledFileCreatedAt = createdAt;
        }

        if (replaced)
        {
            AnnounceFileReplaced();
        }

        if (createdAt is not null)
        {
            return;
        }

        string? directory = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            fileSystem.CreateDirectory(directory);
        }
    }

    private void ExecuteStatementsWithoutTransactionCore(IReadOnlyList<IStoreStatement> statements)
    {
        SqliteProvider.EnsureInitialized();
        ExecuteWithRetry(connection =>
        {
            foreach (IStoreStatement statement in statements)
            {
                ExecuteCommand(connection, statement);
            }

            return true;
        });
    }

    private int ExecuteStatementsCore(IReadOnlyList<IStoreStatement> statements)
    {
        SqliteProvider.EnsureInitialized();
        return ExecuteWithRetry(connection =>
        {
            int changedRows = 0;
            ExecuteInTransaction(connection, () =>
            {
                foreach (IStoreStatement statement in statements)
                {
                    // -1 stands for a statement that returns rows, such as a SELECT.
                    changedRows += Math.Max(0, ExecuteCommand(connection, statement));
                }
            });
            return changedRows;
        });
    }

    private IReadOnlyList<T> QueryCore<T>(IStoreStatement statement, Func<SqliteDataReader, T> map)
    {
        SqliteProvider.EnsureInitialized();
        return ExecuteWithRetry(connection =>
        {
            using SqliteCommand command = CreateCommand(connection, statement);
            using SqliteDataReader reader = command.ExecuteReader();
            List<T> rows = [];
            while (reader.Read())
            {
                rows.Add(map(reader));
            }
            return (IReadOnlyList<T>)rows;
        });
    }

    private void CloseIdleConnections()
    {
        using SqliteConnection connection = new(connectionString);
        SqliteConnection.ClearPool(connection);
    }

    private T ExecuteWithRetry<T>(Func<SqliteConnection, T> operation)
    {
        for (int attempt = 1; attempt <= BusyAttempts; attempt++)
        {
            try
            {
                using SqliteConnection connection = new(connectionString);
                connection.Open();
                foreach (IStoreStatement pragma in ConnectionPragmas)
                {
                    ExecuteCommand(connection, pragma);
                }

                return operation(connection);
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode is SqliteBusyResultCode or SqliteLockedResultCode)
            {
                if (attempt < BusyAttempts)
                {
                    Thread.Sleep(50 * attempt);
                    PrepareFile();
                    continue;
                }
                throw new SqliteExecutionException($"sqlite3 error {ex.SqliteErrorCode}: {ex.Message}", ex.SqliteErrorCode, ex.Message);
            }
            catch (SqliteException ex)
            {
                throw new SqliteExecutionException($"sqlite3 error {ex.SqliteErrorCode}: {ex.Message}", ex.SqliteErrorCode, ex.Message);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new SqliteExecutionException($"Database access error: {ex.Message}", ex);
            }
        }

        throw new SqliteExecutionException("The canonical store operation did not complete.");
    }

    private static void ExecuteInTransaction(SqliteConnection connection, Action body)
    {
        ExecuteCommand(connection, new EnforceForeignKeys());
        ExecuteCommand(connection, new BeginWrite());
        bool committed = false;
        try
        {
            body();
            ExecuteCommand(connection, new CommitWrite());
            committed = true;
        }
        finally
        {
            if (!committed)
            {
                Rollback(connection);
            }
        }
    }

    private static void Rollback(SqliteConnection connection)
    {
        try
        {
            ExecuteCommand(connection, new RollBackWrite());
        }
        // slopwatch-ignore: SW003 rollback failure is ignored because original transaction failure is what matters
        catch (SqliteException)
        {
            // The original failure is the one that matters. The transaction may still be open, so the
            // connection must close instead of going back to the pool.
            SqliteConnection.ClearPool(connection);
        }
    }

    // slopwatch-ignore: SW002 CA2100 cannot see where the text comes from; ADR 0100 names each source
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The text is a statement type's constant, or generated from the schema catalog. Values are bound as parameters.")]
    private static SqliteCommand CreateCommand(SqliteConnection connection, IStoreStatement statement)
    {
        SqliteCommand command = connection.CreateCommand();
        try
        {
            command.CommandText = StoreStatementText.Of(statement);
            command.CommandTimeout = BatchTimeoutSeconds;
            statement.Bind(command.Parameters);
            return command;
        }
        catch
        {
            command.Dispose();
            throw;
        }
    }

    private static int ExecuteCommand(SqliteConnection connection, IStoreStatement statement)
    {
        using SqliteCommand command = CreateCommand(connection, statement);
        return command.ExecuteNonQuery();
    }
}
