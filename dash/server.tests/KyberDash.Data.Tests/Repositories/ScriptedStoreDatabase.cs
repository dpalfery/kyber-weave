using System.Globalization;
using System.Text;
using KyberDash.Core.Repositories;
using KyberDash.Data.Repositories;
using KyberDash.Data.Repositories.Statements;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>
/// A store database that opens no file: it records the SQL it is asked to run and answers reads from
/// queued replies.
/// </summary>
/// <param name="databasePath">Database file path to report.</param>
/// <param name="fileSystem">File system asked to create a missing parent directory, as the real database does.</param>
public sealed class ScriptedStoreDatabase(string databasePath, IRelationalStoreFileSystem fileSystem) : IStoreDatabase
{
    private readonly List<string> executedSql = [];
    private readonly Queue<string> responses = new();
    private readonly Queue<Exception> exceptions = new();
    private readonly Queue<Action<SqliteCommand>> rows = new();
    private (string Fragment, Exception Exception)? writeFailure;

    /// <inheritdoc />
    public string DatabasePath { get; } = Path.GetFullPath(databasePath);

    /// <inheritdoc />
    public event EventHandler? FileReplaced;

    /// <inheritdoc />
    public void AnnounceFileReplaced() => FileReplaced?.Invoke(this, EventArgs.Empty);

    /// <summary>Every read, and every write as one script with its parameters rendered as SQL literals.</summary>
    public IReadOnlyList<string> ExecutedSql => executedSql;

    /// <summary>Queues the single text row the next non-<c>PRAGMA</c> read answers with; empty means no row.</summary>
    /// <param name="response">Row text.</param>
    public void EnqueueResponse(string response) => responses.Enqueue(response);

    /// <summary>Queues a failure for the next read.</summary>
    /// <param name="exception">Exception to throw.</param>
    public void EnqueueException(Exception exception) => exceptions.Enqueue(exception);

    /// <summary>Queues one row that the next read maps with its own mapper.</summary>
    /// <param name="selectRow">Sets the command that selects the row's literal values.</param>
    public void EnqueueRow(Action<SqliteCommand> selectRow) => rows.Enqueue(selectRow);

    /// <summary>Fails every transactional write whose script contains <paramref name="fragment"/>.</summary>
    /// <param name="fragment">Text the failing script contains.</param>
    /// <param name="exception">Exception to throw.</param>
    public void FailWritesContaining(string fragment, Exception exception) => writeFailure = (fragment, exception);

    /// <summary>Clears the recorded SQL.</summary>
    public void ClearRecordedSql() => executedSql.Clear();

    /// <inheritdoc />
    public IReadOnlyList<T> QueryRows<T>(IStoreStatement statement, Func<SqliteDataReader, T> map)
    {
        ArgumentNullException.ThrowIfNull(map);
        string sql = StoreStatementText.Of(statement);
        executedSql.Add(sql);
        if (exceptions.TryDequeue(out Exception? exception))
        {
            throw exception;
        }

        if (sql.Contains("PRAGMA", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        if (rows.TryDequeue(out Action<SqliteCommand>? selectRow))
        {
            return [MapRow(selectRow, map)];
        }

        if (responses.TryDequeue(out string? response) && typeof(T) == typeof(string))
        {
            return response.Length == 0 ? [] : [(T)(object)response];
        }

        return [];
    }

    /// <inheritdoc />
    public void ExecuteStatements(IReadOnlyList<IStoreStatement> statements)
    {
        if (!fileSystem.FileExists(DatabasePath) && Path.GetDirectoryName(DatabasePath) is { Length: > 0 } directory)
        {
            fileSystem.CreateDirectory(directory);
        }

        RecordScript("PRAGMA foreign_keys = ON;\nBEGIN IMMEDIATE;\n", statements, "COMMIT;\n");
        if (writeFailure is { } failure && executedSql[^1].Contains(failure.Fragment, StringComparison.Ordinal))
        {
            throw failure.Exception;
        }
    }

    /// <inheritdoc />
    public void ExecuteStatementsWithoutTransaction(IReadOnlyList<IStoreStatement> statements) =>
        RecordScript(string.Empty, statements, string.Empty);

    private static T MapRow<T>(Action<SqliteCommand> selectRow, Func<SqliteDataReader, T> map)
    {
        SqliteProvider.EnsureInitialized();
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        selectRow(command);
        using SqliteDataReader reader = command.ExecuteReader();
        reader.Read();
        return map(reader);
    }

    private void RecordScript(string prologue, IReadOnlyList<IStoreStatement> statements, string epilogue)
    {
        ArgumentNullException.ThrowIfNull(statements);
        StringBuilder script = new(prologue);
        foreach (IStoreStatement statement in statements)
        {
            script.Append(RenderStatement(statement));
        }

        script.Append(epilogue);
        executedSql.Add(script.ToString());
    }

    private static string RenderStatement(IStoreStatement statement)
    {
        string sql = StoreStatementText.Of(statement);
        foreach ((string name, object? value) in StatementParameters.Of(statement))
        {
            sql = sql.Replace(name, RenderLiteral(value), StringComparison.Ordinal);
        }

        return sql;
    }

    private static string RenderLiteral(object? value) => value switch
    {
        null => "NULL",
        string text => $"X'{Convert.ToHexString(Encoding.UTF8.GetBytes(text))}' || ''",
        byte[] bytes => $"X'{Convert.ToHexString(bytes)}'",
        double real => real.ToString("G17", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "NULL",
    };
}
