using System.Globalization;
using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using KyberDash.Core.Resilience;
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
    internal static IReadOnlyList<SqlStatement> ConnectionPragmas { get; } =
    [
        SqlStatement.Of("PRAGMA synchronous = NORMAL;\n"),
        SqlStatement.Of($"PRAGMA journal_size_limit = {WalSizeLimitBytes.ToString(CultureInfo.InvariantCulture)};\n"),
    ];

    /// <inheritdoc />
    public IReadOnlyList<T> QueryRows<T>(
        string sql,
        IReadOnlyDictionary<string, object?> parameters,
        Func<SqliteDataReader, T> map)
    {
        ArgumentNullException.ThrowIfNull(sql);
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(map);
        PrepareFile();
        return circuitBreaker.Execute(() => QueryCore(sql, parameters, map));
    }

    /// <inheritdoc />
    public void ExecuteStatements(IReadOnlyList<SqlStatement> statements)
    {
        ArgumentNullException.ThrowIfNull(statements);
        PrepareFile();
        circuitBreaker.Execute(() => ExecuteStatementsCore(statements));
    }

    /// <inheritdoc />
    public void ExecuteStatementsWithoutTransaction(IReadOnlyList<SqlStatement> statements)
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

    private void ExecuteStatementsWithoutTransactionCore(IReadOnlyList<SqlStatement> statements)
    {
        SqliteProvider.EnsureInitialized();
        ExecuteWithRetry(connection =>
        {
            foreach (SqlStatement statement in statements)
            {
                ExecuteCommand(connection, statement.Sql, statement.Parameters);
            }

            return true;
        });
    }

    private void ExecuteStatementsCore(IReadOnlyList<SqlStatement> statements)
    {
        SqliteProvider.EnsureInitialized();
        ExecuteWithRetry(connection =>
        {
            ExecuteInTransaction(connection, () =>
            {
                foreach (SqlStatement statement in statements)
                {
                    ExecuteCommand(connection, statement.Sql, statement.Parameters);
                }
            });
            return true;
        });
    }

    private IReadOnlyList<T> QueryCore<T>(
        string sql,
        IReadOnlyDictionary<string, object?> parameters,
        Func<SqliteDataReader, T> map)
    {
        SqliteProvider.EnsureInitialized();
        return ExecuteWithRetry(connection =>
        {
            using SqliteCommand command = CreateCommand(connection, sql);
            command.CommandTimeout = BatchTimeoutSeconds;
            BindParameters(command, parameters);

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
                foreach (SqlStatement pragma in ConnectionPragmas)
                {
                    ExecuteCommand(connection, pragma.Sql, pragma.Parameters);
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
        ExecuteCommand(connection, "PRAGMA foreign_keys = ON;", null);
        ExecuteCommand(connection, "BEGIN IMMEDIATE;", null);
        bool committed = false;
        try
        {
            body();
            ExecuteCommand(connection, "COMMIT;", null);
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
            ExecuteCommand(connection, "ROLLBACK;", null);
        }
        // slopwatch-ignore: SW003 rollback failure is ignored because original transaction failure is what matters
        catch (SqliteException)
        {
            // The original failure is the one that matters. The transaction may still be open, so the
            // connection must close instead of going back to the pool.
            SqliteConnection.ClearPool(connection);
        }
    }

    // slopwatch-ignore: SW002 CA2100 suppressed because SQL is parameterized or literal-escaped internally
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Internal engine executes parameterized and literal-escaped SQL scripts.")]
    private static SqliteCommand CreateCommand(SqliteConnection connection, string sql)
    {
        SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql; // nosemgrep: csharp.lang.security.sqli.csharp-sqli.csharp-sqli
        return command;
    }

    private static void ExecuteCommand(
        SqliteConnection connection,
        string sql,
        IReadOnlyDictionary<string, object?>? parameters)
    {
        using SqliteCommand command = CreateCommand(connection, sql);
        command.CommandTimeout = BatchTimeoutSeconds;
        BindParameters(command, parameters);
        command.ExecuteNonQuery();
    }

    private static void BindParameters(
        SqliteCommand command,
        IReadOnlyDictionary<string, object?>? parameters)
    {
        if (parameters is null)
        {
            return;
        }

        foreach (KeyValuePair<string, object?> parameter in parameters)
        {
            command.Parameters.AddWithValue(parameter.Key, parameter.Value ?? DBNull.Value);
        }
    }
}
