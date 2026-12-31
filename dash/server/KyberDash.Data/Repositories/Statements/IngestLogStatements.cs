using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Reads how much was ingested from each source and when last, by source.</summary>
[StoreSql("""
    SELECT source, SUM(record_count) AS total_count, MAX(timestamp_utc) AS last_at_utc FROM ingest_log
    GROUP BY source
    ORDER BY source ASC;
    """)]
internal sealed record IngestSourceTotals : IStoreStatement;

/// <summary>Stores what was ingested from a source.</summary>
[StoreSql("INSERT INTO ingest_log (source, record_count, timestamp_utc) VALUES ($source, $recordCount, $timestampUtc);")]
internal sealed record InsertIngestLog : IStoreStatement
{
    /// <summary>The source.</summary>
    public required string Source { get; init => field = StoreValue.NonEmptyText("ingest_log", "source", value); }

    /// <summary>Records ingested.</summary>
    public required int RecordCount { get; init => field = StoreValue.NonNegativeInteger("ingest_log", "record_count", value); }

    /// <summary>When it was ingested, as stored text.</summary>
    public required string TimestampUtc { get; init => field = StoreValue.NonEmptyText("ingest_log", "timestamp_utc", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$source", SqliteType.Text).Value = Source;
        parameters.Add("$recordCount", SqliteType.Integer).Value = RecordCount;
        parameters.Add("$timestampUtc", SqliteType.Text).Value = TimestampUtc;
    }
}
