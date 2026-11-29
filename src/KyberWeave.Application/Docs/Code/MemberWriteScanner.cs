using System.Text.RegularExpressions;

namespace KyberWeave.Core.Docs.Code;

/// <summary>One line of source that assigns, compounds or increments a named member.</summary>
/// <param name="Line">The one-based line number.</param>
/// <param name="Source">The line with its indentation trimmed.</param>
public sealed record MemberWrite(int Line, string Source);

/// <summary>
/// Finds the source lines that write a member, by text: CodeGraph has no write index, so this is the
/// only evidence available for "where is this set".
/// </summary>
/// <remarks>
/// A match is a text match. A same-named member of another type, or a line that only mentions the
/// name, can match too; the caller states that limit in its answer. Comment lines are skipped so a
/// commented-out assignment is not reported as live.
/// </remarks>
public static class MemberWriteScanner
{
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    /// <summary>Scans <paramref name="text"/> for the lines that write <paramref name="member"/>.</summary>
    /// <param name="member">The member name, as written in source.</param>
    /// <param name="text">The file's whole text.</param>
    /// <returns>The writes, in source order.</returns>
    public static IReadOnlyList<MemberWrite> Scan(string member, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(member);
        ArgumentNullException.ThrowIfNull(text);

        string name = Regex.Escape(member);
        Regex assignment = new(
            $@"\b{name}\s*(=(?!=|>)|\+=|-=|\*=|/=|\?\?=|\+\+|--)",
            RegexOptions.CultureInvariant,
            MatchTimeout);
        Regex prefix = new($@"(\+\+|--){name}\b", RegexOptions.CultureInvariant, MatchTimeout);

        List<MemberWrite> writes = [];
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            string trimmed = lines[index].Trim();
            if (trimmed.Length == 0 || IsComment(trimmed)) continue;
            if (assignment.IsMatch(trimmed) || prefix.IsMatch(trimmed)) writes.Add(new MemberWrite(index + 1, trimmed));
        }

        return writes;
    }

    private static bool IsComment(string trimmed) =>
        trimmed.StartsWith("//", StringComparison.Ordinal)
        || trimmed.StartsWith('*')
        || trimmed.StartsWith('#');
}
