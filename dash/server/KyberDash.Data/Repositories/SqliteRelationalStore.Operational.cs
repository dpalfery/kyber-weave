using System.Numerics;
using System.Text;
using KyberDash.Contracts.Repositories;
using KyberDash.Domain;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories;

public partial class SqliteRelationalStore : IOperationalStore
{
    /// <inheritdoc />
    public SettingsView ReadSettings() =>
        operational.ReadSettings();

    /// <inheritdoc />
    public void SaveSettings(SettingsView settings) =>
        operational.SaveSettings(settings);

    /// <inheritdoc />
    public StoreStateView? GetStoreState() =>
        operational.GetStoreState();

    /// <inheritdoc />
    public void SetStoreState(StoreStateView state) =>
        operational.SetStoreState(state);

    /// <inheritdoc />
    public long GetWriteMarker() =>
        operational.GetWriteMarker();

    /// <inheritdoc />
    public void SetWriteMarker(long recordsWriteSeq) =>
        operational.SetWriteMarker(recordsWriteSeq);

    /// <inheritdoc />
    public string? GetLastCleanAtUtc() =>
        operational.GetLastCleanAtUtc();

    /// <inheritdoc />
    public void SetLastCleanAtUtc(string lastCleanAtUtc) =>
        operational.SetLastCleanAtUtc(lastCleanAtUtc);

    /// <inheritdoc />
    public int? GetContentRetentionDays() =>
        operational.GetContentRetentionDays();

    /// <inheritdoc />
    public void SetContentRetentionDays(int retentionDays) =>
        operational.SetContentRetentionDays(retentionDays);

    /// <inheritdoc />
    public string? GetContentPurgeMarkUtc() =>
        operational.GetContentPurgeMarkUtc();

    /// <inheritdoc />
    public void SetContentPurgeMarkUtc(string purgedThroughUtc) =>
        operational.SetContentPurgeMarkUtc(purgedThroughUtc);

    /// <inheritdoc />
    public ProjectionStateView? GetProjectionState() =>
        operational.GetProjectionState();

    /// <inheritdoc />
    public void SetProjectionState(ProjectionStateView state) =>
        operational.SetProjectionState(state);

    /// <inheritdoc />
    public DirtyProjectionState? GetProjectionDirtyState() =>
        operational.GetProjectionDirtyState();

    /// <inheritdoc />
    public void SetProjectionDirtyState(DirtyProjectionState state) =>
        operational.SetProjectionDirtyState(state);

    /// <inheritdoc />
    public void ClearProjectionDirtyState() =>
        operational.ClearProjectionDirtyState();

    /// <inheritdoc />
    public IReadOnlyList<SessionKeyAlias> ListSessionKeyAliases(string? sessionId = null) =>
        operational.ListSessionKeyAliases(sessionId);

    /// <inheritdoc />
    public void ReplaceSessionKeyAliases(IEnumerable<SessionKeyAlias> aliases) =>
        operational.ReplaceSessionKeyAliases(aliases);

    /// <inheritdoc />
    public void UpsertRefreshRun(RefreshRunRow row) =>
        operational.UpsertRefreshRun(row);

    /// <inheritdoc />
    public RefreshRunRow? GetRefreshRun(string refreshRunId) =>
        operational.GetRefreshRun(refreshRunId);

    /// <inheritdoc />
    public IReadOnlyList<RefreshRunRow> ListRefreshRuns(int limit = 20) =>
        operational.ListRefreshRuns(limit);

    /// <inheritdoc />
    public SourceCheckpoint? GetSourceCheckpoint(string harnessId, string sourceKey) =>
        operational.GetSourceCheckpoint(harnessId, sourceKey);

    /// <inheritdoc />
    public void UpsertSourceCheckpoint(SourceCheckpoint checkpoint) =>
        operational.UpsertSourceCheckpoint(checkpoint);

    /// <inheritdoc />
    public IReadOnlyList<SourceCheckpoint> ListSourceCheckpoints(string? harnessId = null) =>
        operational.ListSourceCheckpoints(harnessId);

