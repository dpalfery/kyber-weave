using System.Globalization;
using System.Text;
using KyberDash.Contracts.Services;
using KyberDash.Core.Repositories;
using KyberDash.Core.Resilience;
using KyberDash.Data.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>
/// A <see cref="SqliteRelationalStore"/> that opens no database: it records the SQL it is asked to
/// run and answers reads from queued text rows.
/// </summary>
public class ScriptRecordingSqliteRelationalStore : SqliteRelationalStore
{
    private readonly List<string> executedSql = [];
    private readonly Queue<string> queuedResponses = new();

    /// <summary>Creates a store from dashboard options.</summary>
    public ScriptRecordingSqliteRelationalStore(
        DashOptions options,
        ICircuitBreaker circuitBreaker,
        IRelationalStoreFileSystem fileSystem,
        Action? onRebuiltFromOlderSchema = null,
        Action<string>? log = null)
        : base(options, circuitBreaker, fileSystem, onRebuiltFromOlderSchema, log)
    {
    }

    /// <summary>Creates a store for a database path.</summary>
    public ScriptRecordingSqliteRelationalStore(
        string databasePath,
        ICircuitBreaker circuitBreaker,
        bool initialize,
        IRelationalStoreFileSystem fileSystem,
        Action? onRebuiltFromOlderSchema = null,
        Action<string>? log = null)
        : base(databasePath, circuitBreaker, initialize, fileSystem, onRebuiltFromOlderSchema, log)
    {
    }

    /// <summary>The settings applied to every connection.</summary>
    public IReadOnlyList<SqlStatement> PragmasPerConnection => ConnectionPragmas;

    /// <summary>Every read and script since <see cref="ClearRecordedSql"/> was last called.</summary>
    public IReadOnlyList<string> ExecutedSql => executedSql;

    /// <summary>Queues the single text row the next non-<c>PRAGMA</c> read answers with; empty means no row.</summary>
    /// <param name="response">Row text.</param>
    public void EnqueueResponse(string response) => queuedResponses.Enqueue(response);

    /// <summary>Clears the recorded SQL.</summary>
    public void ClearRecordedSql() => executedSql.Clear();

    /// <inheritdoc />
    protected override IReadOnlyList<T> QueryRows<T>(
        string sql,
        IReadOnlyDictionary<string, object?> parameters,
        Func<SqliteDataReader, T> map)
    {
        executedSql.Add(sql);
        if (sql.Contains("PRAGMA", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        if (queuedResponses.Count > 0)
        {
            string response = queuedResponses.Dequeue();
            if (typeof(T) == typeof(string))
            {
                return response.Length == 0
                    ? []
                    : (IReadOnlyList<T>)(object)new List<string> { response };
            }
        }

        return [];
    }

    /// <inheritdoc />
    protected override void ExecuteStatements(IReadOnlyList<SqlStatement> statements)
    {
        if (!FileSystem.FileExists(DatabasePath))
        {
            EnsureDatabaseDirectory();
        }

        RecordScript("BEGIN IMMEDIATE;\n", statements, "COMMIT;\n");
    }

    /// <inheritdoc />
    protected override void ExecuteStatementsWithoutTransaction(IReadOnlyList<SqlStatement> statements) =>
        RecordScript(string.Empty, statements, string.Empty);

    /// <summary>Records the statements as one script, each parameter rendered as a SQL literal.</summary>
    /// <param name="prologue">Text before the statements.</param>
    /// <param name="statements">Statements to render.</param>
    /// <param name="epilogue">Text after the statements.</param>
    protected void RecordScript(string prologue, IReadOnlyList<SqlStatement> statements, string epilogue)
    {
        ArgumentNullException.ThrowIfNull(statements);
        StringBuilder script = new(prologue);
        foreach (SqlStatement statement in statements)
        {
            script.Append(RenderStatement(statement));
        }

        script.Append(epilogue);
        executedSql.Add(script.ToString());
    }

    private static string RenderStatement(SqlStatement statement)
    {
        string sql = statement.Sql;
        string[] names = [.. statement.Parameters.Keys];
        Array.Sort(names, static (left, right) => right.Length.CompareTo(left.Length));
        foreach (string name in names)
        {
            sql = sql.Replace(name, RenderParameterLiteral(statement.Parameters[name]), StringComparison.Ordinal);
        }

        return sql;
    }

    private static string RenderParameterLiteral(object? value) => value switch
    {
        null => "NULL",
        string text => $"X'{Convert.ToHexString(Encoding.UTF8.GetBytes(text))}' || ''",
        byte[] bytes => $"X'{Convert.ToHexString(bytes)}'",
        double real => real.ToString("G17", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "NULL",
    };
}
