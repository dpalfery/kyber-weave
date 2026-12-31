using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Reads where the records of one source came from, in storage order.</summary>
[StoreSql("""
    SELECT rp.span_id, rp.harness_id, rp.source_key, rpns.native_session_id, rpnr.native_record_id,
    rp.source_revision, rp.parser_version, rp.imported_at_utc, rp.location_token
    FROM record_provenance rp
    LEFT JOIN record_provenance_native_session rpns ON rpns.span_id = rp.span_id
    LEFT JOIN record_provenance_native_record rpnr ON rpnr.span_id = rp.span_id
    WHERE rp.harness_id = $harnessId AND rp.source_key = $sourceKey
    ORDER BY rp.rowid ASC;
    """)]
internal sealed record RecordProvenanceOfSource : IStoreStatement
{
    /// <summary>Harness to read.</summary>
    public required string HarnessId { get; init => field = StoreValue.Key(value); }

    /// <summary>Source to read.</summary>
    public required string SourceKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$sourceKey", SqliteType.Text).Value = SourceKey;
    }
}

/// <summary>Deletes where a record came from and, by cascade, its details.</summary>
[StoreSql("DELETE FROM record_provenance WHERE span_id = $spanId;")]
internal sealed record DeleteRecordProvenance : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.NonEmptyText("record_provenance", "span_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
}

/// <summary>Stores where a record came from.</summary>
[StoreSql("""
    INSERT INTO record_provenance (span_id, harness_id, source_key, source_revision, parser_version, imported_at_utc, location_token)
    VALUES ($spanId, $harnessId, $sourceKey, $sourceRevision, $parserVersion, $importedAtUtc, $locationToken);
    """)]
internal sealed record InsertRecordProvenance : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.NonEmptyText("record_provenance", "span_id", value); }

    /// <summary>Harness of the source.</summary>
    public required string HarnessId { get; init => field = StoreValue.NonEmptyText("record_provenance", "harness_id", value); }

    /// <summary>Key of the source.</summary>
    public required string SourceKey { get; init => field = StoreValue.NonEmptyText("record_provenance", "source_key", value); }

    /// <summary>Revision of the source.</summary>
    public required string SourceRevision { get; init => field = StoreValue.Text("record_provenance", "source_revision", value); }

    /// <summary>Version of the parser.</summary>
    public required string ParserVersion { get; init => field = StoreValue.Text("record_provenance", "parser_version", value); }

    /// <summary>When it was imported, as stored text.</summary>
    public required string ImportedAtUtc { get; init => field = StoreValue.NonEmptyText("record_provenance", "imported_at_utc", value); }

    /// <summary>Where in the source it is.</summary>
    public required string LocationToken { get; init => field = StoreValue.Text("record_provenance", "location_token", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$sourceKey", SqliteType.Text).Value = SourceKey;
        parameters.Add("$sourceRevision", SqliteType.Text).Value = SourceRevision;
        parameters.Add("$parserVersion", SqliteType.Text).Value = ParserVersion;
        parameters.Add("$importedAtUtc", SqliteType.Text).Value = ImportedAtUtc;
        parameters.Add("$locationToken", SqliteType.Text).Value = LocationToken;
    }
}

/// <summary>Stores the harness's own id of a record's session.</summary>
[StoreSql("INSERT INTO record_provenance_native_session (span_id, native_session_id) VALUES ($spanId, $nativeSessionId);")]
internal sealed record InsertRecordProvenanceNativeSession : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.NonEmptyText("record_provenance_native_session", "span_id", value); }

    /// <summary>The id.</summary>
    public required string NativeSessionId { get; init => field = StoreValue.NonEmptyText("record_provenance_native_session", "native_session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$nativeSessionId", SqliteType.Text).Value = NativeSessionId;
    }
}

/// <summary>Stores the harness's own id of a record.</summary>
[StoreSql("INSERT INTO record_provenance_native_record (span_id, native_record_id) VALUES ($spanId, $nativeRecordId);")]
internal sealed record InsertRecordProvenanceNativeRecord : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.NonEmptyText("record_provenance_native_record", "span_id", value); }

    /// <summary>The id.</summary>
    public required string NativeRecordId { get; init => field = StoreValue.NonEmptyText("record_provenance_native_record", "native_record_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$nativeRecordId", SqliteType.Text).Value = NativeRecordId;
    }
}
