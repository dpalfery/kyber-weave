using System.Globalization;
using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.FileSystem;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Tools;

/// <summary>Runs the project's analysis tools before and after the change, and reports what is new.</summary>
/// <param name="disk">Makes and removes the copies.</param>
/// <param name="commits">Copies the code as it was before the change.</param>
/// <param name="runner">Runs a tool.</param>
/// <param name="kept">Remembers the results before the change.</param>
/// <remarks>Most of these tools build the project, and a build runs its code. So this is for code someone trusts.</remarks>
public sealed class ToolFacts(IWritableFileSystem disk, CommitCopy commits, AnalysisToolRunner runner, KeptToolResults kept)
{
    private const int PlacesShown = 20;
    private const int RulesShown = 3;

    /// <summary>Adds what the tools find to what is known about a change.</summary>
    /// <param name="known">What is known so far.</param>
    /// <param name="files">The repository's files.</param>
    /// <param name="isTrusted">Whether the code of the change may run on this machine.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<SkepticFacts> AddAsync(SkepticFacts known, IReadOnlyList<string> files, bool isTrusted, CancellationToken cancellationToken)
    {
        ReviewTool[] tools =
        [
            .. known.Settings.Tools.Where(tool => tool.Include.Count == 0
                || known.Change.Files.Any(file => tool.Include.Any(glob => PathGlob.IsMatch(glob, file.Path))))
        ];
        if (tools.Length == 0 || known.Settings.MinimumSeverity < ReviewFixLevel.Minor)
            return known;
        if (!isTrusted)
        {
            string names = string.Join(", ", tools.Select(tool => $"`{tool.Id}`"));
            return known with { Notes = [.. known.Notes, $"Not checked with {names}, because an analysis tool can run the code of the change, and it comes from someone else."] };
        }

        List<SkepticFinding> findings = [.. known.Findings];
        List<string> notes = [.. known.Notes];
        List<string> missing = [.. known.Missing];
        foreach (ReviewTool tool in tools)
        {
            (IReadOnlyList<ToolResult>? results, string? problem) = await CompareAsync(tool, known, files, notes, cancellationToken).ConfigureAwait(false);
            if (results is null)
            {
                missing.Add($"{ReviewSkepticOutcome.Unfinished}: not checked with `{tool.Id}`, because {problem}");
                continue;
            }

            ILookup<bool, ToolResult> named = results.ToLookup(result => tool.Findings.Contains(result.Rule, StringComparer.Ordinal));
            findings.AddRange(named[true].GroupBy(result => result.Rule, StringComparer.Ordinal).Select(same => Describe(tool, [.. same])));
            notes.Add(results.Count == 0 ? $"`{tool.Id}` found nothing new." : Others(tool, [.. named[false]]));
        }

        return known with { Findings = findings, Notes = [.. notes.Where(note => note.Length > 0)], Missing = missing };
    }

    private async Task<(IReadOnlyList<ToolResult>? Results, string? Problem)> CompareAsync(
        ReviewTool tool, SkepticFacts known, IReadOnlyList<string> files, List<string> notes, CancellationToken cancellationToken)
    {
        string? box = null;
        try
        {
            box = disk.CreateTemporaryDirectory("kw-tool-");
            string copy = Path.Combine(box, "after");
            RepositoryCopy.Make(disk, known.Root, files, copy);
            ToolRun now = await runner.RunAsync(tool, copy, cancellationToken).ConfigureAwait(false);
            if (now.Reading is not { } after)
                return (null, now.Problem);
            if (now.WasStopped)
                notes.Add($"`{tool.Id}` finished its report but did not end by itself, so it was stopped.");

            // A build writes files of its own, and nobody reviews those.
            HashSet<string> own = [.. files, string.Empty];
            after = after with { Results = [.. after.Results.Where(result => own.Contains(result.Path))] };
            if (after.Results.Count == 0)
                return ([], null);

            string commit = known.Change.BaseCommit;
            ToolReading? before = kept.Find(known.Root, tool, commit, after.Tool);
            if (before is null)
            {
                string earlier = Path.Combine(box, "before");
                if (await commits.MakeAsync(known.Root, commit, earlier, cancellationToken).ConfigureAwait(false) is { } problem)
                    return (null, problem);

                ToolRun then = await runner.RunAsync(tool, earlier, cancellationToken).ConfigureAwait(false);
                if (then.Reading is null)
                    return (null, $"it failed on the code before the change: {then.Problem}");

                before = then.Reading;
                kept.Keep(known.Root, tool, commit, before);
            }

            return (NewToolResults.Of(before.Results, after.Results, known.Change), null);
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            return (null, $"a file could not be read or written ({ex.Message})");
        }
        finally
        {
            if (box is not null)
                Remove(tool, box, notes);
        }
    }

    /// <summary>A tool that is still ending can hold a file open, and that is no reason to lose what the review knows.</summary>
    private void Remove(ReviewTool tool, string box, List<string> notes)
    {
        try
        {
            disk.DeleteTreeNoFollow(box);
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            notes.Add($"The temporary folder `{box}` of `{tool.Id}` could not be deleted ({ex.Message}).");
        }
    }

    private static SkepticFinding Describe(ReviewTool tool, ToolResult[] same)
    {
        ToolResult first = same[0];
        string what = same.Length == 1 ? first.Message : string.Create(CultureInfo.InvariantCulture, $"{same.Length} new results of one rule, such as: {first.Message}");
        List<string> places = same.Length == 1 ? [] : [.. same.Take(PlacesShown).Select(result => $"`{PlaceOf(result)}`: {result.Message}")];
        if (same.Length > PlacesShown)
            places.Add(string.Create(CultureInfo.InvariantCulture, $"and {same.Length - PlacesShown} more"));
        return new SkepticFinding(ReviewFixLevel.Minor, SkepticKind.Tool, PlaceOf(first), what) { Proof = $"rule `{first.Rule}` of `{tool.Id}`", Details = places };
    }

    private static string PlaceOf(ToolResult result) => result.Path.Length == 0 ? "the whole project"
        : result.Line == 0 ? result.Path
        : string.Create(CultureInfo.InvariantCulture, $"{result.Path}:{result.Line}");

    /// <summary>One line for everything the project did not ask for, so that it can see which rules it may want.</summary>
    private static string Others(ReviewTool tool, ToolResult[] others)
    {
        if (others.Length == 0)
            return string.Empty;

        KeyValuePair<string, int>[] rules = [.. others.CountBy(result => result.Rule, StringComparer.Ordinal).OrderByDescending(rule => rule.Value).ThenBy(rule => rule.Key, StringComparer.Ordinal)];
        string most = string.Join(", ", rules.Take(RulesShown).Select(rule => string.Create(CultureInfo.InvariantCulture, $"`{rule.Key}` {rule.Value}")));
        string more = rules.Length > RulesShown ? string.Create(CultureInfo.InvariantCulture, $" and {rules.Length - RulesShown} more rules") : string.Empty;
        return string.Create(CultureInfo.InvariantCulture, $"`{tool.Id}` has {others.Length} other new results, of rules that `findings` does not name: {most}{more}.");
    }
}
