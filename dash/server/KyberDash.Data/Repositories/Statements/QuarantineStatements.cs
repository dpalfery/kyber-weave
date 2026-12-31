using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>The SQL the reads of quarantined spans share. A read puts its filter between the two parts.</summary>
internal static class QuarantinedSpanSql
{
    /// <summary>Opens the list of the spans to read, with their optional details.</summary>
    internal const string Selected = """
        WITH selected AS (
            SELECT qs.rowid AS sort_ord, qs.span_id AS span_id, qs.reason AS text,
            qsrc.source AS source, qn.name AS name, qts.timestamp_utc AS timestamp_utc, qh.harness_id AS harness_id
            FROM quarantined_span qs
            LEFT JOIN quarantined_span_source qsrc ON qsrc.span_id = qs.span_id
            LEFT JOIN quarantined_span_name qn ON qn.span_id = qs.span_id
            LEFT JOIN quarantined_span_timestamp qts ON qts.span_id = qs.span_id
            LEFT JOIN quarantined_span_harness qh ON qh.span_id = qs.span_id
        """;

    /// <summary>Closes the list and reads its spans, tagged QSP, and then their namespaces, tagged QNS, both in storage order.</summary>
    internal const string Rows = """
        )
        SELECT 'QSP' AS tag, sort_ord, span_id, text, source, name, timestamp_utc, harness_id
        FROM selected
        UNION ALL
        SELECT 'QNS', qns.rowid, qns.span_id, qns.namespace_name, '', '', '', ''
        FROM quarantined_span_namespace qns
        JOIN selected s ON s.span_id = qns.span_id
        ORDER BY 1 DESC, 2 ASC;
        """;
}

/// <summary>Reads one quarantined span and its namespaces.</summary>
[StoreSql($"""
    {QuarantinedSpanSql.Selected}
    WHERE qs.span_id = $spanId
    {QuarantinedSpanSql.Rows}
    """)]
internal sealed record QuarantinedSpanById : IStoreStatement
{
    /// <summary>Span to read.</summary>
    public required string SpanId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
}

/// <summary>Reads quarantined spans and their namespaces, in storage order.</summary>
[StoreSql($"""
    {QuarantinedSpanSql.Selected}
    ORDER BY qs.rowid ASC
    {PageWindow.Sql}
    {QuarantinedSpanSql.Rows}
    """)]
