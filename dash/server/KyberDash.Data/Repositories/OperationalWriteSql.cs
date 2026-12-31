using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using KyberDash.Data.Repositories.Statements;
using KyberDash.Domain;

namespace KyberDash.Data.Repositories;

/// <summary>The statements that store the dashboard's own state. Each list runs in one transaction.</summary>
internal static class OperationalWriteSql
{
    internal static IReadOnlyList<IStoreStatement> SaveSettings(SettingsView settings) =>
    [
        new SaveFolderImportSetting { Scheduled = settings.FolderImportScheduled },
        new SaveJobsSetting { Paused = settings.JobsPaused },
        new SaveRefreshCadenceSetting { Minutes = settings.RefreshCadenceMinutes },
        new SaveReceiverSetting { Hosted = settings.ReceiverHosted },
        new SaveDashboardSetting { Port = settings.DashboardPort },
        new SaveTextRetentionSetting { Enabled = settings.TextDeletionEnabled, Days = settings.TextRetentionDays },
    ];

    internal static IReadOnlyList<IStoreStatement> SaveDirtyState(DirtyProjectionState state)
    {
        List<IStoreStatement> batch =
        [
            new ReplaceDirtyRange { FromSeq = state.FromSeq, ToSeq = state.ToSeq },
            new ClearDirtySessions(),
        ];

        if (!state.IsWildcard && state.Keys is not null)
        {
            HashSet<string> seenKeys = new(StringComparer.Ordinal);
            foreach (string key in state.Keys)
            {
                batch.Add(new InsertDirtySession { SessionId = key });
                RequireNew(seenKeys, key, $"Duplicate session_id '{key}' in projection_dirty_session.");
            }
        }

        return batch;
    }

    internal static IReadOnlyList<IStoreStatement> ReplaceAliases(IEnumerable<SessionKeyAlias> aliases)
    {
        List<IStoreStatement> batch = [new ClearSessionKeyAliases()];
        HashSet<string> seenAliases = new(StringComparer.Ordinal);
        foreach (SessionKeyAlias alias in aliases)
        {
            ArgumentNullException.ThrowIfNull(alias);
            batch.Add(new InsertSessionKeyAlias { AliasKey = alias.AliasKey, SessionId = alias.SessionId });
            RequireNew(seenAliases, alias.AliasKey, $"Duplicate alias_key '{alias.AliasKey}' in session_key_alias.");
        }

        return batch;
    }

    internal static IReadOnlyList<IStoreStatement> ReplaceRefreshRun(RefreshRunRow row)
    {
        List<IStoreStatement> batch =
        [
            new DeleteRefreshRun { RefreshRunId = row.Id },
            new InsertRefreshRun
            {
                RefreshRunId = row.Id,
                StartedAtUtc = row.StartedAt,
                Status = row.Status,
                Pid = row.Pid,
                Trigger = row.Trigger,
            },
        ];

        if (row.HistoryWeeks.HasValue)
        {
            batch.Add(new InsertRefreshRunHistoryWindow { RefreshRunId = row.Id, HistoryWeeks = row.HistoryWeeks.Value });
        }

        if (row.CompletedAt is not null)
        {
            batch.Add(new InsertRefreshRunCompletion { RefreshRunId = row.Id, CompletedAtUtc = row.CompletedAt });
        }

        if (row.Summary is not null)
        {
            batch.Add(new InsertRefreshRunSummary { RefreshRunId = row.Id, Summary = row.Summary });
        }

        return batch;
    }

    internal static IReadOnlyList<IStoreStatement> ReplaceCheckpoint(SourceCheckpoint checkpoint)
    {
        string harness = checkpoint.HarnessId;
        string source = checkpoint.SourceKey;
        List<IStoreStatement> batch =
        [
            new DeleteSourceCheckpoint { HarnessId = harness, SourceKey = source },
            new InsertSourceCheckpoint
            {
                HarnessId = harness,
                SourceKey = source,
                ProviderId = checkpoint.ProviderId,
                ParserId = checkpoint.ParserId,
                ParserContractVersion = checkpoint.ParserContractVersion,
                Format = checkpoint.Format,
                SourceRootLabel = checkpoint.SourceRootLabel,
                RevisionToken = checkpoint.RevisionToken,
                CoveredFromUtc = checkpoint.CoveredFromUtc,
                CoveredThroughUtc = checkpoint.CoveredThroughUtc,
                LastAttemptUtc = checkpoint.LastAttemptUtc,
                LastStatus = checkpoint.LastStatus,
                UnitCount = checkpoint.UnitCount,
                RecordCount = checkpoint.RecordCount,
            },
        ];

        if (checkpoint.LastSuccessUtc is not null)
        {
            batch.Add(new InsertSourceCheckpointSuccess { HarnessId = harness, SourceKey = source, LastSuccessUtc = checkpoint.LastSuccessUtc });
        }

        if (checkpoint.LastErrorCode is not null)
        {
            batch.Add(new InsertSourceCheckpointError { HarnessId = harness, SourceKey = source, LastErrorCode = checkpoint.LastErrorCode });
        }

        return batch;
    }

