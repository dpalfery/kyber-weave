using KyberDash.Core.Repositories;
using KyberDash.Domain.Schema;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>
/// Reads one table of the schema catalog for one session. Table and column names cannot be parameters, so it
/// takes catalog definitions, never text, and refuses one the catalog does not hold.
/// </summary>
internal sealed class StoredTableStatement : IStoreStatement
{
    private readonly string sessionKey;
    private readonly (int Limit, int Offset)? page;

    private StoredTableStatement(string sql, string sessionKey, (int Limit, int Offset)? page = null)
    {
        Sql = sql;
        this.sessionKey = StoreValue.Key(sessionKey);
        this.page = page;
    }

    /// <summary>SQL made of catalog names and fixed text.</summary>
    public string Sql { get; }

    /// <summary>Whether the rows of <paramref name="table"/> can be told apart by session.</summary>
    /// <param name="table">Definition the catalog holds.</param>
    /// <returns><see langword="true"/> when the other members accept the table.</returns>
    public static bool CanRead(TableDefinition table) => SessionScope(RequireCatalogTable(table)) is not null;

    /// <summary>Counts the session's rows as <c>row_count</c>.</summary>
    /// <param name="table">Definition the catalog holds.</param>
    /// <param name="sessionKey">Session to read.</param>
    /// <returns>The statement.</returns>
    public static StoredTableStatement Count(TableDefinition table, string sessionKey)
    {
        string scope = RequireSessionScope(table);
        return new($"SELECT COUNT(*) AS row_count FROM {table.Name} WHERE {scope}", sessionKey);
    }

    /// <summary>Reads some columns of every row of the session, in storage order.</summary>
    /// <param name="table">Definition the catalog holds.</param>
    /// <param name="columns">Columns of <paramref name="table"/> to read.</param>
    /// <param name="sessionKey">Session to read.</param>
    /// <returns>The statement.</returns>
    public static StoredTableStatement Columns(
        TableDefinition table,
        IReadOnlyCollection<ColumnDefinition> columns,
        string sessionKey) =>
        new(SelectRows(table, columns), sessionKey);

    /// <summary>Reads one page of the session's rows, in storage order.</summary>
    /// <param name="table">Definition the catalog holds.</param>
    /// <param name="sessionKey">Session to read.</param>
    /// <param name="limit">Most rows to read.</param>
    /// <param name="offset">Rows to skip.</param>
    /// <returns>The statement.</returns>
    public static StoredTableStatement Page(TableDefinition table, string sessionKey, int limit, int offset)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        return new($"{SelectRows(table, table.Columns)} LIMIT $limit OFFSET $offset", sessionKey, (limit, offset));
    }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionKey", SqliteType.Text).Value = sessionKey;
        if (page is (int limit, int offset))
        {
            parameters.Add("$limit", SqliteType.Integer).Value = limit;
            parameters.Add("$offset", SqliteType.Integer).Value = offset;
        }
    }

    /// <summary>Returns <paramref name="table"/> when it is the catalog's own definition.</summary>
    /// <param name="table">Definition to check.</param>
    /// <returns>The same definition.</returns>
    /// <exception cref="ArgumentException">The catalog does not hold <paramref name="table"/>.</exception>
    internal static TableDefinition RequireCatalogTable(TableDefinition table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return RelationalSchemaCatalog.TryGetTable(table.Name, out TableDefinition? listed) && ReferenceEquals(listed, table)
            ? table
            : throw new ArgumentException("The table is not one of the schema catalog's definitions.", nameof(table));
    }

    private static string SelectRows(TableDefinition table, IReadOnlyCollection<ColumnDefinition> columns)
    {
        string scope = RequireSessionScope(table);
        ArgumentNullException.ThrowIfNull(columns);
        if (columns.Count == 0 || columns.Any(column => !table.Columns.Any(listed => ReferenceEquals(listed, column))))
        {
            throw new ArgumentException($"Name at least one column, and only columns of '{table.Name}'.", nameof(columns));
        }

        return $"SELECT {string.Join(", ", columns.Select(static column => column.Name))} FROM {table.Name} WHERE {scope} ORDER BY rowid ASC";
    }

    private static string RequireSessionScope(TableDefinition table) =>
        SessionScope(RequireCatalogTable(table))
        ?? throw new ArgumentException($"The rows of '{table.Name}' do not belong to a session.", nameof(table));

    private static string? SessionScope(TableDefinition table)
    {
        string tableName = table.Name;
        if (string.Equals(tableName, "harness", StringComparison.Ordinal) ||
            tableName.StartsWith("harness_rollup", StringComparison.Ordinal))
        {
            return "harness_id IN (SELECT harness_id FROM session WHERE session_id = $sessionKey UNION SELECT r.harness_id FROM record r JOIN record_session_link rsl ON rsl.span_id = r.span_id WHERE rsl.session_key = $sessionKey)";
        }

        if (string.Equals(tableName, "source", StringComparison.Ordinal))
        {
            return "source_id IN (SELECT DISTINCT r.source_id FROM record r JOIN record_session_link rsl ON rsl.span_id = r.span_id WHERE rsl.session_key = $sessionKey)";
        }

        if (string.Equals(tableName, "session", StringComparison.Ordinal) ||
            tableName.StartsWith("session_", StringComparison.Ordinal))
        {
            return table.Columns.Any(static c => string.Equals(c.Name, "session_id", StringComparison.Ordinal))
                ? "session_id = $sessionKey"
                : null;
        }

        if (tableName.StartsWith("run", StringComparison.Ordinal))
        {
            return "run_id IN (SELECT DISTINCT e.run_id FROM execution e JOIN execution_session es ON es.execution_id = e.execution_id WHERE es.session_id = $sessionKey)";
        }

        if (tableName.StartsWith("execution", StringComparison.Ordinal))
        {
            return "execution_id IN (SELECT execution_id FROM execution_session WHERE session_id = $sessionKey)";
        }

        if (tableName.StartsWith("finding", StringComparison.Ordinal))
        {
            return "finding_id IN (SELECT finding_id FROM finding_session WHERE session_id = $sessionKey)";
        }

        if (tableName.StartsWith("prediction", StringComparison.Ordinal))
        {
            return "prediction_id IN (SELECT p.prediction_id FROM prediction p WHERE p.finding_id IN (SELECT finding_id FROM finding_session WHERE session_id = $sessionKey) OR p.run_id IN (SELECT e.run_id FROM execution e JOIN execution_session es ON es.execution_id = e.execution_id WHERE es.session_id = $sessionKey))";
        }

        if (tableName.StartsWith("ingest_problem", StringComparison.Ordinal))
        {
            return "problem_id IN (SELECT problem_id FROM ingest_problem_session WHERE session_id = $sessionKey)";
        }

        if (string.Equals(tableName, "projection_dirty_session", StringComparison.Ordinal))
        {
            return "session_id = $sessionKey";
        }

        if (table.Columns.Any(static c => string.Equals(c.Name, "span_id", StringComparison.Ordinal)))
        {
            return "span_id IN (SELECT span_id FROM record_session_link WHERE session_key = $sessionKey)";
        }

        return null;
    }
}
