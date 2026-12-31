using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>The rows one page of a read covers.</summary>
internal sealed record PageWindow
{
    /// <summary>The clause that cuts the page.</summary>
    internal const string Sql = "LIMIT $limit OFFSET $offset";

    private readonly int limit;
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

    /// <summary>Adds the parameters <see cref="Sql"/> names.</summary>
    /// <param name="parameters">Parameters of the command.</param>
    internal void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$limit", SqliteType.Integer).Value = limit;
        parameters.Add("$offset", SqliteType.Integer).Value = offset;
    }
}
