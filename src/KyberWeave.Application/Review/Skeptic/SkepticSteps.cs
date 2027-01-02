using System.Globalization;
using KyberWeave.Application.Review.Rules;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Takes a review from one round of workers to the next, and to its report.</summary>
/// <param name="folder">Keeps the files of the review.</param>
/// <param name="reading">Reads what the workers wrote about the change.</param>
/// <param name="rules">Uses the rules that a worker made.</param>
/// <param name="settler">Applies what was settled.</param>
/// <param name="proving">Lets scripts decide.</param>
/// <param name="mistakes">Lets the tests decide about a mistake that a worker named.</param>
/// <param name="log">Counts what the workers used.</param>
/// <param name="assignments">Writes the next assignments.</param>
public sealed class SkepticSteps(
    SkepticWorkFolder folder,
    SkepticReading reading,
    FreshRules rules,
    ReportSettler settler,
    SkepticProving proving,
    AskedMistakes mistakes,
    SkepticToolLog log,
    SkepticAssignments assignments)
{
    /// <summary>Goes on after a round of workers.</summary>
    /// <param name="work">The folder of the review.</param>
    /// <param name="state">The review.</param>
    /// <param name="listed">The repository's files.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<ReviewCommandResult> NextAsync(
        string work, SkepticReviewState state, IReadOnlyList<string> listed, CancellationToken cancellationToken) => state.Stage switch
        {
            SkepticStage.Reading => await AfterReadingAsync(work, state, listed, cancellationToken).ConfigureAwait(false),
            SkepticStage.Settling => await AfterSettlingAsync(work, state, listed, cancellationToken).ConfigureAwait(false),
            SkepticStage.Proving => await AfterProvingAsync(work, state, listed, cancellationToken).ConfigureAwait(false),
            _ => Finish(work, state)
        };

    /// <summary>Hands out assignments, or writes the report when there are none.</summary>
    /// <param name="work">The folder of the review.</param>
    /// <param name="state">The review.</param>
    /// <param name="jobs">The assignments.</param>
    internal ReviewCommandResult Ask(string work, SkepticReviewState state, IReadOnlyList<WrittenJob> jobs)
    {
        if (jobs.Count == 0)
            return Finish(work, state);

        foreach (WrittenJob job in jobs)
            folder.Assign(work, job.Job.Name, job.Text);
        folder.Save(work, state with { Jobs = [.. jobs.Select(job => job.Job)] });
        return Started(work, "start", [.. jobs.Select(job => (job.Job.Name, job.Job.Name))]);
    }

    private async Task<ReviewCommandResult> AfterReadingAsync(
        string work, SkepticReviewState state, IReadOnlyList<string> listed, CancellationToken cancellationToken)
    {
        List<(SkepticJob Job, string Left)> again = [];
        foreach (SkepticJob job in state.Jobs)
        {
            if (job.Part == SkepticPart.Rules)
            {
                // Rules that were good the first time are not asked again, and then there is no second answer.
                string answer = folder.Answer(work, SkepticReading.Again(job.Name)) is { Length: > 0 } second ? second : folder.Answer(work, job.Name);
                (state, string? refused) = await rules.UseAsync(state, job.Items, answer, cancellationToken).ConfigureAwait(false);
                if (refused is not null && !job.IsRepeated)
                    again.Add((job, $"An earlier answer was refused: {refused} Write the whole answer again."));
                else if (refused is not null)
                    state = state with { Missing = [.. state.Missing, $"{ReviewSkepticOutcome.Unfinished}: no rules were made from {FileNames.Short(job.Items)}, because the answer was refused: {refused} This review used the rules it had."] };
            }
            else if (!job.IsRepeated && reading.Unanswered(state.Root, listed, job, reading.Answer(work, job)) is { Count: > 0 } left)
            {
                again.Add((job, $"Someone else did the rest. Do only these, and nothing that is not on this list:\n\n{string.Join('\n', left.Select(one => $"- {one}"))}"));
            }
        }

        if (again.Count > 0)
            return AskAgain(work, state, again);

        SkepticReviewState collected = reading.Collect(work, state, listed) with { Stage = SkepticStage.Settling };
        return collected.Reports.Count > 0
            ? Ask(work, collected, [assignments.Settle(state.Root, BriefOf(work, state), collected.Reports)])
            : await ProveAsync(work, collected, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ReviewCommandResult> AfterSettlingAsync(
        string work, SkepticReviewState state, IReadOnlyList<string> listed, CancellationToken cancellationToken)
    {
        SkepticJob job = state.Jobs[0];
        WorkerAnswer answer = reading.Answer(work, job);
        string[] left = [.. job.Items.Where(id => !answer.Numbered.Any(line => line.Numbers.Contains(id, StringComparer.Ordinal)))];
        if (left.Length > 0 && !job.IsRepeated)
            return AskAgain(work, state, [(job, $"Someone else settled the rest. Settle only these: {string.Join(", ", left)}.")]);

        SettledReports settled = settler.Settle(state.Root, listed, state.Reports, answer, state.Settings);
        SkepticReviewState next = state with
        {
            Findings = ReportSettler.Sorted([.. state.Findings, .. settled.Findings]),
            Opinions = settled.Opinions,
            Dropped = settled.Dropped,
            Notes = [.. state.Notes, .. settled.Notes],
            Missing = left.Length == 0 ? state.Missing : [.. state.Missing, string.Create(CultureInfo.InvariantCulture, $"{ReviewSkepticOutcome.Unfinished}: nobody tried to disprove {left.Length} of {state.Reports.Count} reports")]
        };
        SkepticReviewState tried = await mistakes.TryAsync(work, next, listed, cancellationToken).ConfigureAwait(false);
        return await ProveAsync(work, tried, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ReviewCommandResult> ProveAsync(string work, SkepticReviewState state, CancellationToken cancellationToken)
    {
        IReadOnlyList<(string Id, SkepticFinding Finding)> serious = SkepticProving.Candidates(state);
        if (serious.Count == 0)
            return Finish(work, state);

        string? problem = state.Request.PullRequest
            ? "this review never runs code from someone else"
            : await proving.FindProblemAsync(cancellationToken).ConfigureAwait(false);
        return problem is null
            ? Ask(work, state with { Stage = SkepticStage.Proving }, [assignments.Prove(state.Root, BriefOf(work, state), serious)])
            : Finish(work, state with { Notes = [.. state.Notes, $"No script tried to show the serious findings: {problem}."] });
    }

    private async Task<ReviewCommandResult> AfterProvingAsync(
        string work, SkepticReviewState state, IReadOnlyList<string> listed, CancellationToken cancellationToken)
    {
        SkepticJob job = state.Jobs[0];
        WorkerAnswer answer = reading.Answer(work, job);
        List<string> notes = [.. state.Notes];
        IReadOnlyList<ScriptRun> runs = await proving.RunAsync(work, state, job, listed, notes, cancellationToken).ConfigureAwait(false);
        SkepticReviewState ran = state with { Runs = runs, Notes = notes };
        ScriptRun[] failed = [.. runs.Where(run => !run.HasRun)];
        string[] silent = [.. job.Items.Where(id => !runs.Any(run => SkepticProving.IdOf(run) == id) && !SaysWhyNot(id))];
        if (!job.IsRepeated && failed.Length + silent.Length > 0)
        {
            string broken = string.Join("\n\n", failed.Select(run => $"`{run.Script}` did not run to its end. Repair it, under the same name:\n\n```text\n{run.Output}\n```"));
            string open = silent.Length == 0 ? string.Empty : $"\n\nNobody answered these yet: {string.Join(", ", silent)}.";
            return AskAgain(work, ran, [(job, $"{broken}{open}".Trim())]);
        }

        SkepticReviewState applied = SkepticProving.Apply(ran);
        return Finish(work, silent.Length == 0 ? applied : applied with
        {
            Missing = [.. applied.Missing, $"{ReviewSkepticOutcome.Unfinished}: nobody tried to show {string.Join(", ", silent)} with a script, or said why not"]
        });

        // A line that names a script nobody wrote is no reason.
        bool SaysWhyNot(string id) => answer.Numbered.Any(line => line.Numbers.Contains(id, StringComparer.Ordinal) && !SkepticProving.IsScript(line.Part(0)));
    }

    private ReviewCommandResult AskAgain(string work, SkepticReviewState state, IReadOnlyList<(SkepticJob Job, string Left)> again)
    {
        foreach ((SkepticJob job, string left) in again)
            folder.Assign(work, SkepticReading.Again(job.Name), $"{folder.Assignment(work, job.Name)}\n\n# What is left\n\n{left}");
        folder.Save(work, state with { Jobs = [.. state.Jobs.Select(job => job with { IsRepeated = true })] });
        return Started(work, "again", [.. again.Select(one => (one.Job.Name, SkepticReading.Again(one.Job.Name)))]);
    }

    private ReviewCommandResult Finish(string work, SkepticReviewState state)
    {
        SkepticReport report = new(state.Missing.Count == 0 ? SkepticStatus.Complete : SkepticStatus.Incomplete, state.Missing, state.Findings)
        {
            Opinions = state.Opinions,
            Dropped = state.Dropped,
            Similar = state.Similar,
            Wishes = state.Wishes,
            Notes = [.. state.Notes, log.Describe(work), $"This report, the answers and the scripts stay in `{work}` for {SkepticWorkFolder.Kept.Days} days."]
        };
        IReadOnlyList<string> lines = SkepticReportWriter.Lines(report);
        folder.Write(work, SkepticToolLog.ReportFile, string.Join('\n', lines) + "\n");
        folder.Save(work, state with { Stage = SkepticStage.Done, Jobs = [] });
        bool fails = state.Missing.Count > 0 || state.Findings.Any(finding => finding.Severity <= ReviewFixLevel.Major);
        return new ReviewCommandResult(fails ? 1 : 0, Epilogue: lines);
    }

    private static ReviewCommandResult Started(string work, string word, IReadOnlyList<(string Name, string File)> jobs) => new(
        0,
        Epilogue:
        [
            .. jobs.Select(job => $"{word}: {job.Name} | Your assignment: {Path.Combine(work, $"{job.File}.md")}. Your answer: {Path.Combine(work, $"{job.File}.answer.md")}."),
            $"then: kyber-weave review skeptic next \"{work}\""
        ]);

    private static SkepticBrief BriefOf(string work, SkepticReviewState state) =>
        new(work, state.HasIntent ? "intent.md" : null, state.Promises, [], state.Guidance, new Dictionary<string, string>(StringComparer.Ordinal));
}