    internal static IReadOnlyList<IStoreStatement> ReplaceQuarantinedSpan(StoredQuarantinedSpan span)
    {
        string spanId = span.SpanId;
        List<IStoreStatement> batch =
        [
            new DeleteQuarantinedSpan { SpanId = spanId },
            new InsertQuarantinedSpan { SpanId = spanId, Reason = span.Reason },
        ];

        HashSet<string> seenNamespaces = new(StringComparer.Ordinal);
        foreach (string name in span.ObservedNamespaces)
        {
            batch.Add(new InsertQuarantinedSpanNamespace { SpanId = spanId, NamespaceName = name });
            RequireNew(seenNamespaces, name, $"Duplicate namespace_name '{name}' for quarantined_span '{spanId}'.");
        }

        if (span.Source is not null)
        {
            batch.Add(new InsertQuarantinedSpanSource { SpanId = spanId, Source = span.Source });
        }

        if (span.Name is not null)
        {
            batch.Add(new InsertQuarantinedSpanName { SpanId = spanId, Name = span.Name });
        }

        if (span.TimestampUtc is not null)
        {
            batch.Add(new InsertQuarantinedSpanTimestamp { SpanId = spanId, TimestampUtc = span.TimestampUtc });
        }

        if (span.HarnessId is not null)
        {
            batch.Add(new InsertQuarantinedSpanHarness { SpanId = spanId, HarnessId = span.HarnessId });
        }

        return batch;
    }

    internal static IReadOnlyList<IStoreStatement> ReplaceTokenCounts(IEnumerable<StoredTokenCacheEntry> entries)
    {
        List<IStoreStatement> batch = [];
        foreach (StoredTokenCacheEntry entry in entries)
        {
            ArgumentNullException.ThrowIfNull(entry);
            batch.Add(new DeleteTokenCache { Hash = entry.Hash });
            batch.Add(new InsertTokenCache { Hash = entry.Hash, TokenCount = entry.TokenCount });
            if (entry.ModelId is not null)
            {
                batch.Add(new InsertTokenCacheModel { Hash = entry.Hash, ModelId = entry.ModelId });
            }
        }

        return batch;
    }

    internal static IReadOnlyList<IStoreStatement> ReplaceModelCatalog(StoredModelCatalogSnapshot snapshot)
    {
        List<IStoreStatement> batch = [new ReplaceModelCatalogStatus { Status = snapshot.Status }, new ClearModelCatalogVendors()];
        HashSet<string> seenVendors = new(StringComparer.Ordinal);
        foreach (StoredModelCatalogVendorStatus vendor in snapshot.Vendors)
        {
            ArgumentNullException.ThrowIfNull(vendor);
            AppendVendor(batch, vendor, seenVendors);
        }

        batch.Add(new ClearModelCatalogEntries());
        HashSet<string> seenLookupIds = new(StringComparer.Ordinal);
        foreach (StoredModelContextWindowEntry entry in snapshot.Entries)
        {
            ArgumentNullException.ThrowIfNull(entry);
            AppendModel(batch, entry, seenLookupIds);
        }

        return batch;
    }

    internal static IReadOnlyList<IStoreStatement> UpsertMetricPoints(IEnumerable<StoredMetricPoint> points)
    {
        List<IStoreStatement> batch = [];
        foreach (StoredMetricPoint point in points)
        {
            ArgumentNullException.ThrowIfNull(point);
            string key = point.PointKey;
            batch.Add(new UpsertMetricPoint { PointKey = key, Name = point.Name, Kind = point.Kind });
            batch.Add(new DeleteMetricPointUnit { PointKey = key });
            batch.Add(new DeleteMetricPointTemporality { PointKey = key });
            batch.Add(new DeleteMetricPointTime { PointKey = key });
            batch.Add(new DeleteMetricPointStartTime { PointKey = key });
            batch.Add(new DeleteMetricPointTimestamp { PointKey = key });
            batch.Add(new DeleteMetricPointValue { PointKey = key });
            batch.Add(new DeleteMetricPointCount { PointKey = key });
            batch.Add(new DeleteMetricPointSum { PointKey = key });
            batch.Add(new DeleteMetricPointSource { PointKey = key });
            AppendMetricPointDetails(batch, point);
        }

        return batch;
    }

