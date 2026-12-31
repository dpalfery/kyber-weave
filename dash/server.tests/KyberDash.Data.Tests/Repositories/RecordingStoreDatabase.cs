using System.Globalization;
using System.Text.RegularExpressions;
using KyberDash.Core.Repositories;
using KyberDash.Core.Resilience;
using KyberDash.Data.Repositories;
using KyberDash.Data.Repositories.Statements;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>
/// A real <see cref="SqliteStoreDatabase"/> that records what the store asks of it, so a test can assert
/// which statements a code path issued and how each read is scoped.
/// </summary>
/// <param name="databasePath">Database file path.</param>
public sealed partial class RecordingStoreDatabase(string databasePath) : IStoreDatabase
{
    private readonly SqliteStoreDatabase inner = new(
        databasePath,
        new SqliteCircuitBreaker(),
        PhysicalRelationalStoreFileSystem.Instance);

    private readonly List<string> executedSql = [];
    private readonly List<string> executedReads = [];
    private readonly Dictionary<string, IStoreStatement> statements = new(StringComparer.Ordinal);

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
        inner.QueryRows(new CountFreePages(), static reader => reader.GetInt64(reader.GetOrdinal("freelist_count")))[0];

    /// <summary>Whether a recorded read binds a key, on its own or in a JSON array of keys.</summary>
    /// <param name="read">One of <see cref="ExecutedReads"/>.</param>
    /// <param name="key">Key to look for; it holds no character JSON escapes.</param>
    /// <returns><see langword="true"/> when the read binds the key.</returns>
    public static bool BindsKey(string read, string key)
    {
        ArgumentNullException.ThrowIfNull(read);
        return read.Contains(RenderLiteral(key), StringComparison.Ordinal) || read.Contains($"\"{key}\"", StringComparison.Ordinal);
    }

    /// <summary>Lists the steps of a recorded read that go through a whole table or index of the store.</summary>
    /// <param name="read">One of <see cref="ExecutedReads"/>.</param>
    /// <returns>The scan steps, without those over the read's own keys or a row of constants.</returns>
    public IReadOnlyList<string> StoreScansOf(string read) =>
    [
        .. PlanOf(read).Where(static step =>
            step.StartsWith("SCAN ", StringComparison.Ordinal)
            && !step.StartsWith("SCAN json_each ", StringComparison.Ordinal)
            && !step.Equals("SCAN CONSTANT ROW", StringComparison.Ordinal)),
    ];

    /// <summary>
    /// Asks SQLite how it runs a recorded read. The statement is planned with its parameters bound, the way the
    /// store runs it: SQLite plans a literal differently.
    /// </summary>
    /// <param name="read">One of <see cref="ExecutedReads"/>.</param>
    /// <returns>The steps of the query plan.</returns>
    // slopwatch-ignore: SW002 CA2100 suppressed because the text is a statement this database recorded in a test
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test explains a statement it recorded.")]
    public IReadOnlyList<string> PlanOf(string read)
    {
        SqliteProvider.EnsureInitialized();
        using SqliteConnection connection = new(
            new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        IStoreStatement statement = statements[read];
        command.CommandText = ExplainTextOf(statement);
        statement.Bind(command.Parameters);
        using SqliteDataReader reader = command.ExecuteReader();
        List<string> steps = [];
        while (reader.Read())
        {
            steps.Add(reader.GetString(reader.GetOrdinal("detail")));
        }

        return steps;
    }

    /// <inheritdoc />
    public IReadOnlyList<T> QueryRows<T>(IStoreStatement statement, Func<SqliteDataReader, T> map)
    {
        ArgumentNullException.ThrowIfNull(statement);
        executedSql.Add(StoreStatementText.Of(statement));
        string read = Render(statement);
        executedReads.Add(read);
        statements[read] = statement;
        return inner.QueryRows(statement, map);
    }

    /// <inheritdoc />
    public void ExecuteStatements(IReadOnlyList<IStoreStatement> statements)
    {
        ArgumentNullException.ThrowIfNull(statements);
        executedSql.AddRange(statements.Select(StoreStatementText.Of));
        inner.ExecuteStatements(statements);
    }

    /// <inheritdoc />
    public void ExecuteStatementsWithoutTransaction(IReadOnlyList<IStoreStatement> statements) =>
        inner.ExecuteStatementsWithoutTransaction(statements);

    private static string Render(IStoreStatement statement)
    {
        Dictionary<string, object?> values = StatementParameters.Of(statement).ToDictionary(StringComparer.Ordinal);
        return ParameterMarker().Replace(
            StoreStatementText.Of(statement),
            marker => values.TryGetValue(marker.Value, out object? value) ? RenderLiteral(value) : marker.Value);
    }

    private static string ExplainTextOf(IStoreStatement statement) => $"EXPLAIN QUERY PLAN {StoreStatementText.Of(statement)}";

    [GeneratedRegex(@"\$[A-Za-z_]\w*")]
    private static partial Regex ParameterMarker();

    private static string RenderLiteral(object? value) => value switch
    {
        null => "NULL",
        string text => "'" + text.Replace("'", "''", StringComparison.Ordinal) + "'",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "NULL",
    };

    [StoreSql("PRAGMA freelist_count;\n")]
    private sealed record CountFreePages : IStoreStatement;
}
