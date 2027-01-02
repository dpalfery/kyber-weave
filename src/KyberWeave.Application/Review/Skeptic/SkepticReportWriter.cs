using System.Globalization;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Writes a finished review as text, in the same form each time.</summary>
internal static class SkepticReportWriter
{
    /// <summary>The lines of the report.</summary>
    /// <param name="report">The review.</param>
    internal static IReadOnlyList<string> Lines(SkepticReport report)
    {
        List<string> lines =
        [
            report.Status == SkepticStatus.Complete
                ? "STATUS: COMPLETE"
                : $"STATUS: {report.Status.ToString().ToUpperInvariant()} — {string.Join("; ", report.Missing)}"
        ];
        if (report.Status == SkepticStatus.Blocked)
            return lines;

        lines.AddRange([string.Empty, $"FINDINGS: {Count(report.Findings)}", string.Empty]);
        AddFindings(lines, report.Findings);
        if (report.Opinions.Count > 0)
        {
            lines.AddRange([string.Empty, string.Create(CultureInfo.InvariantCulture, $"OPINIONS: {report.Opinions.Count}, not proven"), string.Empty]);
            AddFindings(lines, report.Opinions);
        }

        AddList(lines, "DROPPED", report.Dropped);
        AddList(lines, "LOOKS ALIKE, for you to judge", [.. report.Similar.Select(Describe)]);
        AddList(lines, "LOOKS WRONG, for you to judge", report.Suspicious);
        AddList(lines, "CHECKS A TOOL COULD DO, asked for by a worker", [.. report.Wishes.Distinct(StringComparer.OrdinalIgnoreCase)]);
        AddList(lines, "NOTES", report.Notes);
        return lines;
    }

    /// <summary>A pair of methods in words.</summary>
    /// <param name="pair">The pair.</param>
    internal static string Describe(SimilarMethods pair) => pair.SameLines > 0
        ? string.Create(CultureInfo.InvariantCulture, $"`{pair.Name}` at `{pair.Changed.Path}:{pair.Changed.First}` repeats {pair.SameLines} lines of `{pair.Other.Path}:{pair.Other.First}`")
        : string.Create(
            CultureInfo.InvariantCulture,
            $"`{pair.Name}` at `{pair.Changed.Path}:{pair.Changed.First}` and `{pair.OtherName}` at `{pair.Other.Path}:{pair.Other.First}` ({pair.Likeness:P0} the same shape)");

    private static void AddFindings(List<string> lines, IReadOnlyList<SkepticFinding> findings)
    {
        if (findings.Count == 0)
            lines.Add("No findings.");

        foreach (SkepticFinding finding in findings.OrderBy(one => one.Severity).ThenBy(one => one.Place, StringComparer.Ordinal))
        {
            string proof = finding.Proof is null ? string.Empty : $" Proof: {Sentence(finding.Proof)}";
            string fix = finding.Fix is null ? string.Empty : $" Fix: {Sentence(finding.Fix)}";
            lines.Add($"- **{finding.Severity}** — {NameOf(finding.Kind)} — `{finding.Place}`: {Sentence(finding.What)}{proof}{fix}");
            lines.AddRange(finding.Details.Select(detail => $"  - {detail}"));
        }
    }

    private static void AddList(List<string> lines, string title, IReadOnlyList<string> items)
    {
        if (items.Count == 0)
            return;

        lines.AddRange([string.Empty, $"{title}: {items.Count}", string.Empty]);
        lines.AddRange(items.Select(item => $"- {item}"));
    }

    private static string Sentence(string text) => text.TrimEnd() is [.., '.' or '!' or '?'] done ? done : $"{text.TrimEnd()}.";

    private static string Count(IReadOnlyList<SkepticFinding> findings)
    {
        int Of(ReviewFixLevel level) => findings.Count(finding => finding.Severity == level);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{Of(ReviewFixLevel.Critical)} critical, {Of(ReviewFixLevel.Major)} major, {Of(ReviewFixLevel.Minor)} minor, {Of(ReviewFixLevel.Nitpick)} nitpick");
    }

    /// <summary>The word for a kind.</summary>
    /// <param name="kind">The kind.</param>
    internal static string NameOf(SkepticKind kind) => kind switch
    {
        SkepticKind.Bug => "bug",
        SkepticKind.Security => "security",
        SkepticKind.Promise => "promise",
        SkepticKind.Structure => "structure",
        SkepticKind.Repeated => "repeated code",
        SkepticKind.Clarity => "clarity",
        SkepticKind.Tests => "tests",
        SkepticKind.Documents => "documents",
        SkepticKind.Tool => "analysis tool",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a kind of finding.")
    };
}
