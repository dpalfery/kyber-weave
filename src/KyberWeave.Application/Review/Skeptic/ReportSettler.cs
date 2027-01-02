using System.Text.RegularExpressions;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>What is left of the reports after someone tried to disprove them.</summary>
/// <param name="Findings">What stands and has its proof.</param>
/// <param name="Opinions">What stands without one.</param>
/// <param name="Dropped">What was shown to be wrong, with the proof.</param>
/// <param name="Notes">What a reader must know about it.</param>
internal sealed record SettledReports(
    IReadOnlyList<SkepticFinding> Findings, IReadOnlyList<SkepticFinding> Opinions, IReadOnlyList<string> Dropped, IReadOnlyList<string> Notes);

/// <summary>Applies the answer about the reports. A report goes away only when the reason checks out.</summary>
/// <param name="files">Searches the files.</param>
/// <param name="proofs">Checks the places and the quotes.</param>
public sealed partial class ReportSettler(IFileSystem files, ProofCheck proofs)
{
    /// <summary>Joins, rates and drops the reports as the answer says.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="listed">The repository's files.</param>
    /// <param name="reports">The reports, in the order of their numbers.</param>
    /// <param name="answer">The answer.</param>
    /// <param name="settings">What the review reports, and where the project wrote its rules down.</param>
    internal SettledReports Settle(string root, IReadOnlyList<string> listed, IReadOnlyList<SkepticFinding> reports, WorkerAnswer answer, ReviewSkeptic settings)
    {
        List<SkepticFinding> findings = [];
        List<SkepticFinding> opinions = [];
        List<string> dropped = [];
        List<string> notes = [];
        HashSet<string> done = new(StringComparer.Ordinal);
        int tooSmall = 0;
        foreach (NumberedLine line in answer.Numbered)
        {
            SkepticFinding[] mine = [.. line.Numbers.Where(done.Add).Select(id => Find(reports, id)).OfType<SkepticFinding>()];
            if (mine.Length == 0)
                continue;

            if (string.Equals(line.Part(0), "dropped", StringComparison.OrdinalIgnoreCase))
            {
                string reason = line.Part(1);
                string shown = line.Part(3);
                if (mine.All(one => IsDisproved(root, listed, one, reason, line.Part(2), shown)))
                {
                    dropped.AddRange(mine.Select(one => $"`{one.Place}`: {one.What}. {reason}: `{shown}`{(line.Part(2).Length > 1 ? $" (`{line.Part(2)}`)" : string.Empty)}"));
                    continue;
                }

                notes.Add($"`{mine[0].Place}` was called {(reason.Length > 0 ? reason : "wrong")}, but the proof for that does not check out, so the finding stays.");
                Add(mine, mine[0]);
                continue;
            }

            SkepticFinding main = mine.OrderBy(one => one.Severity).First();
            Add(mine, WorkerAnswer.SeverityOf(line.Part(0)) is { } severity
                ? main with
                {
                    Severity = severity,
                    Place = proofs.IsPlace(root, listed, line.Part(1)) ? line.Part(1) : main.Place,
                    What = line.Part(2).Length > 0 ? line.Parts[2].TrimEnd('.') : main.What,
                    Fix = line.Part(3).Length > 0 ? line.Parts[3].TrimEnd('.') : null
                }
                : main);
        }

        // What nobody settled stays as it was reported.
        for (int at = 0; at < reports.Count; at++)
        {
            if (done.Add(SkepticAssignments.IdOf(at)))
                Add([reports[at]], reports[at]);
        }

        if (tooSmall > 0)
            notes.Add($"{tooSmall} reports turned out smaller than what this review reports.");
        return new SettledReports(Sorted(findings), Sorted(opinions), dropped, notes);

        void Add(SkepticFinding[] joined, SkepticFinding result)
        {
            // Code makes a named mistake at the place of its report, and the tests decide about that report alone.
            SkepticFinding[] named = [.. joined.Where(one => AskedMistakes.Read(one) is not null)];
            foreach (SkepticFinding one in named.DistinctBy(AskedMistakes.Read))
                AddOne([one], one with { Severity = result.Severity, What = joined.Length == 1 ? result.What : one.What, Fix = result.Fix });
            if (named.Length < joined.Length)
                AddOne([.. joined.Except(named)], result);
        }

        void AddOne(SkepticFinding[] joined, SkepticFinding result)
        {
            // One good proof is enough for what was joined, and it must be about the kind of finding it came with.
            (SkepticFinding Finding, string? Problem)[] checkedOnes = [.. joined.Select(one => proofs.Check(root, listed, settings.RuleSources ?? [], one))];
            (SkepticFinding Finding, string? Problem) best = checkedOnes.FirstOrDefault(one => one.Problem is null, checkedOnes[0]);
            bool isRuleMissing = best is { Problem: not null, Finding.Kind: SkepticKind.Structure };
            SkepticFinding made = result with
            {
                Kind = best.Finding.Kind,
                Proof = best.Problem is null ? best.Finding.Proof : null,
                Severity = isRuleMissing && result.Severity < ReviewFixLevel.Minor ? ReviewFixLevel.Minor : result.Severity,
                Details =
                [
                    .. joined.SelectMany(one => one.Details),
                    .. joined.Where(one => one.Place != result.Place).Select(one => $"`{one.Place}`: {one.What}"),
                    .. best.Problem is null ? [] : new[] { $"Not proven: {best.Problem}.{(best.Finding.Proof is { } said ? $" It said: {said}." : string.Empty)}" }
                ]
            };
            if (made.Severity > settings.MinimumSeverity)
                tooSmall++;
            else
                (best.Problem is null ? findings : opinions).Add(made);
        }
    }