    /// <inheritdoc />
    public StoredIngestProblem? GetIngestProblem(long problemId) =>
        operational.GetIngestProblem(problemId);

    /// <inheritdoc />
    public IReadOnlyList<StoredIngestProblem> ListIngestProblems(
        string? harnessId = null,
        string? spanId = null,
        int? limit = null,
        int? offset = null) =>
        operational.ListIngestProblems(harnessId, spanId, limit, offset);

    /// <inheritdoc />
    public int CountIngestProblems(string? harnessId = null) =>
        operational.CountIngestProblems(harnessId);

    /// <inheritdoc />
    public void PutQuarantinedSpan(StoredQuarantinedSpan span) =>
        operational.PutQuarantinedSpan(span);

    /// <inheritdoc />
    public StoredQuarantinedSpan? GetQuarantinedSpan(string spanId) =>
        operational.GetQuarantinedSpan(spanId);

    /// <inheritdoc />
    public IReadOnlyList<StoredQuarantinedSpan> ListQuarantinedSpans(
        string? harnessId = null,
        int? limit = null,
        int? offset = null) =>
        operational.ListQuarantinedSpans(harnessId, limit, offset);

    /// <inheritdoc />
    public int CountQuarantinedSpans(string? harnessId = null) =>
        operational.CountQuarantinedSpans(harnessId);

    /// <inheritdoc />
    public long? GetCachedTokenCount(string hash) =>
        operational.GetCachedTokenCount(hash);

    /// <inheritdoc />
    public void PutCachedTokenCounts(IEnumerable<StoredTokenCacheEntry> entries) =>
        operational.PutCachedTokenCounts(entries);

    /// <inheritdoc />
    public StoredModelCatalogSnapshot GetModelContextWindowCatalog() =>
        operational.GetModelContextWindowCatalog();

    /// <inheritdoc />
    public void ReplaceModelContextWindowCatalog(StoredModelCatalogSnapshot snapshot) =>
        operational.ReplaceModelContextWindowCatalog(snapshot);

    /// <inheritdoc />
    public void PutMetricPoints(IEnumerable<StoredMetricPoint> points) =>
        operational.PutMetricPoints(points);

    /// <inheritdoc />
    public IReadOnlyList<StoredMetricPoint> ListMetricPoints(string? name = null, int? limit = null) =>
        operational.ListMetricPoints(name, limit);

    /// <inheritdoc />
    public void RecordIngest(string source, int count, string timestampUtc) =>
        operational.RecordIngest(source, count, timestampUtc);

    /// <inheritdoc />
    public IReadOnlyList<IngestLogEntry> ListIngestLog(string? source = null) =>
        operational.ListIngestLog(source);

    /// <inheritdoc />
    public void PutRecordProvenance(IEnumerable<RecordProvenanceRow> rows) =>
        operational.PutRecordProvenance(rows);

    /// <inheritdoc />
    public IReadOnlyList<RecordProvenanceRow> ListRecordProvenance(string harnessId, string sourceKey) =>
        operational.ListRecordProvenance(harnessId, sourceKey);

    /// <inheritdoc />
    public void Vacuum() => lifecycle.Vacuum();

    private static string CellText(SqliteDataReader reader, string columnName) =>
        SqlText.CellText(reader, columnName);

    private static void RequirePositiveInt(int value, string tableName, string columnName) =>
        SqlText.RequirePositiveInt(value, tableName, columnName);

    private static void RequireNonNegative<T>(T value, string tableName, string columnName)
        where T : INumberBase<T> =>
        SqlText.RequireNonNegative<T>(value, tableName, columnName);

    private static void RequireRangeInt(int value, int min, int max, string tableName, string columnName) =>
        SqlText.RequireRangeInt(value, min, max, tableName, columnName);

    private static void AppendLimitOffset(
        StringBuilder sql,
        Dictionary<string, object?> parameters,
        int? limit,
        int? offset) =>
        SqlText.AppendLimitOffset(sql, parameters, limit, offset);

    private static Dictionary<string, object?> NewParameters() =>
        SqlText.NewParameters();
}
