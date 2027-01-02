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
    private readonly TimeProvider time;

    /// <summary>Creates the service.</summary>
    /// <param name="modelWindows">Keeps the list.</param>
    /// <param name="source">Downloads the list.</param>
    /// <param name="usage">Names the models that ran without a size from the tool.</param>
    /// <param name="projection">Rebuilds sessions.</param>
    /// <param name="jobs">Keeps the refresh from running next to another job.</param>
    /// <param name="time">Clock that dates a refresh.</param>
    public ModelWindowService(
        IModelWindowRepository modelWindows,
        IModelWindowSource source,
        IModelUsageReader usage,
        ICanonProjectionService projection,
        IJobSchedulerService jobs,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(modelWindows);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(usage);
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(time);
        this.modelWindows = modelWindows;
        this.source = source;
        this.usage = usage;
        this.projection = projection;
        this.jobs = jobs;
        this.time = time;
    }

    /// <inheritdoc />
    public ModelWindowStatus GetStatus()
    {
        ModelWindowCatalog catalog = modelWindows.Load();
        return new ModelWindowStatus(catalog.RowCount, catalog.LastRefreshAt, UnknownAmong(usage.ListUnsizedModels(), catalog.Lookup));
    }

    /// <inheritdoc />
    public async Task<(ModelWindowRefreshReport? Report, JobOutcome Job)> RefreshAsync(CancellationToken cancellationToken)
    {
        // Asked first, so that a refresh that may not run does not download the list.
        JobOutcome turn = jobs.RunAlone(static () => { });
        if (!string.Equals(turn.Outcome, "succeeded", StringComparison.Ordinal))
            return (null, turn);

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
                NotRebuiltCount: 0,
                unchanged.UnknownModels), new JobOutcome("failed", ReasonOf(failure)));
        }

        ModelWindowRefreshReport? report = null;
        JobOutcome job = jobs.RunAlone(() => report = Replace(download.Entries));
        return (report, job);
    }

    private ModelWindowRefreshReport Replace(IReadOnlyList<ModelWindowEntry> entries)
    {
        HashSet<string> changed = [];
        ProjectionPassReport pass = projection.RebuildSessions(queue =>
        {
            changed = SessionsSizedDifferently(modelWindows.Load().Lookup, new ModelWindowLookup(entries));
            queue(changed);
            modelWindows.Save(entries, time.GetUtcNow());
        });

        // Counted from what was rebuilt, because a pass does not name every session it leaves as it was.
        int rebuiltCount = pass.RebuiltKeys.Count(changed.Contains);
        ModelWindowStatus after = GetStatus();
        return new ModelWindowRefreshReport(
            after.RowCount,
            after.LastRefreshAt,
            [ModelWindowList.Name],
            [],
            DerivedRebuildCount: rebuiltCount,
            NotRebuiltCount: changed.Count - rebuiltCount,
            after.UnknownModels);
    }

    private HashSet<string> SessionsSizedDifferently(ModelWindowLookup before, ModelWindowLookup after)
    {
        HashSet<UnsizedModel> models =
        [
            .. usage.ListUnsizedModels().Where(used => before.SizeOf(used.Harness, used.Model) != after.SizeOf(used.Harness, used.Model)),
        ];
        return
        [
            .. usage.ListUnsizedModelUse([.. models.Select(static used => used.Model).Distinct(StringComparer.Ordinal)])
                .Where(use => models.Contains(new UnsizedModel(use.Harness, use.Model)))
                .Select(static use => use.SessionKey),
        ];
    }

    private static IReadOnlyList<UnknownModelWindow> UnknownAmong(IReadOnlyList<UnsizedModel> models, ModelWindowLookup lookup) =>
    [
        .. models
            .Where(used => lookup.SizeOf(used.Harness, used.Model) is null)
            .Select(static used => new UnknownModelWindow(used.Harness, used.Model)),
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
