using System.Globalization;
using System.Text.RegularExpressions;
using KyberWeave.Core.Review;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Picks the parts of a project's review guidance that fit the changed files.</summary>
/// <remarks>
/// A guidance file with a table under "By technology" (name, file patterns in backticks, section numbers) is cut to the
/// sections of the technologies that changed, and the ones it names in the words "sections 1, 3 for every change". Any other
/// guidance is used whole.
/// </remarks>
internal static partial class ReviewGuidance
{
    // How to judge, what goes first, and what this project never wants flagged. They hold for every technology.
    private static readonly string[] AlwaysKept = ["ground rules", "what not to flag", "scope discipline", "severity overrides"];

    /// <summary>The parts that fit.</summary>
    /// <param name="text">The guidance, or null when the project has none.</param>
    /// <param name="changed">The changed files.</param>
    internal static string Select(string? text, IReadOnlyList<string> changed)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "None were found.";

        string[] parts = [.. Headings().Split(text.ReplaceLineEndings("\n")).Where(part => part.StartsWith('#'))];
        string table = parts.FirstOrDefault(part => IsTitled(part, "by technology")) ?? string.Empty;
        Match[] rows = [.. TechnologyRow().Matches(table).Cast<Match>()];
        if (rows.Length == 0)
            return text.Trim();

        HashSet<int> numbers = [.. NumbersIn(ForEveryChange().Match(text).Groups["sections"].Value)];
        HashSet<string> technologies = new(StringComparer.OrdinalIgnoreCase);
        foreach (Match row in rows.Where(row => InBackticks().Matches(row.Groups["files"].Value).Any(pattern => changed.Any(file => Fits(file, pattern.Groups[1].Value)))))
        {
            _ = technologies.Add(row.Groups["name"].Value);
            numbers.UnionWith(NumbersIn(row.Groups["sections"].Value));
        }

        List<string> kept = [];
        bool isQuestions = false;
        foreach (string part in parts)
        {
            string title = TitleOf(part);
            int level = part.TakeWhile(one => one == '#').Count();
            if (level <= 3)
                isQuestions = IsTitled(part, "questions by technology");
            bool isNumbered = SectionNumber().Match(title) is { Success: true } number && numbers.Contains(int.Parse(number.Groups[1].Value, CultureInfo.InvariantCulture));
            if (isNumbered || AlwaysKept.Contains(title, StringComparer.OrdinalIgnoreCase) || (level == 4 && isQuestions && technologies.Contains(title)))
                kept.Add(part.TrimEnd());
        }

        return string.Join("\n\n", kept);
    }

    private static IEnumerable<int> NumbersIn(string sections) =>
        Number().Matches(InBrackets().Replace(sections, string.Empty)).Select(number => int.Parse(number.Value, CultureInfo.InvariantCulture));

    private static bool Fits(string file, string pattern) => PathGlob.Compile(pattern.Contains('/', StringComparison.Ordinal) ? pattern : $"**/{pattern}").IsMatch(file);

    private static bool IsTitled(string part, string title) => string.Equals(TitleOf(part), title, StringComparison.OrdinalIgnoreCase);

    private static string TitleOf(string part) => part.Split('\n')[0].Trim('#', ' ');

    [GeneratedRegex(@"^(?=#{2,4} )", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Headings();

    [GeneratedRegex(@"^\| *(?<name>[\w-]+) *\|(?<files>[^|]+)\|(?<sections>[^|]+)\|", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex TechnologyRow();

    [GeneratedRegex(@"\bsections (?<sections>\d+(?:(?:, | and )\d+)*) for every change\b", RegexOptions.CultureInvariant)]
    private static partial Regex ForEveryChange();

    [GeneratedRegex(@"`([^`]+)`", RegexOptions.CultureInvariant)]
    private static partial Regex InBackticks();

    [GeneratedRegex(@"\(.*?\)", RegexOptions.CultureInvariant)]
    private static partial Regex InBrackets();

    [GeneratedRegex(@"\d+", RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    [GeneratedRegex(@"^(\d+)\.", RegexOptions.CultureInvariant)]
    private static partial Regex SectionNumber();
}
