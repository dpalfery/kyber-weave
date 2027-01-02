using System.Globalization;
using KyberWeave.Application.Review.Evidence;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Finds the changed lines that could be wrong without a test that notices, as one finding with a list.</summary>
/// <param name="untested">Finds the lines no test ran.</param>
/// <remarks>The deliberate mistakes were made when the tests ran, so this only reads their receipt.</remarks>
public sealed class TestFacts(IUntestedLineFinder untested)
{
    private const int ManyLines = 30;

    /// <summary>Runs the checks the settings ask for.</summary>
    /// <param name="known">The change, its settings and whether the tests passed.</param>
    /// <param name="sources">The changed code.</param>
    /// <param name="notes">Receives what limits these checks.</param>
    internal IReadOnlyList<SkepticFinding> Find(SkepticFacts known, IReadOnlyList<ChangedSource> sources, List<string> notes)
    {
        if (!known.Tests.HasTests)
            return [];
        if (known.Tests.Proof is not { } proof)
            return [.. WithoutAnyTest(known.Change, sources)];

        bool isMeasured = false;
        List<string> details = [];
        string place = string.Empty;
        if (known.Settings.Coverage)
        {
            UntestedLines found = untested.Find(known.Root, known.Change, proof.StartedAt);
            isMeasured = found.HasReport;
            IReadOnlyList<LineRange> never = found.Lines;
            if (!found.HasReport)
                notes.Add("The test run wrote no coverage report under `artifacts/`, `TestResults/` or `coverage/`, so nobody knows which changed lines it ran.");
            foreach (IGrouping<string, LineRange> file in never.GroupBy(line => line.Path, StringComparer.Ordinal))
                details.Add($"No test runs `{file.Key}`, line {string.Join(", ", file.Select(Describe))}.");
            place = never.Count > 0 ? $"{never[0].Path}:{never[0].First}" : place;
        }

        if (known.Settings.DeliberateMistakes && ReadMistakes(known.Change, proof, notes) is { } made)
        {
            isMeasured |= made.Tried > 0;
            details.AddRange(made.Unnoticed.GroupBy(one => (one.Path, one.Line)).Select(line => Describe([.. line])));
            if (place.Length == 0 && made.Unnoticed.Count > 0)
                place = string.Create(CultureInfo.InvariantCulture, $"{made.Unnoticed[0].Path}:{made.Unnoticed[0].Line}");
        }

        return details.Count == 0
            ? isMeasured ? [] : [.. WithoutAnyTest(known.Change, sources)]
            :
            [
                new SkepticFinding(ReviewFixLevel.Minor, SkepticKind.Tests, place, "These changed lines can be wrong without a failing test.")
                {
                    Proof = "the tests ran on exactly this code",
                    Fix = "add a test for each line that matters",
                    Details = details
                }
            ];
    }

    /// <summary>A lot of new code in a change that touches no test. It is the weaker sign, used only when nothing measured the tests.</summary>
    private static IEnumerable<SkepticFinding> WithoutAnyTest(ReviewedChange change, IReadOnlyList<ChangedSource> sources)
    {
        if (change.Files.Any(file => TestFiles.Holds(file.Path)) || sources.Any(source => source.TouchesOwnTests))
            yield break;

        // Code that only moved is not new, and the tests it had still reach it.
        Dictionary<string, int> removed = change.Files.SelectMany(file => file.Hunks).SelectMany(hunk => hunk.Removed).CountBy(line => line.Trim(), StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
        (ChangedSource Source, int Lines)[] added =
        [
            .. sources.Where(source => source.Language is not null)
                .Select(source => (source, source.Added.Count(line => !string.IsNullOrWhiteSpace(source.Code[line - 1]) && !IsMoved(source.Lines[line - 1].Trim()))))
                .OrderByDescending(one => one.Item2)
        ];
        int all = added.Sum(one => one.Lines);
        if (all < ManyLines)
            yield break;

        yield return new SkepticFinding(
            ReviewFixLevel.Minor,
            SkepticKind.Tests,
            string.Create(CultureInfo.InvariantCulture, $"{added[0].Source.Path}:{added[0].Source.Added.Min()}"),
            string.Create(CultureInfo.InvariantCulture, $"This change has {all} new lines of product code and touches no test."))
        {
            Proof = "no changed file holds a test",
            Fix = "add a test for what is new"
        };

        bool IsMoved(string line)
        {
            if (!removed.TryGetValue(line, out int left) || left == 0)
                return false;

            removed[line] = left - 1;
            return true;
        }
    }

    private static MistakeResult? ReadMistakes(ReviewedChange change, TestProof proof, List<string> notes)
    {
        if (proof.Mistakes is not { } made || made.BaseCommit != change.BaseCommit)
        {
            notes.Add(proof.Mistakes is null
                ? "No mistake was made on purpose in this code, so nobody knows what its tests would miss. `kyber-weave review test-proof` does it."
                : "The mistakes of the last test run were made in another change, so they say nothing here. Run `kyber-weave review test-proof` with the same `--base`.");
            return null;
        }

        notes.AddRange(made.Result.Notes);
        notes.Add(MistakeProofs.Describe(made.Result));
        return made.Result;
    }

    private static string Describe(DeliberateMistake[] line) => string.Create(
        CultureInfo.InvariantCulture,
        $"`{line[0].Path}:{line[0].Line}`: in `{line[0].Code.Replace('`', '\'')}`, {line[0].What}, and no test failed.{(line.Length > 1 ? $" The same for {line.Length - 1} more on this line." : string.Empty)}");

    private static string Describe(LineRange range) => range.First == range.Last
        ? range.First.ToString(CultureInfo.InvariantCulture)
        : string.Create(CultureInfo.InvariantCulture, $"{range.First} to {range.Last}");
}
