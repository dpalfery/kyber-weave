using System.Text.RegularExpressions;
using KyberWeave.Application.Review.Rules;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Checks what code can check about a proof: that the place is there, that a quoted rule is written, and that nothing is missing.</summary>
/// <param name="files">Reads the files.</param>
public sealed partial class ProofCheck(IFileSystem files)
{
    // Shorter than this, a quote or a proof fits almost anything.
    private const int ShortestQuote = 15;
    private const int ShortestProof = 15;

    /// <summary>A finding with its proof checked.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="listed">The repository's files.</param>
    /// <param name="ruleSources">Where the project wrote its rules down, as the setting says it.</param>
    /// <param name="finding">The finding.</param>
    /// <returns>The finding and why it is not proven, or null when it is.</returns>
    internal (SkepticFinding Finding, string? Problem) Check(
        string root, IReadOnlyList<string> listed, IReadOnlyList<string> ruleSources, SkepticFinding finding)
    {
        if (!IsPlace(root, listed, finding.Place))
            return (finding, $"`{finding.Place}` is not a place in this project");

        string proof = finding.Proof ?? string.Empty;
        if (finding.Kind == SkepticKind.Structure && FindRuleProblem(root, listed, ruleSources, proof) is { } problem)
        {
            // Without a written rule a team has decided nothing that the change could break.
            return (finding.Severity < ReviewFixLevel.Minor ? finding with { Severity = ReviewFixLevel.Minor } : finding, problem);
        }

        if (proof.Length < ShortestProof)
            return (finding, "no proof was given");
        if (finding.Kind is SkepticKind.Repeated or SkepticKind.Documents && !PlacesIn(proof).Any(place => place != finding.Place && IsPlace(root, listed, place)))
            return (finding, "the other place was not named");
        return (finding, null);
    }

    /// <summary>Whether a text names a file of the project, and a line that the file has. In a file that cannot be read, every line counts.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="listed">The repository's files.</param>
    /// <param name="place">The place, such as <c>src/A.cs:12</c>.</param>
    internal bool IsPlace(string root, IReadOnlyList<string> listed, string place)
    {
        Match found = Place().Match(place);
        string path = found.Groups["path"].Value;
        if (!found.Success || !listed.Contains(path, StringComparer.Ordinal))
            return false;

        return !found.Groups["line"].Success
            || (int.TryParse(found.Groups["line"].Value, out int line) && line >= 1
                && (GuardedFiles.TextOf(files, Path.Combine(root, path)) is not { } text || line <= text.AsSpan().Count('\n') + 1));
    }

    /// <summary>Whether a file holds a quoted line, apart from the spaces in it.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="listed">The repository's files.</param>
    /// <param name="place">The place the quote is from.</param>
    /// <param name="quote">The quote.</param>
    internal bool IsQuoteFrom(string root, IReadOnlyList<string> listed, string place, string quote)
    {
        string path = Place().Match(place).Groups["path"].Value;
        string wanted = Plain(quote);
        return wanted.Length >= ShortestQuote && listed.Contains(path, StringComparer.Ordinal)
            && GuardedFiles.TextOf(files, Path.Combine(root, path)) is { } text && Plain(text).Contains(wanted, StringComparison.Ordinal);
    }

    /// <summary>Why no quote in the proof is a rule of the project, or null when one is.</summary>
    private string? FindRuleProblem(string root, IReadOnlyList<string> listed, IReadOnlyList<string> ruleSources, string proof)
    {
        const string notWritten = "no rule of this project says so in these words";
        string[] quotes = [.. Quotes().Matches(proof).Select(quote => Plain(quote.Groups["text"].Value)).Where(quote => quote.Length >= ShortestQuote)];
        if (quotes.Length == 0)
            return notWritten;

        bool isAllRead = true;
        foreach (string path in listed.Where(path => path == ReviewRuleSet.WrittenFile || path == ReviewRuleSet.GeneratedFile || RuleFile().IsMatch(path) || RuleSourceList.Holds(ruleSources, path)))
        {
            string? text = GuardedFiles.TextOf(files, Path.Combine(root, path));
            isAllRead &= text is not null;
            if (text is not null && Plain(text) is var plain && quotes.Any(quote => plain.Contains(quote, StringComparison.OrdinalIgnoreCase)))
                return null;
        }

        return isAllRead ? notWritten : "a file that can hold this rule could not be read";
    }

    private static IEnumerable<string> PlacesIn(string text) => Place().Matches(text).Select(place => place.Value);

    // Markdown and quoting marks differ between a file and a quote from it.
    private static string Plain(string text) => Ignored().Replace(text, " ").Trim();

    [GeneratedRegex(@"(?<path>[\w.@+-]+(?:/[\w.@+-]+)*\.\w+)(?::(?<line>\d+))?", RegexOptions.CultureInvariant)]
    private static partial Regex Place();

    [GeneratedRegex("""["“`](?<text>[^"”`]+)["”`]""", RegexOptions.CultureInvariant)]
    private static partial Regex Quotes();

    [GeneratedRegex(@"[\s`*_""“”]+", RegexOptions.CultureInvariant)]
    private static partial Regex Ignored();

    [GeneratedRegex(@"(?:^|/)(?:AGENTS|REVIEW|CONTRIBUTING)\.md$|(?:^|/)(?:standards|adr|architecture)/.+\.md$|architecture[^/]*\.md$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RuleFile();
}
