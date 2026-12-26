using KyberDash.Core.Resilience;
using KyberDash.Data.Repositories;

namespace KyberDash.Application.Tests.Fakes;

/// <summary>A SQLite store that can read <c>PRAGMA freelist_count</c>, the pages only a vacuum reclaims.</summary>
/// <param name="databasePath">Database file path.</param>
/// <param name="circuitBreaker">Circuit breaker guarding execution.</param>
/// <param name="fileSystem">File system holding the database.</param>
public class FreelistSqliteRelationalStore(string databasePath, ICircuitBreaker circuitBreaker, IRelationalStoreFileSystem fileSystem)
    : SqliteRelationalStore(databasePath, circuitBreaker, fileSystem)
{
    /// <summary>Counts the free pages.</summary>
    /// <returns>The page count.</returns>
    public long FreelistPageCount()
    {
        IReadOnlyList<long> rows = QueryRows<long>(
            "PRAGMA freelist_count;\n",
            new Dictionary<string, object?>(StringComparer.Ordinal),
            static reader => reader.GetInt64(reader.GetOrdinal("freelist_count")));
        return rows.Count == 0 ? 0L : rows[0];
    }
}
