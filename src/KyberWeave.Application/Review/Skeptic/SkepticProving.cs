using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Lets scripts decide about the serious findings that a script can show.</summary>
/// <param name="box">Runs the scripts.</param>
/// <param name="files">Reads what the worker wrote.</param>
public sealed class SkepticProving(ClosedBox box, IFileSystem files)
{
    // Each one costs a script and a run. A change with more serious bugs than this needs work before it needs more proof.
    private const int Most = 8;

    private static readonly string[] Endings = [".cs", ".py", ".mjs"];

    /// <summary>The findings worth a script, each with its number in the findings followed by the opinions.</summary>
    /// <param name="state">The review.</param>
    internal static IReadOnlyList<(string Id, SkepticFinding Finding)> Candidates(SkepticReviewState state) =>
    [
        .. state.Findings.Concat(state.Opinions)
            .Select((finding, at) => (Id: SkepticAssignments.IdOf(at), Finding: finding))
            .Where(one => one.Finding is { Severity: <= ReviewFixLevel.Major, Kind: SkepticKind.Bug or SkepticKind.Security })
            .OrderBy(one => one.Finding.Severity)
            .Take(Most)
    ];

    /// <summary>Why no script can run here, or null.</summary>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal Task<string?> FindProblemAsync(CancellationToken cancellationToken) => box.FindProblemAsync(cancellationToken);

    /// <summary>Runs the scripts that have not run to their end yet.</summary>
    /// <param name="work">The folder of the review.</param>
    /// <param name="state">The review.</param>
    /// <param name="job">The assignment that asked for them.</param>
    /// <param name="listed">The repository's files.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>What every script did, the ones that ran before included.</returns>
    internal async Task<IReadOnlyList<ScriptRun>> RunAsync(
        string work, SkepticReviewState state, SkepticJob job, IReadOnlyList<string> listed, CancellationToken cancellationToken)
    {
        ScriptRun[] done = [.. state.Runs.Where(run => run.HasRun)];
        List<(string Name, string Text)> scripts = [];
        List<ScriptRun> unread = [];
        foreach (string id in job.Items.Where(id => !done.Any(run => IdOf(run) == id)))
        {
            string? name = Endings.Select(ending => id + ending).FirstOrDefault(file => files.FileExists(Path.Combine(work, SkepticAssignments.ScriptFolder, file)));
            if (name is null)
                continue;
            if (Read(Path.Combine(work, SkepticAssignments.ScriptFolder, name)) is { } text)
                scripts.Add((name, text));
            else
                unread.Add(new ScriptRun(name, "it could not be read, or it is larger than 1 MB", HasRun: false));
        }

        return scripts.Count == 0 ? [.. done, .. unread] : [.. done, .. unread, .. await box.RunAsync(state.Root, listed, scripts, cancellationToken).ConfigureAwait(false)];
    }

    /// <summary>Whether an answer names a script.</summary>
    /// <param name="text">A part of the answer.</param>
    internal static bool IsScript(string text) => Endings.Any(ending => text.EndsWith(ending, StringComparison.OrdinalIgnoreCase));

    /// <summary>Moves each finding to where its script puts it: shown goes to the findings, not shown to the opinions.</summary>
    /// <param name="state">The review, with the runs in it.</param>
    internal static SkepticReviewState Apply(SkepticReviewState state)
    {
        List<SkepticFinding> findings = [];
        List<SkepticFinding> opinions = [];
        int at = 0;
        foreach (SkepticFinding finding in state.Findings.Concat(state.Opinions))
        {
            string id = SkepticAssignments.IdOf(at);
            bool isFinding = at++ < state.Findings.Count;
            ScriptRun? run = state.Runs.FirstOrDefault(one => one.HasRun && IdOf(one) == id);
            if (run is null)
                (isFinding ? findings : opinions).Add(finding);
            else if (run.Output.StartsWith("SHOWN:", StringComparison.Ordinal))
                findings.Add(finding with { Proof = $"`{SkepticAssignments.ScriptFolder}/{run.Script}` ran the code and got this: {run.Output["SHOWN:".Length..].Trim()}", Details = [.. finding.Details.Where(one => !one.StartsWith("Not proven:", StringComparison.Ordinal))] });
            else
                opinions.Add(finding with { Details = [.. finding.Details, $"`{SkepticAssignments.ScriptFolder}/{run.Script}` ran the code and did not show it: {run.Output["NOT SHOWN:".Length..].Trim()}"] });
        }

        string[] failed = [.. state.Runs.Where(run => !run.HasRun).Select(run => run.Script)];
        return state with
        {
            Findings = ReportSettler.Sorted(findings),
            Opinions = ReportSettler.Sorted(opinions),
            Notes = failed.Length == 0 ? state.Notes : [.. state.Notes, $"These scripts did not run to their end, so they decided nothing: {string.Join(", ", failed)}."]
        };
    }

    /// <summary>The number in the name of a script.</summary>
    /// <param name="run">The run.</param>
    internal static string IdOf(ScriptRun run) => Path.GetFileNameWithoutExtension(run.Script);

    private string? Read(string path)
    {
        try
        {
            return files.GetLength(path) <= SkepticWorkFolder.LongestAnswer ? files.ReadAllText(path) : null;
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            return null;
        }
    }
}
