using System.Text.RegularExpressions;
using KyberWeave.Application.Review.Rules;
using KyberWeave.Domain.Review.Evidence;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Evidence;

/// <summary>Reads the methods of a file by its layout, for the languages without a parser here.</summary>
/// <remarks>The code index says where a method starts and ends. Inside it, a line belongs to the nearest line above that stands further out.</remarks>
internal static partial class PlainMethods
{
    /// <summary>The methods the index found.</summary>
    /// <param name="path">The repository-relative path.</param>
    /// <param name="text">The text of the file.</param>
    /// <param name="spans">Where they are.</param>
    internal static IReadOnlyList<MethodFacts> Read(string path, string text, IReadOnlyList<SourceSpan> spans)
    {
        string[] written = text.ReplaceLineEndings("\n").Split('\n');
        string[] code = IndexedOutline.CodeOnly(path, string.Join('\n', written)).Split('\n');
        return [.. spans.Where(span => span.First >= 1 && span.First <= span.Last && span.Last <= written.Length).Select(span => Of(span, written, code, path.EndsWith(".rs", StringComparison.OrdinalIgnoreCase)))];
    }

    private static MethodFacts Of(SourceSpan span, string[] written, string[] code, bool isRust)
    {
        int[] lines = [.. Enumerable.Range(span.First - 1, span.Last - span.First + 1)];
        return new MethodFacts(span.Name, span.First, span.Last)
        {
            Promise = CommentAbove(span.First - 1, written),
            WaysOut =
            [
                .. lines.Where(at => End().IsMatch(code[at])).Concat(isRust ? LastValue(lines, code) : [])
                    .Select(at => new WayOut(at + 1, MethodReader.OneLine(written[at]), ConditionsOf(at, span.First - 1, written, code)))
            ],
            Calls =
            [
                .. lines.Where(at => at >= span.First).SelectMany(at => Call().Matches(code[at]).Select(call => new SourceName(call.Groups["name"].Value, at + 1)))
            ],
            Caught = [.. lines.Where(at => Catch().IsMatch(code[at])).Select(at => new SourceName(MethodReader.OneLine(written[at]), at + 1))]
        };
    }

    /// <summary>The line where the last expression of a Rust function starts. Without a semicolon it is what the function returns.</summary>
    private static IEnumerable<int> LastValue(int[] lines, string[] code)
    {
        int[] inside = [.. lines.Skip(1).SkipLast(1).Where(at => !string.IsNullOrWhiteSpace(code[at]))];
        if (inside.Length == 0 || code[inside[^1]].TrimEnd().EndsWith(';'))
            return [];

        int depth = DepthOf(code[inside[^1]]);
        int start = inside.LastOrDefault(at => DepthOf(code[at]) <= depth && !Continued().IsMatch(code[at]), -1);
        return start < 0 || End().IsMatch(code[start]) ? [] : [start];
    }

    private static IReadOnlyList<string> ConditionsOf(int line, int first, string[] written, string[] code)
    {
        List<string> conditions = [];
        int depth = DepthOf(written[line]);
        for (int at = line - 1; at > first && depth > 0; at--)
        {
            if (string.IsNullOrWhiteSpace(code[at]) || DepthOf(written[at]) >= depth)
                continue;

            depth = DepthOf(written[at]);
            if (Branch().IsMatch(code[at]))
                conditions.Insert(0, MethodReader.OneLine(written[at].TrimEnd().TrimEnd('{')));
        }

        return conditions;
    }

    private static string? CommentAbove(int first, string[] written)
    {
        List<string> said = [];
        for (int at = first - 1; at >= 0 && CommentLine().Match(written[at]) is { Success: true } comment; at--)
            said.Insert(0, comment.Groups["said"].Value.Trim());

        string all = string.Join(' ', said.Where(line => line.Length > 0));
        return all.Length == 0 ? null : all;
    }

    private static int DepthOf(string line) => line.Length - line.TrimStart().Length;

    [GeneratedRegex(@"\b(?:return|throw|raise)\b|\b(?:panic|bail|unreachable|todo)!|\bfatalError\(|\?;", RegexOptions.CultureInvariant)]
    private static partial Regex End();

    [GeneratedRegex(@"^\s*[})\].]", RegexOptions.CultureInvariant)]
    private static partial Regex Continued();

    [GeneratedRegex(@"\b(?:if|else|for|while|loop|match|switch|case|default|catch|except|guard|when)\b|=>", RegexOptions.CultureInvariant)]
    private static partial Regex Branch();

    [GeneratedRegex(@"\bcatch\b|\bexcept\b", RegexOptions.CultureInvariant)]
    private static partial Regex Catch();

    [GeneratedRegex(@"(?<![\w$])(?!(?:if|for|while|switch|match|catch|return|function|guard|when|fn|func)\b)(?<name>(?:new\s+)?[A-Za-z_$][\w$]*)(?:<[^<>()]*>)?!?\(", RegexOptions.CultureInvariant)]
    private static partial Regex Call();

    [GeneratedRegex(@"^\s*(?:///?!?|/\*\*?|\*/?|#(?!\[))(?<said>.*?)(?:\*/)?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex CommentLine();
}
