using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>The SQL the reads of source checkpoints share.</summary>
internal static class SourceCheckpointSql
{
    /// <summary>Selects source checkpoints with their optional details.</summary>
    internal const string Rows = """
        SELECT sc.harness_id, sc.source_key, sc.provider_id, sc.parser_id, sc.parser_contract_version,
        sc.format, sc.source_root_label, sc.revision_token, sc.covered_from_utc, sc.covered_through_utc,
        sc.last_attempt_utc, scs.last_success_utc, sc.last_status, sce.last_error_code,
        sc.unit_count, sc.record_count
        FROM source_checkpoint sc
        LEFT JOIN source_checkpoint_success scs ON scs.harness_id = sc.harness_id AND scs.source_key = sc.source_key
        LEFT JOIN source_checkpoint_error sce ON sce.harness_id = sc.harness_id AND sce.source_key = sc.source_key
        """;
}

/// <summary>Reads the checkpoint of one source.</summary>
[StoreSql($"""
    {SourceCheckpointSql.Rows}
    WHERE sc.harness_id = $harnessId AND sc.source_key = $sourceKey;
    """)]
internal sealed record SourceCheckpointByKey : IStoreStatement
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

/// <summary>Reads every source checkpoint, in storage order.</summary>
[StoreSql($"""
    {SourceCheckpointSql.Rows}
    ORDER BY sc.rowid ASC;
    """)]
internal sealed record AllSourceCheckpoints : IStoreStatement;

/// <summary>Reads the source checkpoints of one harness, in storage order.</summary>
[StoreSql($"""
    {SourceCheckpointSql.Rows}
    WHERE sc.harness_id = $harnessId
    ORDER BY sc.rowid ASC;
    """)]
internal sealed record SourceCheckpointsOfHarness : IStoreStatement
{
    /// <summary>Harness to read.</summary>
    public required string HarnessId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
}

/// <summary>Deletes the checkpoint of a source and, by cascade, its details.</summary>
[StoreSql("DELETE FROM source_checkpoint WHERE harness_id = $harnessId AND source_key = $sourceKey;")]
internal sealed record DeleteSourceCheckpoint : IStoreStatement
{
    /// <summary>Harness of the source.</summary>
    public required string HarnessId { get; init => field = StoreValue.NonEmptyText("source_checkpoint", "harness_id", value); }

    /// <summary>Key of the source.</summary>
    public required string SourceKey { get; init => field = StoreValue.NonEmptyText("source_checkpoint", "source_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$sourceKey", SqliteType.Text).Value = SourceKey;
    }
}

/// <summary>Stores the checkpoint of a source.</summary>
[StoreSql("""
    INSERT INTO source_checkpoint (harness_id, source_key, provider_id, parser_id, parser_contract_version, format,
        source_root_label, revision_token, covered_from_utc, covered_through_utc, last_attempt_utc, last_status, unit_count, record_count)
    VALUES ($harnessId, $sourceKey, $providerId, $parserId, $parserContractVersion, $format,
        $sourceRootLabel, $revisionToken, $coveredFromUtc, $coveredThroughUtc, $lastAttemptUtc, $lastStatus, $unitCount, $recordCount);
    """)]
internal sealed record InsertSourceCheckpoint : IStoreStatement
{
    /// <summary>Harness of the source.</summary>
    public required string HarnessId { get; init => field = StoreValue.NonEmptyText("source_checkpoint", "harness_id", value); }

    /// <summary>Key of the source.</summary>
    public required string SourceKey { get; init => field = StoreValue.NonEmptyText("source_checkpoint", "source_key", value); }

    /// <summary>Provider that read the source.</summary>
    public required string ProviderId { get; init => field = StoreValue.NonEmptyText("source_checkpoint", "provider_id", value); }

    /// <summary>Parser of the source.</summary>
    public required string ParserId { get; init => field = StoreValue.NonEmptyText("source_checkpoint", "parser_id", value); }

    /// <summary>Version of the parser's contract.</summary>
    public required string ParserContractVersion { get; init => field = StoreValue.NonEmptyText("source_checkpoint", "parser_contract_version", value); }

    /// <summary>Format of the source.</summary>
    public required string Format { get; init => field = StoreValue.NonEmptyText("source_checkpoint", "format", value); }

    /// <summary>Label of the folder it is in.</summary>
    public required string SourceRootLabel { get; init => field = StoreValue.Text("source_checkpoint", "source_root_label", value); }

