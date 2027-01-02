using System.Text.RegularExpressions;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Cuts a written requirement into the single things it promises.</summary>
internal static partial class Intent
{
    /// <summary>One promise for each sentence, list item or table row. Headings, template lines and lead-ins promise nothing.</summary>
    /// <param name="text">The issue, story, plan, spec or request.</param>
    internal static IReadOnlyList<SkepticPromise> Promises(string text)
    {
        List<string> found = [];
        bool isSkipped = false;
        foreach (string block in Blocks().Split(WithoutHidden().Replace(text.ReplaceLineEndings("\n"), string.Empty)))
        {
            string rest = block.Trim();
            if (rest.StartsWith('#'))
            {
                isSkipped = AboutTheWork().IsMatch(rest);
                rest = rest.Contains('\n', StringComparison.Ordinal) ? rest[(rest.IndexOf('\n', StringComparison.Ordinal) + 1)..].Trim() : string.Empty;
            }

            string line = Spaces().Replace(Bullet().Replace(rest, string.Empty), " ");
            if (!isSkipped && !Template().IsMatch(line))
                found.AddRange(Sentences().Split(line).Where(sentence => sentence.Any(char.IsLetter) && !sentence.EndsWith(':') && !Template().IsMatch(sentence)));
        }

        // A request of one line, or one in a form nobody foresaw, still asks for something.
        if (found.Count == 0 && text.Any(char.IsLetter))
            found.Add(Spaces().Replace(text.Trim(), " "));
        return [.. found.Distinct(StringComparer.Ordinal).Select((line, at) => new SkepticPromise($"P{at + 1}", line))];
    }

    /// <summary>The plans, specs, todos and decision records that the change edits or the intent names.</summary>
    /// <param name="intent">The requirement.</param>
    /// <param name="changed">The changed files.</param>
    /// <param name="files">The repository's files.</param>
    internal static IReadOnlyList<string> Plans(string intent, IEnumerable<string> changed, IReadOnlyList<string> files)
    {
        string[] plans = [.. files.Where(file => PlanFile().IsMatch(file))];
        HashSet<string> edited = [.. changed];
        string[] numbers = [.. DecisionNumber().Matches(intent).Select(match => match.Groups["n"].Value.PadLeft(4, '0'))];
        return
        [
            .. plans.Where(plan => edited.Contains(plan)
                || intent.Contains(plan, StringComparison.Ordinal)
                || (plan.Contains("/adr/", StringComparison.Ordinal) && numbers.Any(number => plan.Contains($"/{number}-", StringComparison.Ordinal))))
        ];
    }

    [GeneratedRegex(@"\n\s*\n|\n(?=#)|\n(?=\s*(?:[-*]|\d+[.)])\s)|\n(?=\|)", RegexOptions.CultureInvariant)]
    private static partial Regex Blocks();

    [GeneratedRegex(@"<!--.*?-->|^---\n.*?\n---\n|(?m:^ *\|[^\n]*\n(?= *\|[ :|-]+$))", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex WithoutHidden();

    [GeneratedRegex(@"^#+ *(?:test plan|how (?:this|it) was tested|documentation impact|checks|checklist|not verified|links|references)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AboutTheWork();

    [GeneratedRegex(@"^(?:[-*]|\d+[.)])\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Bullet();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    // The two characters keep "e.g." together.
    [GeneratedRegex(@"(?<=[\w)`""]{2}[.!?](?:\*\*)?) (?=\W{0,3}[A-Z])", RegexOptions.CultureInvariant)]
    private static partial Regex Sentences();

    [GeneratedRegex(@"^\[[ xX]\]|^🤖|^\*\*[^*]+\*\*$|^\|[\s|:-]+\|?$|^(?:Closes|Fixes|Refs?|Co-Authored-By)\b[ :#]", RegexOptions.CultureInvariant)]
    private static partial Regex Template();

    [GeneratedRegex(@"^docs/(?:archive/)?(?:plans|specs|todo|adr)/(?!.*README).+\.md$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanFile();

    [GeneratedRegex(@"\bADR[ -]?(?<n>\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex DecisionNumber();
}
