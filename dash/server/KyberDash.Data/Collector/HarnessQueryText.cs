using System.Collections.Concurrent;
using System.Reflection;

namespace KyberDash.Data.Collector.Sources;

/// <summary>Finds the SQL of a harness query. This is the only source of the text a harness database is read with.</summary>
internal static class HarnessQueryText
{
    private static readonly ConcurrentDictionary<Type, string> FixedSql = new();

    /// <summary>Returns the query's SQL.</summary>
    /// <param name="query">Query to run.</param>
    /// <returns>SQL text with <c>$name</c> parameter markers.</returns>
    /// <exception cref="InvalidOperationException">The query has no <see cref="HarnessSqlAttribute"/>.</exception>
    internal static string Of(IHarnessQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return FixedSql.GetOrAdd(query.GetType(), FixedSqlOf);
    }

    private static string FixedSqlOf(Type type) =>
        type.GetCustomAttribute<HarnessSqlAttribute>(inherit: false)?.Sql
        ?? throw new InvalidOperationException($"Harness query '{type.Name}' has no {nameof(HarnessSqlAttribute)}.");
}
