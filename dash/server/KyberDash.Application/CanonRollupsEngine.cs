using System.Globalization;
using System.Text;
using System.Text.Json;
using KyberDash.Contracts.Repositories;
using KyberDash.Domain;

namespace KyberDash.Application;

/// <summary>
/// Projects per-harness efficiency rollups with honest unobservability (<c>not_measurable</c>
/// instead of zero) over the relational store contracts, and computes run scorecards and
/// comparisons.
/// </summary>
/// <remarks>
/// <para>
/// The primary constructor projects rollups typed: it reads sessions and read-time aggregates
/// through <see cref="IRelationalStoreReader"/> and writes <c>harness_rollup</c> rows with one
/// <c>harness_rollup_metric</c> row per measurable dimension through <see cref="IProjectionStore"/>.
/// Harnesses without sessions leave no rollup or metric rows behind (never zero-valued filler),
/// and the BL-3 pruned identities (<c>aider</c>, <c>windsurf</c>) are excluded even when observed.
/// </para>
/// </remarks>
public class CanonRollupsEngine
{
    private const string NoRollupReason =
        "No live rollup: harness observed on runs but not yet aggregated";

    /// <summary>Sessions whose records are held in memory at once while their totals are read.</summary>
    private const int SessionTotalsBatchSize = 100;

    private static readonly JsonSerializerOptions CamelCaseJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Default inactivity window (30 minutes in milliseconds) for heuristic run grouping.</summary>
    public const long DefaultInactivityWindowMs = 30L * 60L * 1000L;

    /// <summary>Ordered coverage dimensions evaluated per harness.</summary>
    public static IReadOnlyList<string> CoverageDimensions { get; } =
    [
        "token_usage",
        "cache_hit_rate",
        "prefix_stability",
        "tool_yield",
        "delegation_overhead",
        "context_pressure",
    ];

    private static readonly string[] RunIdAttributeKeys =
    [
        "gen_ai.run.id",
        "run.id",
        "run_id",
        "runId",
        "gen_ai.workflow.id",
        "workflow.id",
        "workflow_id",
        "task.id",
        "task_id",
    ];

    private static readonly string[] WorkingDirectoryAttributeKeys =
    [
        "process.working_directory",
        "working_directory",
        "cwd",
        "workspace.root",
        "project.path",
        "vcs.repository.name",
        "repo",
    ];

    /// <summary>Harness identities pruned from rollup projection (BL-3).</summary>
    private static readonly string[] PrunedHarnessIdentities =
    [
        "aider",
        "windsurf",
    ];

    private const int MaxRepeatedProjections = 3;

    private readonly IRelationalStoreReader reader;
    private readonly IProjectionStore projections;
    private readonly IOperationalStore operationalStore;
    private readonly IPricingRepository pricing;
    private readonly Lock totalsGate = new();
    private readonly SessionTotalsCache keptTotals = new();
    private volatile bool rollupsOwed;
    private volatile ProjectionWatermark? emptyAt;

    /// <summary>
    /// Initializes a relational <see cref="CanonRollupsEngine"/> projecting typed harness rollups
    /// from the normalized relational store.
    /// </summary>
    /// <param name="reader">Relational reader supplying sessions and read-time aggregates.</param>
    /// <param name="projections">Typed projection store receiving harness rollup rows.</param>
    /// <param name="operationalStore">Operational store holding the watermark of the last projection pass.</param>
    /// <param name="pricing">Model rate-table repository.</param>
    public CanonRollupsEngine(
        IRelationalStoreReader reader,
        IProjectionStore projections,
        IOperationalStore operationalStore,
        IPricingRepository pricing)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(projections);
        ArgumentNullException.ThrowIfNull(operationalStore);
        ArgumentNullException.ThrowIfNull(pricing);

