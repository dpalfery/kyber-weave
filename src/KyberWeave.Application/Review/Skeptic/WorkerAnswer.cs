using System.Text.RegularExpressions;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>What a worker wrote, taken apart line by line.</summary>
/// <param name="Text">The whole answer.</param>
/// <param name="Findings">The problems it reports.</param>
/// <param name="Numbered">The lines that start with a number, such as <c>P3</c>, <c>M2a</c> or <c>F002 F019</c>: the numbers and the other parts.</param>
/// <param name="Unread">Lines that look like an answer and are in no agreed form.</param>
/// <param name="Wish">The check the worker wished a tool had done, or null.</param>
internal sealed partial record WorkerAnswer(
    string Text, IReadOnlyList<SkepticFinding> Findings, IReadOnlyList<NumberedLine> Numbered, IReadOnlyList<string> Unread, string? Wish)
{
    /// <summary>Whether it says anything at all: a problem, an answered number, or that there is nothing.</summary>
    internal bool IsUsable => Findings.Count > 0 || Numbered.Count > 0 || NoFindings().IsMatch(Text);

    /// <summary>Reads an answer.</summary>
    /// <param name="text">The text of the answer file.</param>
    internal static WorkerAnswer Read(string text)
    {
        List<SkepticFinding> findings = [];
        List<NumberedLine> numbered = [];
        List<string> unread = [];
        string? wish = null;
        foreach (string line in text.ReplaceLineEndings("\n").Split('\n').Select(line => line.Trim()))
        {
            string[] parts = Split(line);
            if (Wished().Match(line) is { Success: true } wished)
                wish = wished.Groups["what"].Value.Trim();
            else if (ReadNumbers(parts) is { } answer)
                numbered.Add(answer);
            else if (ReadFinding(parts) is { } finding)
                findings.Add(finding);
            else if (LooksLikeFinding().IsMatch(line))
                unread.Add(line);
        }

        return new WorkerAnswer(text, findings, numbered, unread, wish is null || Nothing().IsMatch(wish) ? null : wish);
    }

    /// <summary>The severity a word names, or null.</summary>
    /// <param name="word">The word.</param>
    internal static ReviewFixLevel? SeverityOf(string word) =>
        Enum.GetValues<ReviewFixLevel>().Cast<ReviewFixLevel?>().FirstOrDefault(level => string.Equals(level.ToString(), Bare(word), StringComparison.OrdinalIgnoreCase));

    /// <summary>A part without the marks around it.</summary>
    /// <param name="part">The part.</param>
    internal static string Bare(string part) => part.Trim(' ', '*', '-', '`', '_');

    private static SkepticFinding? ReadFinding(string[] parts)
    {
        if (parts.Length < 4 || SeverityOf(parts[0]) is not { } severity || KindOf(parts[1]) is not { } kind || parts[3].Length == 0)
            return null;

        string proof = string.Join(" | ", parts.Skip(4)).Trim();
        return new SkepticFinding(severity, kind, Bare(parts[2]), parts[3].TrimEnd('.')) { Proof = proof.Length == 0 ? null : proof.TrimEnd('.') };
    }

    private static SkepticKind? KindOf(string word) => Bare(word).ToUpperInvariant() switch
    {
        "BUG" => SkepticKind.Bug,
        "SECURITY" => SkepticKind.Security,
        "PROMISE" => SkepticKind.Promise,
        "STRUCTURE" => SkepticKind.Structure,
        "REPEATED" or "REPEATED CODE" => SkepticKind.Repeated,
        "CLARITY" => SkepticKind.Clarity,
        "TESTS" or "TEST" => SkepticKind.Tests,
        "DOCUMENTS" or "DOCUMENT" => SkepticKind.Documents,
        _ => null
    };

    private static NumberedLine? ReadNumbers(string[] parts)
    {
        if (!Numbers().IsMatch(Bare(parts[0])))
        {
            // "P5 see P1." says the same as "P5 | see P1".
            return parts.Length == 1 && SameAs().Match(parts[0]) is { Success: true } same
                ? new NumberedLine([same.Groups["mine"].Value], [$"see {same.Groups["other"].Value}"])
                : null;
        }

        return parts.Length < 2 ? null : new NumberedLine([.. Number().Matches(parts[0]).Select(one => one.Value)], [.. parts.Skip(1)]);
    }

    /// <summary>Splits at the bars between the parts, and not at a bar inside code.</summary>
    private static string[] Split(string line)
    {
        List<string> parts = [];
        bool isCode = false;
        int start = 0;
        for (int at = 0; at < line.Length; at++)
        {
            if (line[at] == '`')
                isCode = !isCode;
            if (line[at] != '|' || isCode || (at > 0 && line[at - 1] != ' ') || (at + 1 < line.Length && line[at + 1] != ' '))
                continue;

            parts.Add(line[start..at].Trim());
            start = at + 1;
        }

        parts.Add(line[start..].Trim());
        return [.. parts];
    }

    [GeneratedRegex(@"^\W*no findings\b", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex NoFindings();

    [GeneratedRegex(@"^\W*wish\W*:\W*(?<what>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Wished();

    [GeneratedRegex(@"^\W*none\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Nothing();

    [GeneratedRegex(@"^\W*(?:critical|major|minor|nitpick|[PSF]\d+|M\d+[a-km])\b\W*[|:—–(-]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LooksLikeFinding();

    [GeneratedRegex(@"^(?:(?:[PSF]\d+|M\d+[a-km])[\s,*`]*)+$", RegexOptions.CultureInvariant)]
    private static partial Regex Numbers();

    [GeneratedRegex(@"[PSF]\d+|M\d+[a-km]", RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    [GeneratedRegex(@"^\W*(?<mine>[PSF]\d+|M\d+[a-km])\W+see\W+(?<other>[PSF]\d+|M\d+[a-km])\W*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SameAs();
}

/// <summary>One line that answers a number.</summary>
/// <param name="Numbers">The numbers it answers.</param>
/// <param name="Parts">What stands after them.</param>
internal sealed record NumberedLine(IReadOnlyList<string> Numbers, IReadOnlyList<string> Parts)
{
    /// <summary>A part without the marks around it, or an empty text when it is not there.</summary>
    /// <param name="at">Which part.</param>
    internal string Part(int at) => at < Parts.Count ? WorkerAnswer.Bare(Parts[at]) : string.Empty;

    /// <summary>The number of another line that says the same, or null.</summary>
    internal string? SeeAlso => Part(0) is var first && first.StartsWith("see ", StringComparison.OrdinalIgnoreCase) ? WorkerAnswer.Bare(first[4..]).TrimEnd('.') : null;
}
