using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Lists the harnesses seen.</summary>
[StoreSql("SELECT harness_id FROM harness ORDER BY harness_id ASC")]
internal sealed record HarnessIds : IStoreStatement;

/// <summary>Lists the telemetry sources.</summary>
[StoreSql("SELECT source_id, harness_id, source_kind, locator FROM source ORDER BY rowid ASC")]
internal sealed record AllSources : IStoreStatement;

/// <summary>Lists the telemetry sources of one harness.</summary>
[StoreSql("""
    SELECT source_id, harness_id, source_kind, locator FROM source
    WHERE harness_id = $harnessId ORDER BY rowid ASC
    """)]
internal sealed record SourcesOfHarness : IStoreStatement
{
    /// <summary>Harness to read.</summary>
    public required string HarnessId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
}

/// <summary>Counts the records.</summary>
[StoreSql("SELECT COUNT(*) AS record_count FROM record")]
internal sealed record CountAllRecords : IStoreStatement;

/// <summary>Counts the records of one harness.</summary>
[StoreSql("SELECT COUNT(*) AS record_count FROM record WHERE harness_id = $harnessId")]
internal sealed record CountRecordsOfHarness : IStoreStatement
{
    /// <summary>Harness to read.</summary>
    public required string HarnessId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
}

/// <summary>Counts the sessions.</summary>
[StoreSql("SELECT COUNT(*) AS session_count FROM session")]
internal sealed record CountAllSessions : IStoreStatement;

/// <summary>Counts the records of each source.</summary>
[StoreSql("""
    SELECT source_id, COUNT(*) AS source_record_count FROM record
    WHERE source_id IS NOT NULL GROUP BY source_id ORDER BY source_id ASC
    """)]
internal sealed record CountRecordsBySource : IStoreStatement;

/// <summary>
/// Lists the sessions with a record from one source, the one with the newest record first. Start times share one
/// fixed ISO-8601 format, so their text order is their time order.
/// </summary>
[StoreSql("""
    SELECT rsl.session_key FROM record r
    JOIN record_session_link rsl ON rsl.span_id = r.span_id
    JOIN source src ON src.source_id = r.source_id
    WHERE src.harness_id = $harnessId AND src.locator = $locator
    GROUP BY rsl.session_key
    ORDER BY MAX(r.started_at_utc) DESC, rsl.session_key ASC
    LIMIT $limit
    """)]
internal sealed record SessionKeysOfSource : IStoreStatement
{
    /// <summary>Harness to read.</summary>
    public required string HarnessId { get; init => field = StoreValue.Key(value); }

    /// <summary>Name of the source.</summary>
    public required string Locator { get; init => field = StoreValue.Key(value); }

    /// <summary>Most sessions to list.</summary>
    public required int Limit { get; init => field = StoreValue.Positive(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$locator", SqliteType.Text).Value = Locator;
        parameters.Add("$limit", SqliteType.Integer).Value = Limit;
    }
}

/// <summary>Reads the buckets and text of the content parts of one span, in position order.</summary>
[StoreSql("""
    SELECT cp.bucket, cpt.part_text
    FROM content_part cp
    LEFT JOIN content_part_text cpt ON cpt.span_id = cp.span_id AND cpt.position = cp.position
    WHERE cp.span_id = $spanId ORDER BY cp.position ASC
    """)]
internal sealed record SpanTextParts : IStoreStatement
{
    /// <summary>Span to read.</summary>
    public required string SpanId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
}

/// <summary>Counts the records of each session, by harness.</summary>
[StoreSql($"{Select} {GroupAndOrder}")]
internal sealed record CountRecordsBySessionAndHarness : IStoreStatement
{
    /// <summary>The counts of each group of records.</summary>
    internal const string Select = """
        SELECT rsl.session_key, r.harness_id, COUNT(*) AS attribution_count, COUNT(rtd.span_id) AS text_deleted_count,
        COALESCE(MAX(rtd.session_records), 0) AS record_count_at_text_deletion
        FROM record r JOIN record_session_link rsl ON rsl.span_id = r.span_id
        LEFT JOIN record_text_deletion rtd ON rtd.span_id = r.span_id
        """;