    internal static IReadOnlyList<IStoreStatement> ReplaceProvenance(IEnumerable<RecordProvenanceRow> rows)
    {
        List<IStoreStatement> batch = [];
        foreach (RecordProvenanceRow row in rows)
        {
            ArgumentNullException.ThrowIfNull(row);
            batch.Add(new DeleteRecordProvenance { SpanId = row.SpanId });
            batch.Add(new InsertRecordProvenance
            {
                SpanId = row.SpanId,
                HarnessId = row.HarnessId,
                SourceKey = row.SourceKey,
                SourceRevision = row.SourceRevision,
                ParserVersion = row.ParserVersion,
                ImportedAtUtc = row.ImportedAtUtc,
                LocationToken = row.LocationToken,
            });

            if (row.NativeSessionId is not null)
            {
                batch.Add(new InsertRecordProvenanceNativeSession { SpanId = row.SpanId, NativeSessionId = row.NativeSessionId });
            }

            if (row.NativeRecordId is not null)
            {
                batch.Add(new InsertRecordProvenanceNativeRecord { SpanId = row.SpanId, NativeRecordId = row.NativeRecordId });
            }
        }

        return batch;
    }

    private static void AppendVendor(List<IStoreStatement> batch, StoredModelCatalogVendorStatus vendor, HashSet<string> seenVendors)
    {
        batch.Add(new InsertModelCatalogVendor { Vendor = vendor.Vendor, Status = vendor.Status });
        RequireNew(seenVendors, vendor.Vendor, $"Duplicate vendor '{vendor.Vendor}' in model_context_window_catalog_vendor.");

        if (vendor.LastRefreshAtUtc is not null)
        {
            batch.Add(new InsertModelCatalogVendorRefresh { Vendor = vendor.Vendor, LastRefreshAtUtc = vendor.LastRefreshAtUtc });
        }

        if (vendor.LastError is not null)
        {
            batch.Add(new InsertModelCatalogVendorError { Vendor = vendor.Vendor, LastError = vendor.LastError });
        }
    }

    private static void AppendModel(List<IStoreStatement> batch, StoredModelContextWindowEntry entry, HashSet<string> seenLookupIds)
    {
        batch.Add(new InsertModelCatalogEntry
        {
            LookupId = entry.LookupId,
            CanonicalModelId = entry.CanonicalModelId,
            ContextWindow = entry.ContextWindow,
            Vendor = entry.Vendor,
            DocumentationUrl = StoreValue.NonEmptyText("model_context_window_catalog", "documentation_url", entry.DocumentationUrl?.ToString()),
            RetrievedAtUtc = entry.RetrievedAtUtc,
        });
        RequireNew(seenLookupIds, entry.LookupId, $"Duplicate lookup_id '{entry.LookupId}' in model_context_window_catalog.");

        if (entry.SourceRevision is not null)
        {
            batch.Add(new InsertModelCatalogSourceRevision { LookupId = entry.LookupId, SourceRevision = entry.SourceRevision });
        }
    }

    private static void AppendMetricPointDetails(List<IStoreStatement> batch, StoredMetricPoint point)
    {
        string key = point.PointKey;
        if (point.Unit is not null)
        {
            batch.Add(new InsertMetricPointUnit { PointKey = key, Unit = point.Unit });
        }

        if (point.AggregationTemporality.HasValue)
        {
            batch.Add(new InsertMetricPointTemporality { PointKey = key, AggregationTemporality = point.AggregationTemporality.Value });
        }

        if (point.TimeUnixNano is not null)
        {
            batch.Add(new InsertMetricPointTime { PointKey = key, TimeUnixNano = point.TimeUnixNano });
        }

        if (point.StartTimeUnixNano is not null)
        {
            batch.Add(new InsertMetricPointStartTime { PointKey = key, StartTimeUnixNano = point.StartTimeUnixNano });
        }

        if (point.TimestampUtc is not null)
        {
            batch.Add(new InsertMetricPointTimestamp { PointKey = key, TimestampUtc = point.TimestampUtc });
        }

        if (point.Value.HasValue)
        {
            batch.Add(new InsertMetricPointValue { PointKey = key, Value = point.Value.Value });
        }

        if (point.PointCount.HasValue)
        {
            batch.Add(new InsertMetricPointCount { PointKey = key, PointCount = point.PointCount.Value });
        }

        if (point.PointSum.HasValue)
        {
            batch.Add(new InsertMetricPointSum { PointKey = key, PointSum = point.PointSum.Value });
        }

        if (point.Source is not null)
        {
            batch.Add(new InsertMetricPointSource { PointKey = key, Source = point.Source });
        }
    }

    private static void RequireNew(HashSet<string> seen, string key, string message)
    {
        if (!seen.Add(key))
        {
            throw new DashValidationException(StoreErrorCodes.ConstraintViolatedCode, message);
        }
    }
}
