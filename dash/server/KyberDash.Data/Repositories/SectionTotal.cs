using System.Globalization;
using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;

namespace KyberDash.Data.Repositories;

/// <summary>Reads how many rows a paged section of a session has.</summary>
internal static class SectionTotal
{
    /// <summary>Runs a statement that counts a section's rows.</summary>
    /// <param name="database">Database the read runs against.</param>
    /// <param name="count">Statement that returns one row, with the count in <c>page_total</c>.</param>
    /// <returns>The row count.</returns>
    /// <exception cref="StoredDataException">The statement did not return exactly one row.</exception>
    internal static int Read(IStoreDatabase database, IStoreStatement count)
    {
        IReadOnlyList<int> rows = database.QueryRows<int>(count, static reader => reader.GetInt32(reader.GetOrdinal("page_total")));
        return rows.Count == 1
            ? rows[0]
            : throw new StoredDataException($"Expected 1 count row from {count.GetType().Name}, got {rows.Count.ToString(CultureInfo.InvariantCulture)}.");
    }
}
