using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories.Statements;
using KyberDash.Domain;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories;

/// <summary>
/// Keeps what the dashboard needs to run rather than what it reports: settings, checkpoints, refresh history,
/// quarantined spans, caches and collected metrics.
/// </summary>
internal sealed class OperationalStore : IOperationalStore
{
    private readonly IStoreDatabase database;
    private readonly IStoreTransactions transactions;

    /// <summary>Creates the store.</summary>
    /// <param name="database">Database the reads run against.</param>
    /// <param name="transactions">Runs the writes.</param>
    public OperationalStore(
        IStoreDatabase database,
        IStoreTransactions transactions)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(transactions);
        this.database = database;
        this.transactions = transactions;
    }

    /// <inheritdoc />
    public SettingsView ReadSettings()
    {
        IReadOnlyList<SettingsView> rows = database.QueryRows(
            new OperatorSettings(),
            static reader => new SettingsView(
                FolderImportScheduled: SqlText.ParseBoolFlag(SqlText.CellText(reader, "scheduled"), "operator_setting_folder_import.scheduled"),
                JobsPaused: SqlText.ParseBoolFlag(SqlText.CellText(reader, "paused"), "operator_setting_jobs.paused"),
                RefreshCadenceMinutes: SqlText.ParseInt32Required(SqlText.CellText(reader, "minutes"), "operator_setting_refresh_cadence.minutes"),
                ReceiverHosted: SqlText.ParseBoolFlag(SqlText.CellText(reader, "hosted"), "operator_setting_receiver.hosted"),
                DashboardPort: SqlText.ParseInt32Required(SqlText.CellText(reader, "port"), "operator_setting_dashboard.port"),
                TextDeletionEnabled: SqlText.ParseBoolFlag(SqlText.CellText(reader, "text_deletion_enabled"), "operator_setting_text_retention.enabled"),
                TextRetentionDays: SqlText.ParseInt32Required(SqlText.CellText(reader, "text_retention_days"), "operator_setting_text_retention.days")));

        if (rows.Count != 1)
        {
            throw new StoredDataException($"Expected single scalar row from operator_setting query, got {rows.Count}.");
        }

        return rows[0];
    }

    /// <inheritdoc />
    public void SaveSettings(SettingsView settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        transactions.Execute(OperationalWriteSql.SaveSettings(settings));
    }

    /// <inheritdoc />
    public StoreStateView? GetStoreState() =>
        database.QueryRows(new StoredVersions(), static reader => new StoreStateView(
            SqlText.ParseInt32Required(SqlText.CellText(reader, "schema_version"), "store_state.schema_version"),
            SqlText.ParseInt32Required(SqlText.CellText(reader, "detector_version"), "store_state.detector_version"))) is [var stored, ..]
            ? stored
            : null;

    /// <inheritdoc />
    public void SetStoreState(StoreStateView state)
    {
        ArgumentNullException.ThrowIfNull(state);
        transactions.Execute([new ReplaceStoreState { SchemaVersion = state.SchemaVersion, DetectorVersion = state.DetectorVersion }]);
    }

    /// <inheritdoc />
    public long GetWriteMarker() =>
        database.QueryRows(new StoredWriteMarker(), static reader => reader.GetInt64(reader.GetOrdinal("records_write_seq"))) is [var stored, ..] ? stored : 0L;

    /// <inheritdoc />
    public void SetWriteMarker(long recordsWriteSeq) =>
        transactions.Execute([new ReplaceWriteMarker { RecordsWriteSeq = recordsWriteSeq }]);

    /// <inheritdoc />
    public string? GetLastCleanAtUtc() =>
        database.QueryRows(new LastClean(), static reader => reader.GetString(reader.GetOrdinal("last_clean_at_utc"))) is [var stored, ..] ? stored : null;

    /// <inheritdoc />
    public void SetLastCleanAtUtc(string lastCleanAtUtc)
    {
        ArgumentNullException.ThrowIfNull(lastCleanAtUtc);
        transactions.Execute([new ReplaceLastClean { LastCleanAtUtc = lastCleanAtUtc }]);
    }

    /// <inheritdoc />
    public int? GetContentRetentionDays() =>
        database.QueryRows(new ContentRetention(), static reader => reader.GetInt32(reader.GetOrdinal("retention_days"))) is [var stored, ..] ? stored : null;

    /// <inheritdoc />
    public void SetContentRetentionDays(int retentionDays) =>
        transactions.Execute([new ReplaceContentRetention { RetentionDays = retentionDays }]);

    /// <inheritdoc />
    public string? GetContentPurgeMarkUtc() =>
        database.QueryRows(new ContentPurgeMark(), static reader => reader.GetString(reader.GetOrdinal("purged_through_utc"))) is [var stored, ..] ? stored : null;

    /// <inheritdoc />
    public void SetContentPurgeMarkUtc(string purgedThroughUtc)
    {
        ArgumentNullException.ThrowIfNull(purgedThroughUtc);
        transactions.Execute([new ReplaceContentPurgeMark { PurgedThroughUtc = purgedThroughUtc }]);
    }

    /// <inheritdoc />
    public ProjectionStateView? GetProjectionState() =>
        database.QueryRows(new StoredProjectionState(), static reader => new ProjectionStateView(
            reader.GetInt32(reader.GetOrdinal("projection_schema_version")),
            reader.GetInt64(reader.GetOrdinal("records_marker")))) is [var stored, ..]
            ? stored
            : null;

    /// <inheritdoc />
    public void SetProjectionState(ProjectionStateView state)
    {
        ArgumentNullException.ThrowIfNull(state);
        transactions.Execute(
        [
            new ReplaceProjectionState
            {
                ProjectionSchemaVersion = state.ProjectionSchemaVersion,
                RecordsMarker = state.RecordsMarker,
            },
        ]);
    }

    /// <inheritdoc />
    public DirtyProjectionState? GetProjectionDirtyState()
    {
        IReadOnlyList<DirtyProjectionRow> rows = database.QueryRows(
            new StaleSessions(),
            static reader =>
            {
                string tag = reader.GetString(reader.GetOrdinal("tag"));
                return tag switch
                {
                    "RNG" => new DirtyProjectionRow(
                        tag,
                        reader.GetInt64(reader.GetOrdinal("value_a")),
                        reader.GetInt64(reader.GetOrdinal("value_b")),
                        string.Empty),
                    "SES" => new DirtyProjectionRow(tag, 0L, 0L, reader.GetString(reader.GetOrdinal("value_a"))),
                    _ => throw new StoredDataException($"Unexpected tag '{tag}' in projection_dirty query."),
                };
            });

        long? fromSeq = null;
        long? toSeq = null;
        List<string> keys = [];

        foreach (DirtyProjectionRow row in rows)
        {
            if (string.Equals(row.Tag, "RNG", StringComparison.Ordinal))
            {
                fromSeq = row.FromSeq;
                toSeq = row.ToSeq;
            }
            else
            {
                keys.Add(row.SessionId);
            }
        }

        if (!fromSeq.HasValue || !toSeq.HasValue)
        {
            return null;
        }

        bool isWildcard = keys.Count == 0;
        return new DirtyProjectionState(
            fromSeq.Value,
            toSeq.Value,
            isWildcard ? null : keys,
            isWildcard);
    }

    /// <inheritdoc />
    public void SetProjectionDirtyState(DirtyProjectionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        transactions.Execute(OperationalWriteSql.SaveDirtyState(state));
    }

    /// <inheritdoc />
    public void ClearProjectionDirtyState() =>
        transactions.Execute([new ClearDirtyRange(), new ClearDirtySessions()]);

    /// <inheritdoc />
    public IReadOnlyList<SessionKeyAlias> ListSessionKeyAliases(string? sessionId = null) =>
        database.QueryRows<SessionKeyAlias>(
            sessionId is null ? new AllSessionKeyAliases() : new SessionKeyAliasesOfSession { SessionId = sessionId },
            static reader => new SessionKeyAlias(
                reader.GetString(reader.GetOrdinal("alias_key")),
                reader.GetString(reader.GetOrdinal("session_id"))));

    /// <inheritdoc />
    public void ReplaceSessionKeyAliases(IEnumerable<SessionKeyAlias> aliases)
    {
        ArgumentNullException.ThrowIfNull(aliases);
        transactions.Execute(OperationalWriteSql.ReplaceAliases(aliases));
    }

    /// <inheritdoc />
    public void UpsertRefreshRun(RefreshRunRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        transactions.Execute(OperationalWriteSql.ReplaceRefreshRun(row));
    }

    /// <inheritdoc />
    public RefreshRunRow? GetRefreshRun(string refreshRunId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshRunId);
        return database.QueryRows(new RefreshRunById { RefreshRunId = refreshRunId }, ReadRefreshRun) is [var run, ..] ? run : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<RefreshRunRow> ListRefreshRuns(int limit = 20)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        return database.QueryRows(new RecentRefreshRuns { Limit = limit }, ReadRefreshRun);
    }

    /// <inheritdoc />
    public SourceCheckpoint? GetSourceCheckpoint(string harnessId, string sourceKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(harnessId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceKey);
        SourceCheckpointByKey statement = new() { HarnessId = harnessId, SourceKey = sourceKey };
        return database.QueryRows(statement, ReadSourceCheckpoint) is [var checkpoint, ..] ? checkpoint : null;
    }

    /// <inheritdoc />
    public void UpsertSourceCheckpoint(SourceCheckpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        transactions.Execute(OperationalWriteSql.ReplaceCheckpoint(checkpoint));
    }

    /// <inheritdoc />
    public IReadOnlyList<SourceCheckpoint> ListSourceCheckpoints(string? harnessId = null) =>
        database.QueryRows(
            harnessId is null ? new AllSourceCheckpoints() : new SourceCheckpointsOfHarness { HarnessId = harnessId },
            ReadSourceCheckpoint);

    /// <inheritdoc />
    public StoredIngestProblem? GetIngestProblem(long problemId) =>
        database.QueryRows(new IngestProblemById { ProblemId = problemId }, ReadIngestProblem) is [var problem, ..] ? problem : null;

    /// <inheritdoc />
    public IReadOnlyList<StoredIngestProblem> ListIngestProblems(
        string? harnessId = null,
        string? spanId = null,
        int? limit = null,
        int? offset = null)
    {
        PageWindow window = PageWindow.Of(limit, offset);
        return database.QueryRows<StoredIngestProblem>(
            (harnessId, spanId) switch
            {
                (null, null) => new AllIngestProblems { Window = window },
                (_, null) => new IngestProblemsOfHarness { HarnessId = harnessId, Window = window },
                _ => new IngestProblemsOfSpan { SpanId = spanId, HarnessId = harnessId, Window = window },
            },
            ReadIngestProblem);
    }

    /// <inheritdoc />
    public int CountIngestProblems(string? harnessId = null) =>
        database.QueryRows(
            harnessId is null ? new CountIngestProblems() : new CountIngestProblemsOfHarness { HarnessId = harnessId },
            static reader => reader.GetInt32(reader.GetOrdinal("problem_count")))[0];

    /// <inheritdoc />
    public void PutQuarantinedSpan(StoredQuarantinedSpan span)
    {
        ArgumentNullException.ThrowIfNull(span);
        ArgumentNullException.ThrowIfNull(span.ObservedNamespaces);
        transactions.Execute(OperationalWriteSql.ReplaceQuarantinedSpan(span));
    }

    /// <inheritdoc />
    public StoredQuarantinedSpan? GetQuarantinedSpan(string spanId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(spanId);
        return QueryQuarantinedSpans(new QuarantinedSpanById { SpanId = spanId }) is [var span, ..] ? span : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredQuarantinedSpan> ListQuarantinedSpans(
        string? harnessId = null,
        int? limit = null,
        int? offset = null)
    {
        PageWindow window = PageWindow.Of(limit, offset);
        return QueryQuarantinedSpans(
            harnessId is null
                ? new AllQuarantinedSpans { Window = window }
                : new QuarantinedSpansOfHarness { HarnessId = harnessId, Window = window });
    }

    /// <inheritdoc />
    public int CountQuarantinedSpans(string? harnessId = null) =>
        database.QueryRows(
            harnessId is null ? new CountQuarantinedSpans() : new CountQuarantinedSpansOfHarness { HarnessId = harnessId },
            static reader => reader.GetInt32(reader.GetOrdinal("span_count")))[0];

    /// <inheritdoc />
    public IReadOnlyList<StoredQuarantineReasonCount> CountQuarantinedSpansByReason() =>
        database.QueryRows(
            new QuarantineReasonCounts(),
            static reader => new StoredQuarantineReasonCount(
                reader.GetString(reader.GetOrdinal("reason")),
                reader.GetInt32(reader.GetOrdinal("span_count"))));

    /// <inheritdoc />
    public long? GetCachedTokenCount(string hash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hash);
        IReadOnlyList<long> counts = database.QueryRows(
            new CachedTokenCount { Hash = hash },
            static reader => reader.GetInt64(reader.GetOrdinal("token_count")));
        return counts is [var count, ..] ? count : null;
    }

    /// <inheritdoc />
    public void PutCachedTokenCounts(IEnumerable<StoredTokenCacheEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        transactions.Execute(OperationalWriteSql.ReplaceTokenCounts(entries));
    }

    /// <inheritdoc />
    public StoredModelCatalogSnapshot GetModelContextWindowCatalog()
    {
        string status = database.QueryRows(new ModelCatalogStatus(), static reader => reader.GetString(reader.GetOrdinal("status"))) is [var stored, ..]
            ? stored
            : "empty";
        IReadOnlyList<StoredModelCatalogVendorStatus> vendors = database.QueryRows(
            new ModelCatalogVendors(),
            static reader => new StoredModelCatalogVendorStatus(
                reader.GetString(reader.GetOrdinal("vendor")),
                reader.GetString(reader.GetOrdinal("status")),
                SqlText.ReadNullableString(reader, "last_refresh_at_utc"),
                SqlText.ReadNullableString(reader, "last_error")));

        IReadOnlyList<StoredModelContextWindowEntry> entries = database.QueryRows(
            new ModelCatalogEntries(),
            static reader => new StoredModelContextWindowEntry(
                reader.GetString(reader.GetOrdinal("lookup_id")),
                reader.GetString(reader.GetOrdinal("canonical_model_id")),
                reader.GetInt32(reader.GetOrdinal("context_window")),
                reader.GetString(reader.GetOrdinal("vendor")),
                new Uri(reader.GetString(reader.GetOrdinal("documentation_url")), UriKind.RelativeOrAbsolute),
                reader.GetString(reader.GetOrdinal("retrieved_at_utc")),
                SqlText.ReadNullableString(reader, "source_revision")));

        return new StoredModelCatalogSnapshot(status, vendors, entries);
    }

    /// <inheritdoc />
    public void ReplaceModelContextWindowCatalog(StoredModelCatalogSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(snapshot.Vendors);
        ArgumentNullException.ThrowIfNull(snapshot.Entries);
        transactions.Execute(OperationalWriteSql.ReplaceModelCatalog(snapshot));
    }

    /// <inheritdoc />
    public void PutMetricPoints(IEnumerable<StoredMetricPoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        transactions.Execute(OperationalWriteSql.UpsertMetricPoints(points));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredMetricPoint> ListMetricPoints(string? name = null, int? limit = null)
    {
        PageWindow window = PageWindow.Of(limit, offset: null);
        return database.QueryRows<StoredMetricPoint>(
            name is null ? new AllMetricPoints { Window = window } : new MetricPointsByName { Name = name, Window = window },
            static reader => new StoredMetricPoint(
                reader.GetString(reader.GetOrdinal("point_key")),
                reader.GetString(reader.GetOrdinal("name")),
                reader.GetString(reader.GetOrdinal("kind")),
                SqlText.ReadNullableString(reader, "unit"),
                reader.IsDBNull(reader.GetOrdinal("aggregation_temporality")) ? null : reader.GetInt32(reader.GetOrdinal("aggregation_temporality")),
                SqlText.ReadNullableString(reader, "time_unix_nano"),
                SqlText.ReadNullableString(reader, "start_time_unix_nano"),
                SqlText.ReadNullableString(reader, "timestamp_utc"),
                SqlText.ReadNullableDouble(reader, "value"),
                SqlText.ReadNullableInt64(reader, "point_count"),
                SqlText.ReadNullableDouble(reader, "point_sum"),
                SqlText.ReadNullableString(reader, "source")));
    }

    /// <inheritdoc />
    public void RecordIngest(string source, int count, string timestampUtc)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(timestampUtc);
        transactions.Execute([new InsertIngestLog { Source = source, RecordCount = count, TimestampUtc = timestampUtc }]);
    }

    /// <inheritdoc />
    public IReadOnlyList<IngestSourceTotal> ListIngestSourceTotals() =>
        database.QueryRows(
            new IngestSourceTotals(),
            static reader => new IngestSourceTotal(
                reader.GetString(reader.GetOrdinal("source")),
                reader.GetInt64(reader.GetOrdinal("total_count")),
                reader.GetString(reader.GetOrdinal("last_at_utc"))));

    /// <inheritdoc />
    public void PutRecordProvenance(IEnumerable<RecordProvenanceRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        transactions.Execute(OperationalWriteSql.ReplaceProvenance(rows));
    }

    /// <inheritdoc />
    public IReadOnlyList<RecordProvenanceRow> ListRecordProvenance(string harnessId, string sourceKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(harnessId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceKey);

        return database.QueryRows(
            new RecordProvenanceOfSource { HarnessId = harnessId, SourceKey = sourceKey },
            static reader => new RecordProvenanceRow(
                reader.GetString(reader.GetOrdinal("span_id")),
                reader.GetString(reader.GetOrdinal("harness_id")),
                reader.GetString(reader.GetOrdinal("source_key")),
                SqlText.ReadNullableString(reader, "native_session_id"),
                SqlText.ReadNullableString(reader, "native_record_id"),
                reader.GetString(reader.GetOrdinal("source_revision")),
                reader.GetString(reader.GetOrdinal("parser_version")),
                reader.GetString(reader.GetOrdinal("imported_at_utc")),
                reader.GetString(reader.GetOrdinal("location_token"))));
    }

    private static RefreshRunRow ReadRefreshRun(SqliteDataReader reader) => new(
        reader.GetString(reader.GetOrdinal("refresh_run_id")),
        reader.GetString(reader.GetOrdinal("started_at_utc")),
        SqlText.ReadNullableString(reader, "completed_at_utc"),
        reader.GetString(reader.GetOrdinal("status")),
        reader.GetInt32(reader.GetOrdinal("pid")),
        reader.GetString(reader.GetOrdinal("trigger")),
        SqlText.ReadNullableString(reader, "summary"),
        reader.IsDBNull(reader.GetOrdinal("history_weeks")) ? null : reader.GetInt32(reader.GetOrdinal("history_weeks")));

    private static SourceCheckpoint ReadSourceCheckpoint(SqliteDataReader reader) => new(
        reader.GetString(reader.GetOrdinal("harness_id")),
        reader.GetString(reader.GetOrdinal("source_key")),
        reader.GetString(reader.GetOrdinal("provider_id")),
        reader.GetString(reader.GetOrdinal("parser_id")),
        reader.GetString(reader.GetOrdinal("parser_contract_version")),
        reader.GetString(reader.GetOrdinal("format")),
        reader.GetString(reader.GetOrdinal("source_root_label")),
        reader.GetString(reader.GetOrdinal("revision_token")),
        reader.GetString(reader.GetOrdinal("covered_from_utc")),
        reader.GetString(reader.GetOrdinal("covered_through_utc")),
        reader.GetString(reader.GetOrdinal("last_attempt_utc")),
        SqlText.ReadNullableString(reader, "last_success_utc"),
        reader.GetString(reader.GetOrdinal("last_status")),
        SqlText.ReadNullableString(reader, "last_error_code"),
        reader.GetInt32(reader.GetOrdinal("unit_count")),
        reader.GetInt32(reader.GetOrdinal("record_count")));

    private static StoredIngestProblem ReadIngestProblem(SqliteDataReader reader)
    {
        CollectedProblem problem = new(
            reader.GetString(reader.GetOrdinal("problem_key")),
            reader.GetString(reader.GetOrdinal("severity")),
            reader.GetString(reader.GetOrdinal("code")),
            reader.GetString(reader.GetOrdinal("message")),
            SqlText.ReadNullableString(reader, "span_id"),
            SqlText.ReadNullableString(reader, "location"),
            SqlText.ReadNullableString(reader, "session_id"),
            SqlText.ReadNullableString(reader, "harness_id"),
            SqlText.ReadNullableString(reader, "timestamp_utc"),
            SqlText.ReadNullableString(reader, "stack"));
        return new StoredIngestProblem(reader.GetInt64(reader.GetOrdinal("problem_id")), problem);
    }

    private IReadOnlyList<StoredQuarantinedSpan> QueryQuarantinedSpans(IStoreStatement statement)
    {
        IReadOnlyList<QuarantinedSpanRow> rows = database.QueryRows(
            statement,
            static reader =>
            {
                string tag = reader.GetString(reader.GetOrdinal("tag"));
                return tag switch
                {
                    "QSP" => new QuarantinedSpanRow(
                        tag,
                        reader.GetString(reader.GetOrdinal("span_id")),
                        reader.GetString(reader.GetOrdinal("text")),
                        SqlText.ReadNullableString(reader, "source"),
                        SqlText.ReadNullableString(reader, "name"),
                        SqlText.ReadNullableString(reader, "timestamp_utc"),
                        SqlText.ReadNullableString(reader, "harness_id")),
                    "QNS" => new QuarantinedSpanRow(
                        tag,
                        reader.GetString(reader.GetOrdinal("span_id")),
                        reader.GetString(reader.GetOrdinal("text")),
                        null,
                        null,
                        null,
                        null),
                    _ => throw new StoredDataException($"Unexpected tag '{tag}' in quarantined_span query."),
                };
            });

        List<StoredQuarantinedSpan> results = [];
        Dictionary<string, List<string>> namespacesBySpan = new(StringComparer.Ordinal);

        foreach (QuarantinedSpanRow row in rows)
        {
            if (string.Equals(row.Tag, "QSP", StringComparison.Ordinal))
            {
                List<string> nsList = [];
                namespacesBySpan[row.SpanId] = nsList;
                results.Add(new StoredQuarantinedSpan(
                    row.SpanId,
                    row.Text,
                    nsList,
                    row.Source,
                    row.Name,
                    row.TimestampUtc,
                    row.HarnessId));
            }
            else if (namespacesBySpan.TryGetValue(row.SpanId, out List<string>? list))
            {
                list.Add(row.Text);
            }
        }

        return results;
    }

    private sealed record DirtyProjectionRow(string Tag, long FromSeq, long ToSeq, string SessionId);

    private sealed record QuarantinedSpanRow(
        string Tag,
        string SpanId,
        string Text,
        string? Source,
        string? Name,
        string? TimestampUtc,
        string? HarnessId);
}