    /// <summary>Revision that was read.</summary>
    public required string RevisionToken { get; init => field = StoreValue.Text("source_checkpoint", "revision_token", value); }

    /// <summary>Start of the time covered, as stored text.</summary>
    public required string CoveredFromUtc { get; init => field = StoreValue.NonEmptyText("source_checkpoint", "covered_from_utc", value); }

    /// <summary>End of the time covered, as stored text.</summary>
    public required string CoveredThroughUtc { get; init => field = StoreValue.NonEmptyText("source_checkpoint", "covered_through_utc", value); }

    /// <summary>When it was last read, as stored text.</summary>
    public required string LastAttemptUtc { get; init => field = StoreValue.NonEmptyText("source_checkpoint", "last_attempt_utc", value); }

    /// <summary>How the last read ended.</summary>
    public required string LastStatus { get; init => field = StoreValue.NonEmptyText("source_checkpoint", "last_status", value); }

    /// <summary>Units read.</summary>
    public required int UnitCount { get; init => field = StoreValue.NonNegativeInteger("source_checkpoint", "unit_count", value); }

    /// <summary>Records read.</summary>
    public required int RecordCount { get; init => field = StoreValue.NonNegativeInteger("source_checkpoint", "record_count", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$sourceKey", SqliteType.Text).Value = SourceKey;
        parameters.Add("$providerId", SqliteType.Text).Value = ProviderId;
        parameters.Add("$parserId", SqliteType.Text).Value = ParserId;
        parameters.Add("$parserContractVersion", SqliteType.Text).Value = ParserContractVersion;
        parameters.Add("$format", SqliteType.Text).Value = Format;
        parameters.Add("$sourceRootLabel", SqliteType.Text).Value = SourceRootLabel;
        parameters.Add("$revisionToken", SqliteType.Text).Value = RevisionToken;
        parameters.Add("$coveredFromUtc", SqliteType.Text).Value = CoveredFromUtc;
        parameters.Add("$coveredThroughUtc", SqliteType.Text).Value = CoveredThroughUtc;
        parameters.Add("$lastAttemptUtc", SqliteType.Text).Value = LastAttemptUtc;
        parameters.Add("$lastStatus", SqliteType.Text).Value = LastStatus;
        parameters.Add("$unitCount", SqliteType.Integer).Value = UnitCount;
        parameters.Add("$recordCount", SqliteType.Integer).Value = RecordCount;
    }
}

/// <summary>Stores when a source was last read without error.</summary>
[StoreSql("INSERT INTO source_checkpoint_success (harness_id, source_key, last_success_utc) VALUES ($harnessId, $sourceKey, $lastSuccessUtc);")]
internal sealed record InsertSourceCheckpointSuccess : IStoreStatement
{
    /// <summary>Harness of the source.</summary>
    public required string HarnessId { get; init => field = StoreValue.NonEmptyText("source_checkpoint_success", "harness_id", value); }

    /// <summary>Key of the source.</summary>
    public required string SourceKey { get; init => field = StoreValue.NonEmptyText("source_checkpoint_success", "source_key", value); }

    /// <summary>The time, as stored text.</summary>
    public required string LastSuccessUtc { get; init => field = StoreValue.NonEmptyText("source_checkpoint_success", "last_success_utc", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$sourceKey", SqliteType.Text).Value = SourceKey;
        parameters.Add("$lastSuccessUtc", SqliteType.Text).Value = LastSuccessUtc;
    }
}

/// <summary>Stores the error of the last read of a source.</summary>
[StoreSql("INSERT INTO source_checkpoint_error (harness_id, source_key, last_error_code) VALUES ($harnessId, $sourceKey, $lastErrorCode);")]
internal sealed record InsertSourceCheckpointError : IStoreStatement
{
    /// <summary>Harness of the source.</summary>
    public required string HarnessId { get; init => field = StoreValue.NonEmptyText("source_checkpoint_error", "harness_id", value); }

    /// <summary>Key of the source.</summary>
    public required string SourceKey { get; init => field = StoreValue.NonEmptyText("source_checkpoint_error", "source_key", value); }

    /// <summary>Code of the error.</summary>
    public required string LastErrorCode { get; init => field = StoreValue.NonEmptyText("source_checkpoint_error", "last_error_code", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$sourceKey", SqliteType.Text).Value = SourceKey;
        parameters.Add("$lastErrorCode", SqliteType.Text).Value = LastErrorCode;
    }
}
