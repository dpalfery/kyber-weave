using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>The SQL the reads of ingest problems share.</summary>
internal static class StoredProblemSql
{
    /// <summary>Selects ingest problems with their optional details.</summary>
    internal const string Rows = """
        SELECT ip.problem_id, ip.problem_key, ip.severity, ip.code, ip.message,
        ips.span_id, ipl.location, ipse.session_id, iph.harness_id, ipt.timestamp_utc, ipst.stack
        FROM ingest_problem ip
        LEFT JOIN ingest_problem_span ips ON ips.problem_id = ip.problem_id
        LEFT JOIN ingest_problem_location ipl ON ipl.problem_id = ip.problem_id
        LEFT JOIN ingest_problem_session ipse ON ipse.problem_id = ip.problem_id
        LEFT JOIN ingest_problem_harness iph ON iph.problem_id = ip.problem_id
        LEFT JOIN ingest_problem_timestamp ipt ON ipt.problem_id = ip.problem_id
        LEFT JOIN ingest_problem_stack ipst ON ipst.problem_id = ip.problem_id
        """;
}

/// <summary>Reads one ingest problem.</summary>
[StoreSql($"""
    {StoredProblemSql.Rows}
    WHERE ip.problem_id = $problemId;
    """)]
internal sealed record IngestProblemById : IStoreStatement
{
    /// <summary>Problem to read.</summary>
    public required long ProblemId { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$problemId", SqliteType.Integer).Value = ProblemId;
}

/// <summary>Reads ingest problems, oldest first.</summary>
[StoreSql($"""
    {StoredProblemSql.Rows}
    ORDER BY ip.problem_id ASC
    {PageWindow.Sql};
    """)]
internal sealed record AllIngestProblems : IStoreStatement
{
    /// <summary>Rows to read.</summary>
    public required PageWindow Window { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        Window.Bind(parameters);
}

/// <summary>Reads the ingest problems of one harness, oldest first.</summary>
[StoreSql($"""
    {StoredProblemSql.Rows}
    WHERE iph.harness_id = $harnessId
    ORDER BY ip.problem_id ASC
    {PageWindow.Sql};
    """)]
internal sealed record IngestProblemsOfHarness : IStoreStatement
{
    /// <summary>Harness to read.</summary>
    public required string HarnessId { get; init => field = StoreValue.Key(value); }

    /// <summary>Rows to read.</summary>
    public required PageWindow Window { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        Window.Bind(parameters);
    }
}

/// <summary>Reads the ingest problems of one span, of one harness when it is given, oldest first.</summary>
[StoreSql($"""
    {StoredProblemSql.Rows}
    WHERE ips.span_id = $spanId AND ($harnessId IS NULL OR iph.harness_id = $harnessId)
    ORDER BY ip.problem_id ASC
    {PageWindow.Sql};
    """)]
internal sealed record IngestProblemsOfSpan : IStoreStatement
{
    /// <summary>Span to read.</summary>
    public required string SpanId { get; init => field = StoreValue.Key(value); }

    /// <summary>Harness to read, or none for every harness.</summary>
    public required string? HarnessId { get; init => field = value is null ? null : StoreValue.Key(value); }

    /// <summary>Rows to read.</summary>
    public required PageWindow Window { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$harnessId", SqliteType.Text).Value = StoreValue.OrNull(HarnessId);
        Window.Bind(parameters);
    }
}

/// <summary>Counts the ingest problems.</summary>
[StoreSql("SELECT COUNT(*) AS problem_count FROM ingest_problem;")]
internal sealed record CountIngestProblems : IStoreStatement;

/// <summary>Counts the ingest problems of one harness.</summary>
[StoreSql("SELECT COUNT(*) AS problem_count FROM ingest_problem_harness WHERE harness_id = $harnessId;")]
internal sealed record CountIngestProblemsOfHarness : IStoreStatement
{
    /// <summary>Harness to read.</summary>
    public required string HarnessId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
}
