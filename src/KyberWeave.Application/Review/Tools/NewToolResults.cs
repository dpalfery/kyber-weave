using System.Text.RegularExpressions;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Tools;

/// <summary>Tells the results a change brought in from the ones that were there before.</summary>
internal static partial class NewToolResults
{
    /// <summary>The results that the code before the change did not have.</summary>
    /// <param name="before">The results before the change.</param>
    /// <param name="after">The results after it.</param>
    /// <param name="change">The change.</param>
    /// <remarks>
    /// Lines move, so a result is known by its file, rule and message. When a file has more of the same than before, the
    /// ones on changed lines are the new ones.
    /// </remarks>
    internal static IReadOnlyList<ToolResult> Of(IReadOnlyList<ToolResult> before, IReadOnlyList<ToolResult> after, ReviewedChange change)
    {
        Dictionary<string, string> moved = change.Files.Where(file => file.OldPath is not null)
            .ToDictionary(file => file.OldPath!, file => file.Path, StringComparer.Ordinal);
        Dictionary<ToolResult, int> left = before
            .CountBy(result => Key(result with { Path = moved.GetValueOrDefault(result.Path, result.Path) }))
            .ToDictionary();
        HashSet<(string, int)> changed = [.. change.Files.SelectMany(file => file.AddedLines.Select(line => (file.Path, line)))];

        List<ToolResult> found = [];
        foreach (ToolResult result in after.OrderBy(result => changed.Contains((result.Path, result.Line))))
        {
            ToolResult key = Key(result);
            if (left.GetValueOrDefault(key) is > 0 and int known)
                left[key] = known - 1;
            else
                found.Add(result);
        }

        return [.. found.OrderBy(result => result.Path, StringComparer.Ordinal).ThenBy(result => result.Line)];
    }

    /// <summary>A message can hold a line number or a count, which another change in the file moves.</summary>
    private static ToolResult Key(ToolResult result) => result with { Line = 0, Message = Number().Replace(result.Message, "N") };

    [GeneratedRegex(@"\d+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Number();
}