        this.reader = reader;
        this.projections = projections;
        this.operationalStore = operationalStore;
        this.pricing = pricing;
    }

    /// <summary>
    /// Derives run identity from a batch of canonical records: explicit
    /// <c>run.id</c> yields <c>explicit</c>; otherwise derives from working directory or session.
    /// </summary>
    /// <param name="records">Canonical records belonging to the run.</param>
    /// <param name="acceptDerivedGrouping">Whether working-directory grouping is permitted.</param>
    /// <param name="fallbackRunId">Optional explicit fallback run identifier.</param>
    /// <returns>Derived or explicit run identity.</returns>
    public static DerivedRunIdentity DeriveRunIdentity(
        IReadOnlyList<CanonicalRecord> records,
        bool acceptDerivedGrouping = true,
        string? fallbackRunId = null)
    {
        ArgumentNullException.ThrowIfNull(records);
        OutcomeBlock outcome = CanonFindings.DeriveOutcome(records);

        if (records.Count == 0)
        {
            return new DerivedRunIdentity(
                RunId: fallbackRunId ?? "unknown",
                GroupingBasis: "derived",
                GroupingRule: "session_fallback",
                WorkingDirectory: null,
                Outcome: outcome);
        }

        CanonicalRecord first = records[0];
        string? cwd = FindFirstRawAttribute(records, WorkingDirectoryAttributeKeys);
        string? explicitId = FindFirstRawAttribute(records, RunIdAttributeKeys);
        if (!string.IsNullOrEmpty(explicitId))
        {
            return new DerivedRunIdentity(
                RunId: explicitId,
                GroupingBasis: "explicit",
                GroupingRule: "explicit_run_id",
                WorkingDirectory: cwd,
                Outcome: outcome);
        }

        if (acceptDerivedGrouping && !string.IsNullOrEmpty(cwd))
        {
            long minMs = long.MaxValue;
            foreach (CanonicalRecord record in records)
            {
                if (DateTimeOffset.TryParse(record.Timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset dto))
                {
                    long ms = dto.ToUnixTimeMilliseconds();
                    if (ms < minMs)
                    {
                        minMs = ms;
                    }
                }
            }

            long startTime = minMs == long.MaxValue ? 0 : minMs;
            string cleanCwd = SanitizePathSegment(cwd);
            return new DerivedRunIdentity(
                RunId: string.Create(CultureInfo.InvariantCulture, $"derived:{first.Harness}:{cleanCwd}:{startTime}"),
                GroupingBasis: "derived",
                GroupingRule: "working_directory_and_inactivity_window",
                WorkingDirectory: cwd,
                Outcome: outcome);
        }

        string fallback = fallbackRunId ?? first.SessionId ?? first.TraceId ?? first.SpanId;
        string seed = CanonPipelineShared.StripHarnessPrefix(first.Harness, fallback);
        return new DerivedRunIdentity(
            RunId: $"derived:{first.Harness}:{seed}",
            GroupingBasis: "derived",
            GroupingRule: "session_fallback",
            WorkingDirectory: cwd,
            Outcome: outcome);
    }

    /// <summary>Computes the median of a sorted ascending numeric sequence (<c>0</c> if empty).</summary>
    /// <param name="sorted">Sorted ascending sequence.</param>
    /// <returns>Median value or <c>0</c> when empty.</returns>
    public static double ComputeMedian(IReadOnlyList<double> sorted)
    {
        ArgumentNullException.ThrowIfNull(sorted);
        int count = sorted.Count;
        if (count == 0)
        {
            return 0;
        }

        int mid = count / 2;
        return count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }

    /// <summary>Computes the nearest-rank 95th percentile of a sorted ascending sequence (<c>0</c> if empty).</summary>
    /// <param name="sorted">Sorted ascending sequence.</param>
    /// <returns>95th percentile value or <c>0</c> when empty.</returns>
    public static double ComputeP95(IReadOnlyList<double> sorted)
    {
        ArgumentNullException.ThrowIfNull(sorted);
        int count = sorted.Count;
        if (count == 0)
        {
            return 0;
        }

        int index = Math.Clamp((int)Math.Ceiling(0.95 * count) - 1, 0, count - 1);
        return sorted[index];
    }

    /// <summary>
    /// Projects harness rollups from every session in the backing store, reusing nothing from an earlier call.
    /// </summary>
    /// <returns>Projected harness rollup rows ordered by harness identifier.</returns>
    public IReadOnlyList<HarnessRollupRow> ProjectRunsAndHarnesses()
    {
        lock (totalsGate)
        {
            return ProjectRollupsFromScratch();
        }
    }

    /// <summary>
    /// Projects harness rollups when sessions are projected but no rollup is stored, or when the last attempt
    /// to project them failed or kept being overtaken by another process's passes. A store whose sessions all
    /// belong to excluded harnesses has no rollup to store, so it is tried once per watermark.
    /// </summary>
    public void ProjectMissingRollups()
    {
        if (!RollupsAreMissing())
        {
            return;
        }

        lock (totalsGate)
        {
            if (!RollupsAreMissing())
            {
                return;
            }

            ProjectionWatermark stored = StoredWatermark();
            if (ProjectRollupsFromScratch().Count == 0)
            {
                emptyAt = stored;
            }
        }
    }

    /// <summary>
    /// Projects harness rollups after <paramref name="pass"/>, reading the records of the sessions the pass
    /// changed and reusing the totals of the rest.
    /// </summary>
    /// <param name="pass">The projection pass that just ran.</param>
    /// <returns>Projected harness rollup rows ordered by harness identifier.</returns>
    /// <remarks>
    /// When the pass did not run because another was in flight, the stored rollups are returned: the caller
    /// of the pass in flight projects the new ones. When another process overtakes this one on every attempt,
    /// the last attempt is returned and the next request projects them again.
    /// </remarks>
    public IReadOnlyList<HarnessRollupRow> ProjectRunsAndHarnesses(ProjectionPassReport pass)
    {
        ArgumentNullException.ThrowIfNull(pass);
        if (pass.Scope is not ProjectionPassScope scope)
        {
            return [.. projections.ListHarnessRollups().Select(ToHarnessRollupRow).OrderBy(static row => row.Harness, StringComparer.Ordinal)];
        }

        lock (totalsGate)
        {
            IReadOnlyList<string> waitingKeys = WaitingKeysOf(pass);
            keptTotals.Advance(scope, waitingKeys);
            return ProjectRollups(
                new ProjectionPoint(scope.Through, waitingKeys, projections),
                keys => keptTotals.Resolve(keys, ReadSessionTotals));
        }
    }

    /// <summary>Records a pass after which no rollups are projected, so the next one can still reuse totals.</summary>
    /// <param name="pass">The projection pass that just ran.</param>
    public void NotePassWithoutTotals(ProjectionPassReport pass)
    {
        ArgumentNullException.ThrowIfNull(pass);
        if (pass.Scope is not ProjectionPassScope scope)
        {
            return;
        }

        lock (totalsGate)
        {
            keptTotals.Advance(scope, WaitingKeysOf(pass));
        }
    }

    /// <summary>The sessions a pass left for a later one, because it deferred them or could not rebuild them.</summary>
    private static IReadOnlyList<string> WaitingKeysOf(ProjectionPassReport pass) =>
        [.. pass.DeferredKeys ?? [], .. pass.FailedKeys ?? []];

    private bool RollupsAreMissing() =>
        rollupsOwed
        || (projections.CountSessionProjections() > 0
            && projections.ListHarnessRollups().Count == 0
            && StoredWatermark() != emptyAt);

    private ProjectionWatermark StoredWatermark() => ProjectionPoint.ReadWatermark(operationalStore);

    private IReadOnlyList<HarnessRollupRow> ProjectRollupsFromScratch() =>
        ProjectRollups(ProjectionPoint.Read(operationalStore, projections), ReadSessionTotals);

    /// <summary>
    /// Projects the rollups, and projects them again from the records while other passes keep finishing,
    /// whose newer rollups the ones written here may have replaced. When every repeat is overtaken too,
    /// or one fails, the rollups stay owed, because the pass they follow does not run again.
    /// </summary>
    /// <param name="from">Where the store stood for <paramref name="totalsOf"/>.</param>
    /// <param name="totalsOf">Returns the totals of the sessions it is given, for the first attempt.</param>
    private IReadOnlyList<HarnessRollupRow> ProjectRollups(
        ProjectionPoint from,
        Func<IReadOnlyList<string>, IReadOnlyDictionary<string, SessionTotals>> totalsOf)
    {
        bool owed = true;
        try
        {
            IReadOnlyList<HarnessRollupRow> rows = ProjectRunsAndHarnessesRelational(totalsOf);
            for (int repeat = 0; repeat < MaxRepeatedProjections && IsOvertaken(from); repeat++)
            {
                from = ProjectionPoint.Read(operationalStore, projections);
                rows = ProjectRunsAndHarnessesRelational(ReadSessionTotals);
            }

            owed = IsOvertaken(from);
            return rows;
        }
        finally
        {
            rollupsOwed = owed;
        }
    }

    private bool IsOvertaken(ProjectionPoint from) => !from.IsStoredIn(operationalStore, projections);

    /// <summary>
    /// Projects typed <c>harness_rollup</c> rows with one <c>harness_rollup_metric</c> row per
    /// measurable dimension for every harness observed in the relational store. Harnesses without
    /// sessions leave no rows behind, and stale rows (including the BL-3 pruned identities) are
    /// deleted.
    /// </summary>
    /// <param name="totalsOf">Returns the token and tool totals of the sessions it is given.</param>
    /// <returns>Projected harness rollup rows ordered by harness identifier.</returns>
    private IReadOnlyList<HarnessRollupRow> ProjectRunsAndHarnessesRelational(
        Func<IReadOnlyList<string>, IReadOnlyDictionary<string, SessionTotals>> totalsOf)
    {
        _ = pricing.LoadPricingTables();

        ILookup<string, string> sessionsByHarness = reader.Sessions()
            .Select(static session => (Harness: CanonPricing.NormalizeHarnessName(session.HarnessId), session.SessionKey))
            .Where(static session => !CanonPricing.IsExcludedHarnessIdentity(session.Harness) && !IsPrunedHarnessIdentity(session.Harness))
            .ToLookup(static session => session.Harness, static session => session.SessionKey, StringComparer.Ordinal);

        ILookup<string, StoredRun> runsByHarness = projections.ListRuns()
            .ToLookup(static run => CanonPricing.NormalizeHarnessName(run.HarnessId), StringComparer.Ordinal);
        ILookup<string, StoredExecution> executionsByRun = projections
            .ListExecutionsForRuns([.. sessionsByHarness.SelectMany(harness => runsByHarness[harness.Key], static (_, run) => run.RunId)])
            .ToLookup(static execution => execution.RunId, StringComparer.Ordinal);

        IReadOnlyDictionary<string, SessionTotals> totals = totalsOf([.. sessionsByHarness.SelectMany(static keys => keys)]);
        HashSet<string> subagents = SubagentSessionsOf(projections.ListSessionHeaders());
        Dictionary<string, StoredSessionContextPeak> peaks = ContextPeaksBySession(null);

        List<StoredHarnessRollup> rollups = [];
        foreach (IGrouping<string, string> harness in sessionsByHarness.OrderBy(static group => group.Key, StringComparer.Ordinal))
        {
            List<StoredExecution> harnessExecutions = [.. runsByHarness[harness.Key].SelectMany(run => executionsByRun[run.RunId])];
            List<SessionDatum> data = [.. harness.Select(key => SessionDatumOf(key, subagents, peaks, totals))];
            rollups.Add(BuildStoredRollup(harness.Key, data, runsByHarness[harness.Key].Count(), harnessExecutions));
        }

        projections.ReplaceHarnessRollups(rollups);

        foreach (StoredHarnessRollup existing in projections.ListHarnessRollups())
        {
            if (!sessionsByHarness.Contains(existing.HarnessId))
            {
                projections.DeleteHarnessRollup(existing.HarnessId);
            }
        }

        return [.. rollups.Select(ToHarnessRollupRow).OrderBy(static row => row.Harness, StringComparer.Ordinal)];
    }

    private static bool IsPrunedHarnessIdentity(string harness)
    {
        foreach (string pruned in PrunedHarnessIdentities)
        {
            if (string.Equals(pruned, harness, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Typed per-session inputs for harness metric aggregation.</summary>
    /// <param name="IsSubagent">Whether the session is a delegated subagent session.</param>
    /// <param name="Context">How full the session's context became, when it was measured.</param>
    /// <param name="Totals">The session's token and tool totals, when it has records.</param>
    private sealed record SessionDatum(bool IsSubagent, StoredSessionContextPeak? Context, SessionTotals? Totals);

    private static SessionDatum SessionDatumOf(
        string sessionKey,
        HashSet<string> subagents,
        Dictionary<string, StoredSessionContextPeak> peaks,
        IReadOnlyDictionary<string, SessionTotals> totals) =>
        new(subagents.Contains(sessionKey), peaks.GetValueOrDefault(sessionKey), totals.GetValueOrDefault(sessionKey));

    private static HashSet<string> SubagentSessionsOf(IReadOnlyList<StoredSessionHeader> headers) =>
        new(headers.Where(static header => header.IsSubagent).Select(static header => header.SessionId), StringComparer.Ordinal);

    private Dictionary<string, StoredSessionContextPeak> ContextPeaksBySession(IReadOnlyCollection<string>? sessionKeys) =>
        projections.SessionContextPeaks(sessionKeys).ToDictionary(static peak => peak.SessionId, StringComparer.Ordinal);

    /// <summary>Reads the totals of <paramref name="sessionKeys"/>, a bounded number of sessions at a time.</summary>
    /// <returns>The totals by session key, without the sessions whose records cannot be read.</returns>
    private Dictionary<string, SessionTotals> ReadSessionTotals(IReadOnlyList<string> sessionKeys)
    {
        Dictionary<string, SessionTotals> totals = new(StringComparer.Ordinal);
        foreach (string[] batch in sessionKeys.Chunk(SessionTotalsBatchSize))
        {
            foreach (SessionReportFigure figures in ReadableFiguresOf(batch))
            {
                HashSet<string> offered = new(figures.ToolsOffered, StringComparer.Ordinal);
                totals[figures.SessionKey] = new SessionTotals(
                    figures.TotalInput ?? 0,
                    figures.TotalCacheRead ?? 0,
                    offered.Count,
                    figures.ToolsInvoked.Count(offered.Contains));
            }
        }

        return totals;
    }

    /// <summary>
    /// Reads the figures of <paramref name="sessionKeys"/>. One session that cannot be read fails the whole read, so a
    /// failed read is repeated for each half until only that session is left out. The pass that tries to rebuild it
    /// stores the problem that says why.
    /// </summary>
    private IReadOnlyList<SessionReportFigure> ReadableFiguresOf(string[] sessionKeys)
    {
        try
        {
            return reader.SessionReportFigures(sessionKeys);
        }
        catch (Exception exception) when (SessionProjectionProblems.IsSessionFailure(exception))
        {
            int half = sessionKeys.Length / 2;
            return half == 0 ? [] : [.. ReadableFiguresOf(sessionKeys[..half]), .. ReadableFiguresOf(sessionKeys[half..])];
        }
    }

    /// <summary>
    /// Aggregates measurable harness metrics from typed session projections and read-time
    /// aggregates. Unmeasurable dimensions are omitted from <c>Metrics</c> rather than zeroed.
    /// </summary>
    private static StoredHarnessRollup BuildStoredRollup(
        string harness,
        IReadOnlyList<SessionDatum> data,
        int runCount,
        IReadOnlyList<StoredExecution> executions)
    {
        List<double> peakPressures = [];
        bool anyDerivedPressure = false;
        int unknownWindowSessions = 0;
        long totalCacheRead = 0;
        long totalInput = 0;
        bool hasCacheRead = false;
        int totalDefinedTools = 0;
        int totalInvokedTools = 0;
        int subagentSessions = 0;

        foreach (SessionDatum datum in data)
        {
            if (datum.IsSubagent)
            {
                subagentSessions++;
            }

            AccumulateContextPressure(datum.Context, peakPressures, ref anyDerivedPressure, ref unknownWindowSessions);

            if (datum.Totals is SessionTotals totals)
            {
                totalInput += totals.Input;
                totalCacheRead += totals.CacheRead;
                hasCacheRead |= totals.CacheRead > 0;
                totalDefinedTools += totals.OfferedTools;
                totalInvokedTools += totals.InvokedOfferedTools;
            }
        }

        List<StoredHarnessRollupMetric> metrics = BuildHarnessMetrics(
            peakPressures,
            anyDerivedPressure,
            hasCacheRead,
            totalInput,
            totalCacheRead,
            totalDefinedTools,
            totalInvokedTools,
            subagentSessions,
            data.Count,
            executions);

        return new StoredHarnessRollup(
            harness,
            data.Count,
            runCount,
            executions.Count,
            unknownWindowSessions,
            data.Count,
            metrics);
    }

    private static void AccumulateContextPressure(
        StoredSessionContextPeak? context,
        List<double> peakPressures,
        ref bool anyDerivedPressure,
        ref int unknownWindowSessions)
    {
        if (context?.PeakPressure is not double peak || IsUnnamedWindowSource(context.ContextLimitSource))
        {
            unknownWindowSessions++;
            return;
        }

        peakPressures.Add(peak);
        if (string.Equals(context.ContextLimitSource, "declared", StringComparison.Ordinal) || context.HasDerivedCounts)
        {
            anyDerivedPressure = true;
        }
    }

    private static List<StoredHarnessRollupMetric> BuildHarnessMetrics(
        List<double> peakPressures,
        bool anyDerivedPressure,
        bool hasCacheRead,
        long totalInput,
        long totalCacheRead,
        int totalDefinedTools,
        int totalInvokedTools,
        int subagentSessions,
        int sessionCount,
        IReadOnlyList<StoredExecution> executions)
    {
        List<StoredHarnessRollupMetric> metrics = [];
        if (peakPressures.Count > 0)
        {
            peakPressures.Sort();
            double medianPressure = Math.Round(ComputeMedian(peakPressures), 4);
            double p95Pressure = Math.Round(ComputeP95(peakPressures), 4);
            string basis = anyDerivedPressure ? "derived" : "measured";
            metrics.Add(new StoredHarnessRollupMetric("context_pressure_median", medianPressure, basis));
            metrics.Add(new StoredHarnessRollupMetric("context_pressure_p95", p95Pressure, basis));
        }

        if (hasCacheRead && totalInput > 0)
        {
            double cacheHitRate = Math.Round((double)totalCacheRead / totalInput, 4);
            metrics.Add(new StoredHarnessRollupMetric("cache_hit_rate", cacheHitRate, "measured"));
        }

        if (totalDefinedTools > 0)
        {
            double toolYield = Math.Round((double)totalInvokedTools / totalDefinedTools, 4);
            metrics.Add(new StoredHarnessRollupMetric("tool_yield", toolYield, "measured"));
        }

        if (sessionCount > 0 && subagentSessions > 0)
        {
            double delegationOverhead = Math.Round((double)subagentSessions / sessionCount, 4);
            metrics.Add(new StoredHarnessRollupMetric("delegation_overhead", delegationOverhead, "measured"));
        }
        else if (executions.Count > 1 && executions.Any(static execution => !execution.IsRoot))
        {
            int children = executions.Count(static execution => !execution.IsRoot);
            double delegationOverhead = Math.Round((double)children / executions.Count, 4);
            metrics.Add(new StoredHarnessRollupMetric("delegation_overhead", delegationOverhead, "measured"));
        }

        return metrics;
    }

    /// <summary>Maps a stored harness rollup to the scorecard row shape.</summary>
    private static HarnessRollupRow ToHarnessRollupRow(StoredHarnessRollup rollup)
    {
        ArgumentNullException.ThrowIfNull(rollup);

        string pressureReason = $"No measurable turns found in recorded sessions for harness \"{rollup.HarnessId}\".";
        Dictionary<string, JsonElement> measurability = new(StringComparer.Ordinal)
        {
            ["context_pressure"] = MetricTag(rollup, "context_pressure_median", pressureReason),
            ["context_pressure_median"] = MetricTag(rollup, "context_pressure_median", pressureReason),
            ["context_pressure_p95"] = MetricTag(rollup, "context_pressure_p95", pressureReason),
            ["cache_hit_rate"] = MetricTag(rollup, "cache_hit_rate", $"Cache-read telemetry not observed for harness \"{rollup.HarnessId}\"."),
            ["tool_yield"] = MetricTag(rollup, "tool_yield", $"No tool definitions recorded for harness \"{rollup.HarnessId}\"."),
            ["delegation_overhead"] = MetricTag(rollup, "delegation_overhead", $"No subagent executions observed for harness \"{rollup.HarnessId}\"."),
            ["field_coverage"] = JsonSerializer.SerializeToElement("measured"),
        };

        double fieldCoverage = ComputeFieldCoverage(rollup);

        JsonElement payload = JsonSerializer.SerializeToElement(new
        {
            sessionCount = rollup.SessionCount,
            runCount = rollup.RunCount,
            executionCount = rollup.ExecutionCount,
            unknownWindowSessions = rollup.UnknownWindowSessions,
            windowSessionsTotal = rollup.WindowSessionsTotal,
        });

        return new HarnessRollupRow(
            Harness: rollup.HarnessId,
            SampleCount: Math.Max(rollup.SessionCount, Math.Max(rollup.RunCount, rollup.ExecutionCount)),
            ContextPressureMedian: CanonPipelineShared.RollupMetricValue(rollup, "context_pressure_median"),
            ContextPressureP95: CanonPipelineShared.RollupMetricValue(rollup, "context_pressure_p95"),
            CacheHitRate: CanonPipelineShared.RollupMetricValue(rollup, "cache_hit_rate"),
            ToolYield: CanonPipelineShared.RollupMetricValue(rollup, "tool_yield"),
            DelegationOverhead: CanonPipelineShared.RollupMetricValue(rollup, "delegation_overhead"),
            FieldCoverage: fieldCoverage,
            Measurability: measurability,
            Payload: payload);
    }

    /// <summary>
    /// Computes field coverage at read time from the metric dimensions evidenced on a stored
    /// rollup: context pressure (median or p95), cache hit rate, tool yield, and delegation
    /// overhead each contribute one covered dimension.
    /// </summary>
    private static double ComputeFieldCoverage(StoredHarnessRollup rollup)
    {
        ArgumentNullException.ThrowIfNull(rollup);

        int covered = 0;
        if (CanonPipelineShared.RollupMetricValue(rollup, "context_pressure_median").HasValue
            || CanonPipelineShared.RollupMetricValue(rollup, "context_pressure_p95").HasValue)
        {
            covered++;
        }

        if (CanonPipelineShared.RollupMetricValue(rollup, "cache_hit_rate").HasValue)
        {
            covered++;
        }

        if (CanonPipelineShared.RollupMetricValue(rollup, "tool_yield").HasValue)
        {
            covered++;
        }

        if (CanonPipelineShared.RollupMetricValue(rollup, "delegation_overhead").HasValue)
        {
            covered++;
        }

        return Math.Round((double)covered / CoverageDimensions.Count, 4);
    }

    private static JsonElement MetricTag(StoredHarnessRollup rollup, string metric, string missingReason)
    {
        foreach (StoredHarnessRollupMetric entry in rollup.Metrics)
        {
            if (string.Equals(entry.Metric, metric, StringComparison.Ordinal))
            {
                return JsonSerializer.SerializeToElement(entry.Basis);
            }
        }

        return NotMeasurableJson(missingReason);
    }

    /// <summary>Derives the six scorecard dimensions for one <see cref="HarnessRollupRow"/>.</summary>
    /// <param name="row">Harness rollup row.</param>
    /// <returns>Serialized scorecard JSON element.</returns>
    public static JsonElement BuildHarnessScorecard(HarnessRollupRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        (
            object contextHygiene,
            object cacheEfficiency,
            object toolYield,
            object skillUtilisation,
            object delegationOverhead,
            object continuity
        ) = BuildScorecardDimensions(row);

        return JsonSerializer.SerializeToElement(new
        {
            contextHygiene,
            cacheEfficiency,
            toolYield,
            skillUtilisation,
            delegationOverhead,
            continuity,
        }, CamelCaseJsonOptions);
    }

    /// <summary>Builds a run scorecard over sessions linked to <paramref name="runId"/>.</summary>
    /// <param name="runId">Run identifier.</param>
    /// <returns>Serialized run scorecard, or JSON <c>null</c> when missing.</returns>
    public JsonElement BuildScorecard(string runId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);

        StoredRun? storedRun = projections.GetRun(runId);
        if (storedRun is null)
        {
            return JsonSerializer.SerializeToElement<object?>(null);
        }

        IReadOnlyList<StoredExecution> executions = projections.ListExecutionsForRun(runId);
        List<string> sessionKeys = [.. executions.Select(static execution => execution.SessionId).OfType<string>().Where(static key => key.Length > 0)];
        HashSet<string> subagents = SubagentSessionsOf(projections.SessionHeadersByKeys(sessionKeys));
        Dictionary<string, StoredSessionContextPeak> peaks = ContextPeaksBySession(sessionKeys);
        Dictionary<string, SessionTotals> totals = ReadSessionTotals(sessionKeys);
        List<SessionDatum> data = [.. sessionKeys.Select(key => SessionDatumOf(key, subagents, peaks, totals))];

        HarnessRollupRow metrics = ToHarnessRollupRow(BuildStoredRollup(storedRun.HarnessId, data, 1, executions));
        return BuildScorecardPayload(
            storedRun.RunId,
            storedRun.HarnessId,
            storedRun.Label,
            storedRun.GroupingBasis,
            storedRun.GroupingRule,
            data.Count,
            executions.Count,
            metrics);
    }

    private static JsonElement BuildScorecardPayload(
        string runId,
        string harness,
        string? label,
        string? groupingBasis,
        string? groupingRule,
        int sessionCount,
        int executionCount,
        HarnessRollupRow metrics)
    {
        (
            object contextHygiene,
            object cacheEfficiency,
            object toolYield,
            object skillUtilisation,
            object delegationOverhead,
            object continuity
        ) = BuildScorecardDimensions(metrics);

        return JsonSerializer.SerializeToElement(new
        {
            runId,
            harness,
            label,
            groupingBasis,
            groupingRule,
            sessionCount,
            executionCount,
            contextPressureMedian = metrics.ContextPressureMedian,
            contextPressureP95 = metrics.ContextPressureP95,
            cacheHitRate = metrics.CacheHitRate,
            rawToolYield = metrics.ToolYield,
            rawDelegationOverhead = metrics.DelegationOverhead,
            fieldCoverage = metrics.FieldCoverage,
            measurability = metrics.Measurability,
            contextHygiene,
            cacheEfficiency,
            toolYield,
            skillUtilisation,
            delegationOverhead,
            continuity,
        }, CamelCaseJsonOptions);
    }

    /// <summary>Computes structured comparison across all persisted harness rollups.</summary>
    /// <returns>Serialized harness comparison payload.</returns>
    public JsonElement CompareHarnesses()
    {
        IReadOnlyList<StoredHarnessRollup> stored = projections.ListHarnessRollups();
        IReadOnlyList<HarnessRollupRow> rollups = stored.Count == 0
            ? ProjectRunsAndHarnesses()
            : [.. stored.Select(ToHarnessRollupRow)];
        return SerializeComparison(rollups);
    }

    private static JsonElement SerializeComparison(IReadOnlyList<HarnessRollupRow> rollups)
    {
        ArgumentNullException.ThrowIfNull(rollups);

        return JsonSerializer.SerializeToElement(new
        {
            harnesses = rollups.Select(r => new
            {
                harness = r.Harness,
                sampleCount = r.SampleCount,
                contextPressureMedian = r.ContextPressureMedian,
                contextPressureP95 = r.ContextPressureP95,
                cacheHitRate = r.CacheHitRate,
                toolYield = r.ToolYield,
                delegationOverhead = r.DelegationOverhead,
                fieldCoverage = r.FieldCoverage,
                measurability = r.Measurability,
            }),
        }, CamelCaseJsonOptions);
    }

    private static (
        object ContextHygiene,
        object CacheEfficiency,
        object ToolYield,
        object SkillUtilisation,
        object DelegationOverhead,
        object Continuity) BuildScorecardDimensions(HarnessRollupRow row)
    {
        if (row.SampleCount <= 0)
        {
            object unrolled = UnmeasurableDimension(NoRollupReason);
            return (unrolled, unrolled, unrolled, unrolled, unrolled, unrolled);
        }

        return (
            ScorecardDimension(
                row.ContextPressureMedian,
                AsPercent,
                RollupReason(row, "context_pressure_median", "Telemetry missing: context composition not recorded")),
            ScorecardDimension(
                row.CacheHitRate,
                AsPercent,
                RollupReason(row, "cache_hit_rate", "Telemetry missing: harness does not export cache read/creation counters")),
            ScorecardDimension(
                row.ToolYield,
                AsMultiple,
                RollupReason(row, "tool_yield", "Telemetry missing: tool call residency and schema tokens unobserved")),
            UnmeasurableDimension("Telemetry missing: skill activation unobserved on this harness"),
            ScorecardDimension(
                row.DelegationOverhead,
                AsPercent,
                RollupReason(row, "delegation_overhead", "Telemetry missing: no delegation events recorded or single-agent run")),
            UnmeasurableDimension("Telemetry missing: turn outcome or correction telemetry unobserved"));
    }

    private static object ScorecardDimension(double? value, Func<double, string> format, string fallbackReason)
    {
        if (value is double numeric && double.IsFinite(numeric))
        {
            return new { value = numeric, display = format(numeric) };
        }

        return UnmeasurableDimension(fallbackReason);
    }

    private static object UnmeasurableDimension(string reason) => new { value = (double?)null, reason };

    private static string AsPercent(double value) =>
        string.Create(CultureInfo.InvariantCulture, $"{Math.Round(value * 100.0, MidpointRounding.AwayFromZero):0}%");

    private static string AsMultiple(double value) =>
        value.ToString("F1", CultureInfo.InvariantCulture) + "x";

    private static string RollupReason(HarnessRollupRow row, string metricKey, string fallbackReason)
    {
        if (row.Measurability is not null && row.Measurability.TryGetValue(metricKey, out JsonElement entry)
            && entry.ValueKind == JsonValueKind.Object
            && ((entry.TryGetProperty("availability", out JsonElement availEl)
                    && availEl.ValueKind == JsonValueKind.String
                    && string.Equals(availEl.GetString(), "not_measurable", StringComparison.Ordinal))
                || (entry.TryGetProperty("status", out JsonElement statusEl)
                    && statusEl.ValueKind == JsonValueKind.String
                    && string.Equals(statusEl.GetString(), "not_measurable", StringComparison.Ordinal)))
            && entry.TryGetProperty("reason", out JsonElement reasonEl)
            && reasonEl.ValueKind == JsonValueKind.String)
        {
            string? reason = reasonEl.GetString();
            if (!string.IsNullOrEmpty(reason))
            {
                return reason;
            }
        }

        return fallbackReason;
    }

    private static JsonElement NotMeasurableJson(string reason) =>
        JsonSerializer.SerializeToElement(new { status = "not_measurable", reason });

    private static bool IsUnnamedWindowSource(string? source) =>
        string.IsNullOrEmpty(source) || string.Equals(source, "default", StringComparison.Ordinal);

    private static string? FindFirstRawAttribute(IReadOnlyList<CanonicalRecord> records, string[] keys)
    {
        foreach (CanonicalRecord record in records)
        {
            if (record.Raw is null)
            {
                continue;
            }

            foreach (string key in keys)
            {
                if (!record.Raw.TryGetValue(key, out JsonElement el))
                {
                    continue;
                }

                if (el.ValueKind == JsonValueKind.String)
                {
                    string? text = el.GetString()?.Trim();
                    if (!string.IsNullOrEmpty(text))
                    {
                        return text;
                    }
                }
                else if (el.ValueKind == JsonValueKind.Number)
                {
                    return el.GetRawText();
                }
            }
        }

        return null;
    }

    private static string SanitizePathSegment(string value)
    {
        StringBuilder sb = new(value.Length);
        foreach (char ch in value)
        {
            bool safe = ch is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-';
            sb.Append(safe ? ch : '_');
        }

        return sb.ToString();
    }

}
