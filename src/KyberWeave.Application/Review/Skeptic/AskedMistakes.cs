using System.Globalization;
using System.Text.RegularExpressions;
using KyberWeave.Contracts.Services;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Makes the mistakes that a worker says no test would notice, and lets the tests decide.</summary>
/// <param name="changes">Reads the change.</param>
/// <param name="runner">Makes the mistakes, in a copy.</param>
/// <param name="log">Counts them, because a worker asked for each.</param>
public sealed partial class AskedMistakes(IReviewChangeReader changes, IDeliberateMistakeRunner runner, SkepticToolLog log)
{
    // Each one costs a run of the tests that reach it.
    private const int Most = 24;

    /// <summary>Drops each report that a test disproves, and proves each one that no test does.</summary>
    /// <param name="work">The folder of the review.</param>
    /// <param name="state">The review, with its reports settled.</param>
    /// <param name="listed">The repository's files.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<SkepticReviewState> TryAsync(string work, SkepticReviewState state, IReadOnlyList<string> listed, CancellationToken cancellationToken)
    {
        (SkepticFinding Finding, AskedMistake Asked)[] asked =
            [.. state.Findings.Concat(state.Opinions).Select(one => (Finding: one, Asked: Read(one))).Where(one => one.Asked is not null).Select(one => (one.Finding, one.Asked!)).Take(Most)];
        if (asked.Length == 0)
            return state;
        if (state.Request.PullRequest || !state.Settings.DeliberateMistakes)
        {
            return state with
            {
                Notes =
                [
                    .. state.Notes,
                    string.Create(CultureInfo.InvariantCulture, $"{asked.Length} mistakes that the workers named were not tried on the tests, because {(state.Request.PullRequest ? "this review never runs code from someone else" : "the settings turn deliberate mistakes off")}.")
                ]
            };
        }

        ReviewedChange change = await changes.ReadAsync(state.Root, state.BaseCommit, cancellationToken).ConfigureAwait(false);
        asked = [.. asked.Select(one => (one.Finding, InCodeAsItIsNow(change, one.Asked)))];
        MistakeResult result = await runner.RunAskedAsync(state.Root, listed, change, [.. asked.Select(one => one.Asked)], state.Settings, cancellationToken).ConfigureAwait(false);
        HashSet<int> unnoticed = [.. result.Unnoticed.Select(one => one.Id)];
        HashSet<int> noticed = [.. result.Noticed];
        for (int id = 1; id <= asked.Length; id++)
            log.Add(work, SkepticToolLog.AskedMistake, failed: !unnoticed.Contains(id) && !noticed.Contains(id));

        int open = asked.Length - unnoticed.Count - noticed.Count;
        return state with
        {
            Findings = ReportSettler.Sorted(
            [
                .. state.Findings.Where(one => OutcomeOf(one) is null),
                .. asked.Where((_, at) => unnoticed.Contains(at + 1)).Select(one => one.Finding with
                {
                    Proof = $"{Words(one.Asked)} in a copy, and no unit test failed",
                    Details = [.. one.Finding.Details.Where(detail => !detail.StartsWith("Not proven:", StringComparison.Ordinal))]
                })
            ]),
            Opinions = [.. state.Opinions.Where(one => OutcomeOf(one) is null)],
            Dropped = [.. state.Dropped, .. asked.Where((_, at) => noticed.Contains(at + 1)).Select(one => $"`{one.Finding.Place}`: {one.Finding.What}. {Words(one.Asked)} in a copy, and a unit test failed")],
            Notes = open == 0 ? [.. state.Notes.Union(result.Notes)] :
            [
                .. state.Notes.Union(result.Notes),
                string.Create(CultureInfo.InvariantCulture, $"{open} of the {asked.Length} mistakes that the workers named could not be tried on the tests, so nothing decided about them.")
            ]
        };

        bool? OutcomeOf(SkepticFinding finding)
        {
            int id = Array.FindIndex(asked, one => ReferenceEquals(one.Finding, finding)) + 1;
            return noticed.Contains(id) ? true : unnoticed.Contains(id) ? false : null;
        }
    }

    /// <summary>A worker can write the code before the change first. Then the mistake is to go back to it.</summary>
    private static AskedMistake InCodeAsItIsNow(ReviewedChange change, AskedMistake asked)
    {
        IReadOnlyList<ReviewChangeHunk> hunks = change.Files.FirstOrDefault(file => file.Path == asked.Path)?.Hunks ?? [];
        bool isTurned = asked.New.Length > 0
            && hunks.Any(hunk => Holds(hunk.Removed, asked.Old) && Holds(hunk.Added, asked.New))
            && !hunks.Any(hunk => Holds(hunk.Added, asked.Old));
        return isTurned ? asked with { Old = asked.New, New = asked.Old } : asked;

        static bool Holds(IReadOnlyList<string> lines, string code) => lines.Any(line => line.Contains(code, StringComparison.Ordinal));
    }

    /// <summary>The mistake in the proof of a report about tests, or null when it names none that can be made.</summary>
    /// <param name="finding">The report.</param>
    internal static AskedMistake? Read(SkepticFinding finding)
    {
        string[] place = finding.Place.Split(':');
        if (finding.Kind != SkepticKind.Tests || TestFiles.Holds(place[0]) || place.Length < 2
            || !int.TryParse(place[1].Split('-')[0], NumberStyles.None, CultureInfo.InvariantCulture, out int line)
            || Mistake().Match(finding.Proof ?? string.Empty) is not { Success: true } said)
            return null;

        return new AskedMistake(place[0], line, said.Groups["old"].Value.Trim(), said.Groups["new"].Value.Trim());
    }

    private static string Words(AskedMistake asked) => asked.New.Length == 0 ? $"`{asked.Old}` was left out" : $"`{asked.Old}` became `{asked.New}`";

    [GeneratedRegex(@"`(?<old>[^`]+)`\s*(?:=>|->|→)\s*(?:`(?<new>[^`]*)`|nothing\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Mistake();
}