    /// <summary>The worst first, and in the order they came within one severity.</summary>
    /// <param name="findings">The findings.</param>
    internal static IReadOnlyList<SkepticFinding> Sorted(IEnumerable<SkepticFinding> findings) => [.. findings.OrderBy(one => one.Severity)];

    private bool IsDisproved(string root, IReadOnlyList<string> listed, SkepticFinding report, string reason, string place, string shown)
    {
        if (string.Equals(reason, "nobody", StringComparison.OrdinalIgnoreCase))
            return IsNowhereElse(root, listed, report, shown);

        // That the code does not do it can only be shown by the code the report is about.
        bool isSameFile = FileOf(place) == FileOf(report.Place);
        return reason.ToUpperInvariant() is "WRONG" or "HANDLED" or "CHOSEN"
            && (isSameFile || !string.Equals(reason, "wrong", StringComparison.OrdinalIgnoreCase))
            && (report.Severity != ReviewFixLevel.Critical || !string.Equals(reason, "chosen", StringComparison.OrdinalIgnoreCase))
            && proofs.IsQuoteFrom(root, listed, place, shown);
    }

    private bool IsNowhereElse(string root, IReadOnlyList<string> listed, SkepticFinding report, string wanted) =>
        wanted.Length > 2
        && !listed.Where(path => path != FileOf(report.Place) && TextFile().IsMatch(path))
            .AsParallel()
            .Any(path => files.ReadAllText(Path.Combine(root, path)).Contains(wanted, StringComparison.OrdinalIgnoreCase));

    private static SkepticFinding? Find(IReadOnlyList<SkepticFinding> reports, string id) =>
        int.TryParse(id.AsSpan(1), out int number) && id[0] == 'F' && number >= 1 && number <= reports.Count ? reports[number - 1] : null;

    private static string FileOf(string place) => place.Split(':')[0];

    [GeneratedRegex(@"\.(?:cs|csproj|props|targets|json|ya?ml|md|tsx?|jsx?|mjs|rs|toml|swift|py|sh|ps1|sql|go|xml|config|txt)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TextFile();
}
