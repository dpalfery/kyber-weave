using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.TextSql;

/// <summary>
/// Reads with SQL text, for the store classes that do not have a statement type per query yet. It has its own
/// namespace so that a class using it must import it.
/// </summary>
internal static class TextSqlQueries
{
    /// <summary>Runs a parameterized read and maps every row.</summary>
    /// <typeparam name="T">Mapped row type.</typeparam>
    /// <param name="database">Database the read runs against.</param>
    /// <param name="sql">SQL text whose values are supplied as <c>$name</c> parameters.</param>
    /// <param name="parameters">Parameter values keyed by their <c>$name</c> marker.</param>
    /// <param name="map">Maps one row.</param>
    /// <returns>The mapped rows, in query order.</returns>
    internal static IReadOnlyList<T> QueryRows<T>(
        this IStoreDatabase database,
        string sql,
        IReadOnlyDictionary<string, object?> parameters,
        Func<SqliteDataReader, T> map) =>
        database.QueryRows(new SqlStatement(sql, parameters), map);
}
