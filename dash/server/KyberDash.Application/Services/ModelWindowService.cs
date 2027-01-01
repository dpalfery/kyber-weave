using KyberDash.Contracts.Repositories;
using KyberDash.Contracts.Services;
using KyberDash.Domain;

namespace KyberDash.Application;

/// <summary>Shows and refreshes the public model list context sizes are looked up in.</summary>
public class ModelWindowService : IModelWindowService
{
    private readonly IModelWindowRepository modelWindows;
    private readonly IModelWindowSource source;
    private readonly IModelUsageReader usage;
    private readonly ICanonProjectionService projection;
    private readonly IJobSchedulerService jobs;
    private readonly IOtlpCollectorService collector;
    private readonly TimeProvider time;

    /// <summary>Creates the service.</summary>
    /// <param name="modelWindows">Keeps the list.</param>
    /// <param name="source">Downloads the list.</param>
    /// <param name="usage">Names the models that ran without a size from the tool.</param>
    /// <param name="projection">Rebuilds sessions.</param>
    /// <param name="jobs">Keeps the refresh from running next to another job.</param>
    /// <param name="collector">Holds new telemetry back while sessions are rebuilt.</param>
    /// <param name="time">Clock that dates a refresh.</param>
    public ModelWindowService(
        IModelWindowRepository modelWindows,
        IModelWindowSource source,
        IModelUsageReader usage,
        ICanonProjectionService projection,
        IJobSchedulerService jobs,
        IOtlpCollectorService collector,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(modelWindows);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(usage);
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(collector);
        ArgumentNullException.ThrowIfNull(time);
        this.modelWindows = modelWindows;
        this.source = source;
        this.usage = usage;
        this.projection = projection;
        this.jobs = jobs;
        this.collector = collector;
        this.time = time;
    }

    /// <inheritdoc />
    public ModelWindowStatus GetStatus()
    {
        ModelWindowCatalog catalog = modelWindows.Load();
        return new ModelWindowStatus(catalog.RowCount, catalog.LastRefreshAt, UnknownAmong(usage.ListUnsizedModelUse(), catalog.Lookup));
    }

    /// <inheritdoc />
    public async Task<(ModelWindowRefreshReport? Report, JobOutcome Job)> RefreshAsync(CancellationToken cancellationToken)
    {
        ModelWindowDownload download = await source.FetchAsync(cancellationToken).ConfigureAwait(false);
        if (download.Failure is { } failure)
        {
            ModelWindowStatus unchanged = GetStatus();
            return (new ModelWindowRefreshReport(
                unchanged.RowCount,
                unchanged.LastRefreshAt,
                [],
                [new ModelWindowRefreshFailure(ModelWindowList.Name, ReasonOf(failure))],
                DerivedRebuildCount: 0,
                unchanged.UnknownModels), new JobOutcome("failed", ReasonOf(failure)));
        }

        ModelWindowRefreshReport? report = null;
        JobOutcome job = jobs.RunAlone(() => report = Replace(download.Entries));
        return (report, job);
    }

    private ModelWindowRefreshReport Replace(IReadOnlyList<ModelWindowEntry> entries)
    {
        collector.PauseIngestion();
        try
        {
            ModelWindowLookup before = modelWindows.Load().Lookup;
            modelWindows.Save(entries, time.GetUtcNow());
            ModelWindowCatalog after = modelWindows.Load();

            IReadOnlyList<UnsizedModelUse> uses = usage.ListUnsizedModelUse();
            HashSet<string> changed =
            [
                .. uses
                    .Where(use => before.SizeOf(use.Harness, use.Model) != after.Lookup.SizeOf(use.Harness, use.Model))
                    .Select(static use => use.SessionKey),
            ];
            int rebuilt = changed.Count == 0 ? 0 : projection.RebuildSessions(changed).RebuiltKeys.Count(changed.Contains);
            return new ModelWindowRefreshReport(
                after.RowCount,
                after.LastRefreshAt,
                [ModelWindowList.Name],
                [],
                rebuilt,
                UnknownAmong(uses, after.Lookup));
        }
        finally
        {
            collector.ResumeIngestion();
        }
    }

    private static IReadOnlyList<UnknownModelWindow> UnknownAmong(IReadOnlyList<UnsizedModelUse> uses, ModelWindowLookup lookup) =>
    [
        .. uses
            .Where(use => lookup.SizeOf(use.Harness, use.Model) is null)
            .Select(static use => new UnknownModelWindow(use.Harness, use.Model))
            .Distinct(),
    ];

    private static string ReasonOf(ModelWindowFetchFailure failure) => failure switch
    {
        ModelWindowFetchFailure.Unreachable => "unreachable",
        ModelWindowFetchFailure.TimedOut => "timed_out",
        ModelWindowFetchFailure.TooLarge => "too_large",
        ModelWindowFetchFailure.Unusable => "unusable",
        _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, "Unknown reason."),
    };
}
