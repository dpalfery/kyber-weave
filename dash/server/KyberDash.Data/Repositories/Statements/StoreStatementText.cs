using System.Collections.Concurrent;
using System.Reflection;
using KyberDash.Core.Repositories;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Finds the SQL of a statement. This is the only source of the text the store hands to SQLite.</summary>
internal static class StoreStatementText
{
    private static readonly ConcurrentDictionary<Type, string> FixedSql = new();

    /// <summary>Returns the statement's SQL.</summary>
    /// <param name="statement">Statement to run.</param>
    /// <returns>SQL text with <c>$name</c> parameter markers.</returns>
    /// <exception cref="InvalidOperationException">
    /// The statement has no <see cref="StoreSqlAttribute"/> and is not one of the types named here.
    /// </exception>
    internal static string Of(IStoreStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return statement switch
        {
            SqlStatement text => text.Sql,
            StoredTableStatement table => table.Sql,
            CreateTablesStatement tables => tables.Sql,
            _ => FixedSql.GetOrAdd(statement.GetType(), FixedSqlOf),
        };
    }

    private static string FixedSqlOf(Type type) =>
        type.GetCustomAttribute<StoreSqlAttribute>(inherit: false)?.Sql
        ?? throw new InvalidOperationException($"Store statement '{type.Name}' has no {nameof(StoreSqlAttribute)}.");
}