    /// <summary>One group per session and harness, by key.</summary>
    internal const string GroupAndOrder = "GROUP BY rsl.session_key, r.harness_id ORDER BY rsl.session_key ASC, r.harness_id ASC";
}

/// <summary>Counts the records of one session, by harness.</summary>
[StoreSql($"{CountRecordsBySessionAndHarness.Select} WHERE rsl.session_key = $sessionKey {CountRecordsBySessionAndHarness.GroupAndOrder}")]
internal sealed record CountRecordsOfSessionByHarness : IStoreStatement
{
    /// <summary>Session to count.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
}

/// <summary>Reads the content parts in scope.</summary>
[StoreSql($"""
    SELECT cp.span_id, {RecordColumnSql.ContentPartColumns}
    {RecordColumnSql.ContentPartFrom}
    WHERE cp.span_id IN ({RecordScope.SpanIds}) AND ($bucket IS NULL OR cp.bucket = $bucket)
    ORDER BY cp.span_id ASC, cp.position ASC
    """)]
internal sealed record RecordContentParts : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <summary>Kind of part to read, or <see langword="null"/> for every kind.</summary>
    public required string? Bucket { get; init => field = StoreValue.KeyOrNull(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        Scope.Bind(parameters);
        parameters.Add("$bucket", SqliteType.Text).Value = StoreValue.OrNull(Bucket);
    }
}

/// <summary>
/// Reads the content parts in scope up to a number of bytes: the parts whose earlier parts stay under the budget,
/// so the last one read crosses it. Text past the budget never leaves the database.
/// </summary>
[StoreSql($"""
    SELECT * FROM (
    SELECT cp.span_id AS span_id, {RecordColumnSql.ContentPartColumns},
    COALESCE(SUM(COALESCE(length(CAST(cpt.part_text AS BLOB)), 0)) OVER (
    ORDER BY cp.span_id ASC, cp.position ASC
    ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS bytes_before
    {RecordColumnSql.ContentPartFrom}
    WHERE cp.span_id IN ({RecordScope.SpanIds}) AND ($bucket IS NULL OR cp.bucket = $bucket)) WHERE bytes_before < $budget
    ORDER BY span_id ASC, position ASC
    """)]
internal sealed record BudgetedContentParts : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <summary>Kind of part to read, or <see langword="null"/> for every kind.</summary>
    public required string? Bucket { get; init => field = StoreValue.KeyOrNull(value); }

    /// <summary>Most UTF-8 bytes of part text to keep.</summary>
    public required int Budget { get; init => field = StoreValue.Positive(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        Scope.Bind(parameters);
        parameters.Add("$bucket", SqliteType.Text).Value = StoreValue.OrNull(Bucket);
        parameters.Add("$budget", SqliteType.Integer).Value = Budget;
    }
}

/// <summary>Counts the content parts in scope. Their index alone answers this.</summary>
[StoreSql($"SELECT COUNT(*) AS part_count FROM content_part cp WHERE cp.span_id IN ({RecordScope.SpanIds})")]
internal sealed record CountContentParts : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => Scope.Bind(parameters);
}

/// <summary>Counts the content parts of one kind in scope.</summary>
[StoreSql($"""
    SELECT COUNT(*) AS part_count FROM content_part cp
    WHERE cp.span_id IN ({RecordScope.SpanIds}) AND cp.bucket = $bucket
    """)]
internal sealed record CountContentPartsInBucket : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <summary>Kind of part to count.</summary>
    public required string Bucket { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        Scope.Bind(parameters);
        parameters.Add("$bucket", SqliteType.Text).Value = Bucket;
    }
}