internal sealed record AllQuarantinedSpans : IStoreStatement
{
    /// <summary>Rows to read.</summary>
    public required PageWindow Window { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        Window.Bind(parameters);
}

/// <summary>Reads the quarantined spans of one harness and their namespaces, in storage order.</summary>
[StoreSql($"""
    {QuarantinedSpanSql.Selected}
    WHERE qh.harness_id = $harnessId
    ORDER BY qs.rowid ASC
    {PageWindow.Sql}
    {QuarantinedSpanSql.Rows}
    """)]
internal sealed record QuarantinedSpansOfHarness : IStoreStatement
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

/// <summary>Counts the quarantined spans.</summary>
[StoreSql("SELECT COUNT(*) AS span_count FROM quarantined_span;")]
internal sealed record CountQuarantinedSpans : IStoreStatement;

/// <summary>Counts the quarantined spans of one harness.</summary>
[StoreSql("SELECT COUNT(*) AS span_count FROM quarantined_span_harness WHERE harness_id = $harnessId;")]
internal sealed record CountQuarantinedSpansOfHarness : IStoreStatement
{
    /// <summary>Harness to read.</summary>
    public required string HarnessId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
}

/// <summary>Counts the quarantined spans of each reason, most first and then by reason.</summary>
[StoreSql("""
    SELECT reason, COUNT(*) AS span_count FROM quarantined_span
    GROUP BY reason
    ORDER BY span_count DESC, reason ASC;
    """)]
internal sealed record QuarantineReasonCounts : IStoreStatement;

/// <summary>Deletes a quarantined span and, by cascade, its details.</summary>
[StoreSql("DELETE FROM quarantined_span WHERE span_id = $spanId;")]
internal sealed record DeleteQuarantinedSpan : IStoreStatement
{
    /// <summary>The span.</summary>
    public required string SpanId { get; init => field = StoreValue.NonEmptyText("quarantined_span", "span_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
}

/// <summary>Stores a quarantined span.</summary>
[StoreSql("INSERT INTO quarantined_span (span_id, reason) VALUES ($spanId, $reason);")]
internal sealed record InsertQuarantinedSpan : IStoreStatement
{
    /// <summary>The span.</summary>
    public required string SpanId { get; init => field = StoreValue.NonEmptyText("quarantined_span", "span_id", value); }

    /// <summary>Why it is quarantined.</summary>
    public required string Reason { get; init => field = StoreValue.NonEmptyText("quarantined_span", "reason", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$reason", SqliteType.Text).Value = Reason;
    }
}

/// <summary>Stores a namespace seen on a quarantined span.</summary>
[StoreSql("INSERT INTO quarantined_span_namespace (span_id, namespace_name) VALUES ($spanId, $namespaceName);")]
internal sealed record InsertQuarantinedSpanNamespace : IStoreStatement
{
    /// <summary>The span.</summary>
    public required string SpanId { get; init => field = StoreValue.NonEmptyText("quarantined_span_namespace", "span_id", value); }

    /// <summary>The namespace.</summary>
    public required string NamespaceName { get; init => field = StoreValue.NonEmptyText("quarantined_span_namespace", "namespace_name", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$namespaceName", SqliteType.Text).Value = NamespaceName;
    }
}

/// <summary>Stores where a quarantined span came from.</summary>
[StoreSql("INSERT INTO quarantined_span_source (span_id, source) VALUES ($spanId, $source);")]
internal sealed record InsertQuarantinedSpanSource : IStoreStatement
{
    /// <summary>The span.</summary>
    public required string SpanId { get; init => field = StoreValue.NonEmptyText("quarantined_span_source", "span_id", value); }

    /// <summary>The source.</summary>
    public required string Source { get; init => field = StoreValue.NonEmptyText("quarantined_span_source", "source", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$source", SqliteType.Text).Value = Source;
    }
}

/// <summary>Stores the name of a quarantined span.</summary>
[StoreSql("INSERT INTO quarantined_span_name (span_id, name) VALUES ($spanId, $name);")]
internal sealed record InsertQuarantinedSpanName : IStoreStatement
{
    /// <summary>The span.</summary>
    public required string SpanId { get; init => field = StoreValue.NonEmptyText("quarantined_span_name", "span_id", value); }

    /// <summary>The name.</summary>
    public required string Name { get; init => field = StoreValue.NonEmptyText("quarantined_span_name", "name", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$name", SqliteType.Text).Value = Name;
    }
}

/// <summary>Stores the time of a quarantined span.</summary>
[StoreSql("INSERT INTO quarantined_span_timestamp (span_id, timestamp_utc) VALUES ($spanId, $timestampUtc);")]
internal sealed record InsertQuarantinedSpanTimestamp : IStoreStatement
{
    /// <summary>The span.</summary>
    public required string SpanId { get; init => field = StoreValue.NonEmptyText("quarantined_span_timestamp", "span_id", value); }

    /// <summary>The time, as stored text.</summary>
    public required string TimestampUtc { get; init => field = StoreValue.NonEmptyText("quarantined_span_timestamp", "timestamp_utc", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$timestampUtc", SqliteType.Text).Value = TimestampUtc;
    }
}

/// <summary>Stores the harness of a quarantined span.</summary>
[StoreSql("INSERT INTO quarantined_span_harness (span_id, harness_id) VALUES ($spanId, $harnessId);")]
internal sealed record InsertQuarantinedSpanHarness : IStoreStatement
{
    /// <summary>The span.</summary>
    public required string SpanId { get; init => field = StoreValue.NonEmptyText("quarantined_span_harness", "span_id", value); }

    /// <summary>The harness.</summary>
    public required string HarnessId { get; init => field = StoreValue.NonEmptyText("quarantined_span_harness", "harness_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
    }
}
