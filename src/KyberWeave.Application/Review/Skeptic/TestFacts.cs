using System.Globalization;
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
    /// <summary>Runs the checks the settings ask for.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="change">The change.</param>
    /// <param name="state">Whether the tests passed.</param>
    /// <param name="settings">The settings of the review.</param>
    /// <param name="notes">Receives what limits these checks.</param>
    internal IReadOnlyList<SkepticFinding> Find(string root, ReviewedChange change, TestProofState state, ReviewSkeptic settings, List<string> notes)
    {
        if (!state.HasTests || state.Proof is null)
            return [];

        List<string> details = [];
        string place = string.Empty;
        if (settings.Coverage)
        {
            UntestedLines found = untested.Find(root, change, state.Proof.StartedAt);
            IReadOnlyList<LineRange> never = found.Lines;
            if (!found.HasReport)
                notes.Add("The test run wrote no coverage report under `artifacts/`, `TestResults/` or `coverage/`, so nobody knows which changed lines it ran.");
            foreach (IGrouping<string, LineRange> file in never.GroupBy(line => line.Path, StringComparer.Ordinal))
                details.Add($"No test runs `{file.Key}`, line {string.Join(", ", file.Select(Describe))}.");
            place = never.Count > 0 ? $"{never[0].Path}:{never[0].First}" : place;
        }

        if (settings.DeliberateMistakes && ReadMistakes(change, state.Proof, notes) is { Unnoticed: { Count: > 0 } unnoticed })
        {
            details.AddRange(unnoticed.GroupBy(one => (one.Path, one.Line)).Select(line => Describe([.. line])));
            if (place.Length == 0)
                place = string.Create(CultureInfo.InvariantCulture, $"{unnoticed[0].Path}:{unnoticed[0].Line}");
        }

        return details.Count == 0
            ? []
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
