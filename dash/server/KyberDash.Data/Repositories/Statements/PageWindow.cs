using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>The rows one page of a read covers.</summary>
internal sealed record PageWindow
{
    /// <summary>The clause that cuts the page.</summary>
    internal const string Sql = "LIMIT $limit OFFSET $offset";

    private readonly long limit;
    private readonly long offset;

    /// <summary>Creates the window.</summary>
    /// <param name="page">One-based page number.</param>
    /// <param name="limit">Rows on a page.</param>
    internal PageWindow(int page, int limit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        this.limit = limit;
        offset = ((long)page - 1) * limit;
    }

    private PageWindow(long limit, long offset)
    {
        this.limit = limit;
        this.offset = offset;
    }

    /// <summary>Creates a window from the rows to skip and the rows to read.</summary>
    /// <param name="limit">Most rows to read, or none for every row.</param>
    /// <param name="offset">Rows to skip, or none to start at the first.</param>
    /// <returns>The window.</returns>
    /// <remarks>SQLite reads a negative limit as no limit.</remarks>
    internal static PageWindow Of(int? limit, int? offset)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit ?? 0, nameof(limit));
        ArgumentOutOfRangeException.ThrowIfNegative(offset ?? 0, nameof(offset));
        return new PageWindow(limit ?? -1L, offset ?? 0L);
    }

    /// <summary>Adds the parameters <see cref="Sql"/> names.</summary>
    /// <param name="parameters">Parameters of the command.</param>
    internal void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$limit", SqliteType.Integer).Value = limit;
        parameters.Add("$offset", SqliteType.Integer).Value = offset;
    }
}
