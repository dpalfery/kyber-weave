using KyberDash.Core.Repositories;
using KyberDash.Data.Collector;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Records that a harness exists.</summary>
[StoreSql("INSERT OR IGNORE INTO harness (harness_id) VALUES ($harnessId);")]
internal sealed record InsertHarness : IStoreStatement
{
    /// <summary>Harness to record.</summary>
    public required string HarnessId { get; init => field = StoreValue.Text("harness", "harness_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
}

/// <summary>Records a source of collected data.</summary>
[StoreSql("INSERT OR IGNORE INTO source (source_id, harness_id, source_kind, locator) VALUES ($sourceId, $harnessId, $sourceKind, $locator);")]
internal sealed record InsertSource : IStoreStatement
{
    /// <summary>Id made from the other three values.</summary>
    public required string SourceId { get; init => field = StoreValue.Text("source", "source_id", value); }

    /// <summary>Harness the source belongs to.</summary>
    public required string HarnessId { get; init => field = StoreValue.Text("source", "harness_id", value); }

    /// <summary>What kind of source it is.</summary>
    public required SourceKind SourceKind { get; init => field = StoreValue.InSet(value, StoredVocabulary.FormatSourceKind); }

    /// <summary>Where the source is.</summary>
    public required string Locator { get; init => field = StoreValue.Text("source", "locator", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sourceId", SqliteType.Text).Value = SourceId;
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$sourceKind", SqliteType.Text).Value = StoredVocabulary.FormatSourceKind(SourceKind);
        parameters.Add("$locator", SqliteType.Text).Value = Locator;
    }
}

/// <summary>Gives each record of a source that another source also claims to that other source.</summary>
[StoreSql("""
    UPDATE record SET source_id = (SELECT c.source_id FROM record_source_claim c WHERE c.span_id = record.span_id AND c.source_id <> $sourceId ORDER BY c.source_id LIMIT 1)
    WHERE source_id = $sourceId AND EXISTS (SELECT 1 FROM record_source_claim c WHERE c.span_id = record.span_id AND c.source_id <> $sourceId);
    """)]
internal sealed record HandOverSharedRecords : IStoreStatement
{
    /// <summary>Source that gives its shared records away.</summary>
    public required string SourceId { get; init => field = StoreValue.Text("source", "source_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sourceId", SqliteType.Text).Value = SourceId;
}

/// <summary>Deletes a source and, by cascade, the records it still owns.</summary>
[StoreSql("DELETE FROM source WHERE source_id = $sourceId;")]
internal sealed record DeleteSource : IStoreStatement
{
    /// <summary>Source to delete.</summary>
    public required string SourceId { get; init => field = StoreValue.Text("source", "source_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sourceId", SqliteType.Text).Value = SourceId;
}

/// <summary>Deletes the token counts of every record read from one file.</summary>
[StoreSql("""
    DELETE FROM record_token_count WHERE span_id IN (
    SELECT r.span_id FROM record r JOIN source s ON s.source_id = r.source_id
    WHERE s.harness_id = $harnessId AND s.source_kind = 'file' AND s.locator = $locator);
    """)]
internal sealed record DeleteFileTokenCounts : IStoreStatement
{
    /// <summary>Harness the file belongs to.</summary>
    public required string HarnessId { get; init => field = StoreValue.Text("source", "harness_id", value); }

    /// <summary>Path of the file.</summary>
    public required string Locator { get; init => field = StoreValue.Text("source", "locator", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$locator", SqliteType.Text).Value = Locator;
    }
}

/// <summary>Deletes the reported totals of every record read from one file.</summary>
[StoreSql("""
    DELETE FROM record_reported_total WHERE span_id IN (
    SELECT r.span_id FROM record r JOIN source s ON s.source_id = r.source_id
    WHERE s.harness_id = $harnessId AND s.source_kind = 'file' AND s.locator = $locator);
    """)]
internal sealed record DeleteFileReportedTotals : IStoreStatement
{
    /// <summary>Harness the file belongs to.</summary>
    public required string HarnessId { get; init => field = StoreValue.Text("source", "harness_id", value); }

    /// <summary>Path of the file.</summary>
    public required string Locator { get; init => field = StoreValue.Text("source", "locator", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$locator", SqliteType.Text).Value = Locator;
    }
}

/// <summary>Deletes the token counts of the records read from one file that have no reported total.</summary>
[StoreSql("""
    DELETE FROM record_token_count WHERE span_id IN (
    SELECT r.span_id FROM record r JOIN source s ON s.source_id = r.source_id
    WHERE s.harness_id = $harnessId AND s.source_kind = 'file' AND s.locator = $locator) AND span_id NOT IN (SELECT span_id FROM record_reported_total);
    """)]
internal sealed record DeleteFileTokenCountsWithoutTotal : IStoreStatement
{
    /// <summary>Harness the file belongs to.</summary>
    public required string HarnessId { get; init => field = StoreValue.Text("source", "harness_id", value); }

    /// <summary>Path of the file.</summary>
    public required string Locator { get; init => field = StoreValue.Text("source", "locator", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$locator", SqliteType.Text).Value = Locator;
    }
}
