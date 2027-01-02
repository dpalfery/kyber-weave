using System.Globalization;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Prepares a review: runs the free checks and writes the first assignments.</summary>
/// <param name="facts">Runs the checks that need no judgment.</param>
/// <param name="briefing">Collects what the workers must know.</param>
/// <param name="assignments">Writes the assignments.</param>
/// <param name="rules">Has rules made from changed guidance.</param>
/// <param name="excerpts">Shows the change.</param>
/// <param name="folder">Keeps the files of the review.</param>
/// <param name="steps">Goes on with a review that needs no worker.</param>
public sealed class SkepticStarter(
    ISkepticFactCollector facts,
    SkepticBriefing briefing,
    SkepticAssignments assignments,
    FreshRules rules,
    ChangeExcerpts excerpts,
    SkepticWorkFolder folder,
    SkepticSteps steps)
{
    // Measured with the worker model of this repository: $2.69 for 0.67 MB of assignments. That is the whole bill, so it
    // also holds settling and what the workers read on their own, such as change.md.
    private const decimal DollarsPerCharacter = 4m / 1_000_000m;

    /// <summary>Starts a review.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="request">What the caller asked.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<ReviewCommandResult> StartAsync(string root, SkepticStartRequest request, CancellationToken cancellationToken)
    {
        if (request.Intent is null == !request.HasNoIntent)
            return Blocked("Say what was asked, with --intent and the text or file of the issue, story, plan or spec. When nobody wrote it down, say so with --no-intent.");

        string? intent = null;
        if (request.Intent is not null)
        {
            (intent, string? unread) = briefing.ReadIntent(root, request.Intent);
            if (intent is null)
                return Blocked(unread!);
        }

        SkepticFactsResult result = await facts.CollectAsync(root, request.Review, needsTestProof: true, cancellationToken).ConfigureAwait(false);
        if (result.Facts is not { } found)
            return Blocked(result.Problem!);

        string work = folder.Create(root);
        try
        {
            return await HandOutAsync(root, request, found, intent, work, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            folder.Discard(work);
            throw;
        }
    }

    private async Task<ReviewCommandResult> HandOutAsync(
        string root, SkepticStartRequest request, SkepticFacts found, string? intent, string work, CancellationToken cancellationToken)
    {
        string? commit = request.Review.PullRequest ? found.Change.BaseCommit : null;
        SkepticBrief brief = await briefing.CollectAsync(found, work, intent, commit, cancellationToken).ConfigureAwait(false);
        folder.Write(work, "change.md", string.Join("\n\n", excerpts.Of(root, found.Change, int.MaxValue).Select(one => $"## {one.Title}\n\n{one.Text}")));
        if (intent is not null)
            folder.Write(work, "intent.md", intent);

        List<string> missing = [.. found.Rules.Problems.Select(problem => $"{ReviewSkepticOutcome.Unfinished}: the rules of {problem.File} were not checked")];
        IReadOnlyList<WrittenJob> fromGuidance = commit is null ? await rules.AskAsync(root, request.Review.Config, cancellationToken).ConfigureAwait(false) : [];
        IReadOnlyList<WrittenJob> jobs = Affordable([.. assignments.Write(found, brief), .. fromGuidance], found.Settings.MaxCostUsd, missing);

        SkepticReviewState state = new(root, request.Review, found.Code.Id, found.Settings, SkepticStage.Reading, [])
        {
            BaseCommit = found.Change.BaseCommit,
            Guidance = brief.Guidance,
            HasIntent = intent is not null,
            Promises = brief.Promises,
            Similar = found.Similar,
            Findings = found.Findings,
            Missing = missing,
            Notes = [.. found.Notes, .. intent is null ? new[] { "Nobody wrote down what was asked, so no one checked whether the change does it." } : []]
        };
        return steps.Ask(work, state, jobs);
    }

    /// <summary>A review that stopped before anyone read anything.</summary>
    /// <param name="problem">Why.</param>
    internal static ReviewCommandResult Blocked(string problem)
    {
        string code = problem.StartsWith("KW-", StringComparison.Ordinal) ? string.Empty : $"{ReviewSkepticOutcome.CannotStart}: ";
        return new ReviewCommandResult(1, Epilogue: SkepticReportWriter.Lines(new SkepticReport(SkepticStatus.Blocked, [code + problem], [])));
    }

    /// <summary>Leaves out the last assignments, which are the least important ones, until the rest fits the limit. That can be all of them.</summary>
    private static IReadOnlyList<WrittenJob> Affordable(IReadOnlyList<WrittenJob> jobs, decimal limit, List<string> missing)
    {
        int kept = jobs.Count;
        while (kept > 0 && jobs.Take(kept).Sum(job => (decimal)job.Job.Size) * DollarsPerCharacter > limit)
            kept--;
        missing.AddRange(jobs.Skip(kept).Select(job => string.Create(
            CultureInfo.InvariantCulture,
            $"{ReviewSkepticOutcome.Unfinished}: `{job.Job.Name}` was left out, because a review may cost ${limit:0.##} at most ({string.Join(", ", job.Job.Items)})")));
        return [.. jobs.Take(kept)];
    }
}
