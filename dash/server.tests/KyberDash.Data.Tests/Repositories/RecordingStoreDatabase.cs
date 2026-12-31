using System.Globalization;
using KyberDash.Core.Repositories;
using KyberDash.Core.Resilience;
using KyberDash.Data.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>
/// A real <see cref="SqliteStoreDatabase"/> that records what the store asks of it, so a test can assert
/// which statements a code path issued and how each read is scoped.
/// </summary>
/// <param name="databasePath">Database file path.</param>
public sealed class RecordingStoreDatabase(string databasePath) : IStoreDatabase
{
    private readonly SqliteStoreDatabase inner = new(
        databasePath,
        new SqliteCircuitBreaker(),
        PhysicalRelationalStoreFileSystem.Instance);

    private readonly List<string> executedSql = [];
    private readonly List<string> executedReads = [];

    /// <inheritdoc />
    public string DatabasePath => inner.DatabasePath;

    /// <inheritdoc />
    public event EventHandler? FileReplaced
    {
        add => inner.FileReplaced += value;
        remove => inner.FileReplaced -= value;
    }

    /// <inheritdoc />
    public void AnnounceFileReplaced() => inner.AnnounceFileReplaced();

    /// <summary>Every read and transactional statement as sent, parameter markers in place.</summary>
    public IReadOnlyList<string> ExecutedSql => executedSql;

    /// <summary>Every read, each bound parameter rendered as a SQL literal.</summary>
    public IReadOnlyList<string> ExecutedReads => executedReads;

    /// <summary>Opens an initialized store over this database.</summary>
    /// <returns>The store.</returns>
    public TestStore OpenStore()
    {
        TestStore store = new(this, PhysicalRelationalStoreFileSystem.Instance);
        store.EnsureInitialized();
        return store;
    }

    /// <summary>Clears what was recorded.</summary>
    public void ClearRecordedSql()
    {
        executedSql.Clear();
        executedReads.Clear();
    }

    /// <summary>Counts the free pages only a vacuum reclaims.</summary>
    /// <returns>The page count.</returns>
    public long FreelistPageCount() =>
        inner.QueryRows(
            "PRAGMA freelist_count;\n",
            new Dictionary<string, object?>(StringComparer.Ordinal),
            static reader => reader.GetInt64(reader.GetOrdinal("freelist_count")))[0];

    /// <inheritdoc />
    public IReadOnlyList<T> QueryRows<T>(
        string sql,
        IReadOnlyDictionary<string, object?> parameters,
        Func<SqliteDataReader, T> map)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        executedSql.Add(sql);
        executedReads.Add(RenderParameters(sql, parameters));
        return inner.QueryRows(sql, parameters, map);
    }

    /// <inheritdoc />
    public void ExecuteStatements(IReadOnlyList<SqlStatement> statements)
    {
        ArgumentNullException.ThrowIfNull(statements);
        executedSql.AddRange(statements.Select(static statement => statement.Sql));
        inner.ExecuteStatements(statements);
    }

    /// <inheritdoc />
    public void ExecuteStatementsWithoutTransaction(IReadOnlyList<SqlStatement> statements) =>
        inner.ExecuteStatementsWithoutTransaction(statements);

    private static string RenderParameters(string sql, IReadOnlyDictionary<string, object?> parameters)
    {
        string rendered = sql;
        foreach (KeyValuePair<string, object?> parameter in parameters.OrderByDescending(static parameter => parameter.Key.Length))
        {
            rendered = rendered.Replace(parameter.Key, RenderLiteral(parameter.Value), StringComparison.Ordinal);
        }

        return rendered;
    }

    private static string RenderLiteral(object? value) => value switch
    {
        null => "NULL",
        string text => "'" + text.Replace("'", "''", StringComparison.Ordinal) + "'",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "NULL",
    };
}
