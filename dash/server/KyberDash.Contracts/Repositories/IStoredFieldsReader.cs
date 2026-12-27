namespace KyberDash.Contracts.Repositories;

/// <summary>Shows a session's rows as the store keeps them.</summary>
public interface IStoredFieldsReader
{
    /// <summary>
    /// Reads the content-free stored-fields inventory for a session: every catalog table's name,
    /// columns, scoped row count and missing parent keys, and never a row value (decision D15).
    /// </summary>
    /// <param name="sessionKey">Canonical session key to inspect.</param>
    /// <remarks>
    /// The stored-fields section loads this inventory at mount. Rows hold stored column values,
    /// including content text, so they load through <see cref="StoredFieldsRows"/> only when the
    /// viewer opens a table — the inventory itself reads counts and key columns alone.
    /// </remarks>
    StoredFieldsInventoryView StoredFieldsInventory(string sessionKey);

    /// <summary>
    /// Reads one page of a single catalog table's stored rows for a session, limited in SQL
    /// (decision D15).
    /// </summary>
    /// <param name="sessionKey">Canonical session key to inspect.</param>
    /// <param name="table">Exact catalog table name; the allowlist is the catalog itself.</param>
    /// <param name="page">One-based page number.</param>
    /// <param name="limit">Rows on the page.</param>
    /// <returns>The page, or <see langword="null"/> when <paramref name="table"/> names no catalog table.</returns>
    /// <remarks>
    /// Rows hold stored column values, including content text, so this read answers only the
    /// named table's page — the cost is the page, never the session's store.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="page"/> or <paramref name="limit"/> is less than 1.
    /// </exception>
    StoredTableRows? StoredFieldsRows(string sessionKey, string table, int page, int limit);
}
