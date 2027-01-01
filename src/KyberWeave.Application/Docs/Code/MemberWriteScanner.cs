using System.Text;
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
/// commented-out assignment is not reported as live. When a type is given, only a write whose
/// receiver or initialiser names that type is kept.
/// </remarks>
public static class MemberWriteScanner
{
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    /// <summary>Scans <paramref name="text"/> for the lines that write <paramref name="member"/>.</summary>
    /// <param name="member">The member name, as written in source.</param>
    /// <param name="text">The file's whole text.</param>
    /// <returns>The writes, in source order.</returns>
    public static IReadOnlyList<MemberWrite> Scan(string member, string text) => Scan(member, text, null);

    /// <summary>
    /// Scans <paramref name="text"/> for the lines that write <paramref name="member"/>, keeping only
    /// the writes that plausibly belong to <paramref name="type"/>.
    /// </summary>
    /// <param name="member">The member name, as written in source.</param>
    /// <param name="text">The file's whole text.</param>
    /// <param name="type">The owning type to narrow to, or null to keep every write.</param>
    /// <returns>The writes, in source order.</returns>
    /// <remarks>
    /// A write is kept when the identifier before <c>.<paramref name="member"/></c> names
    /// <paramref name="type"/> (equal ignoring case, or ending with it at a camel-case word
    /// boundary), when <c>this.<paramref name="member"/></c> sits in a file that declares a class
    /// of that name, or when it is an initialiser entry inside
    /// <c>new &lt;Type&gt;(…) { … }</c> or a <c>with { … }</c> whose receiver names the type. A
    /// receiver named differently is missed.
    /// </remarks>
    public static IReadOnlyList<MemberWrite> Scan(string member, string text, string? type)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(member);
        ArgumentNullException.ThrowIfNull(text);

        string name = Regex.Escape(member);
        Regex assignment = new(
            $@"\b{name}\s*(=(?!=|>)|\+=|-=|\*=|/=|\?\?=|\+\+|--)",
            RegexOptions.CultureInvariant,
            MatchTimeout);
        Regex prefix = new($@"(\+\+|--){name}\b", RegexOptions.CultureInvariant, MatchTimeout);

        string[] originalLines = text.ReplaceLineEndings("\n").Split('\n');
        string masked = MaskBlockComments(string.Join('\n', originalLines));
        string? simpleType = string.IsNullOrWhiteSpace(type) ? null : SimpleTypeName(type);
        HashSet<int> initializerLines = simpleType is null ? [] : InitializerEntryLines(member, masked, simpleType);
        HashSet<string> declaredClasses = simpleType is null ? [] : DeclaredClassNames(masked);

        List<MemberWrite> writes = [];
        string[] lines = masked.Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            string trimmed = lines[index].Trim();
            if (trimmed.Length == 0 || IsComment(trimmed)) continue;
            if (!assignment.IsMatch(trimmed) && !prefix.IsMatch(trimmed)) continue;
            if (simpleType is not null
                && !IsWriteForType(name, trimmed, simpleType, declaredClasses, initializerLines.Contains(index + 1)))
            {
                continue;
            }

            writes.Add(new MemberWrite(index + 1, originalLines[index].Trim()));
        }

        return writes;
    }

    /// <summary>
    /// Blanks out <c>/* … */</c> and <c>&lt;!-- … --&gt;</c> spans, across lines, keeping every
    /// newline so line numbers do not move. A commented-out assignment is then not a match, and a
    /// pointer line such as <c>*p = v;</c> is untouched because it is not a comment span.
    /// </summary>
    private static string MaskBlockComments(string text)
    {
        StringBuilder masked = new(text);
        int index = 0;
        while (index < text.Length)
        {
            string? closer;
            int opener;
            if (text.AsSpan(index).StartsWith("/*", StringComparison.Ordinal))
            {
                opener = 2;
                closer = "*/";
            }
            else if (text.AsSpan(index).StartsWith("<!--", StringComparison.Ordinal))
            {
                opener = 4;
                closer = "-->";
            }
            else
            {
                index++;
                continue;
            }

            int end = text.IndexOf(closer, index + opener, StringComparison.Ordinal);
            int stop = end < 0 ? text.Length : end + closer.Length;
            for (int cursor = index; cursor < stop; cursor++)
            {
                if (text[cursor] != '\n') masked[cursor] = ' ';
            }

            index = stop;
        }

        return masked.ToString();
    }

    private static bool IsWriteForType(
        string escapedMember,
        string line,
        string type,
        HashSet<string> declaredClasses,
        bool inEligibleInitializer)
    {
        Regex receiver = new(
            $@"(?<receiver>[A-Za-z_]\w*)\s*\.\s*{escapedMember}\b",
            RegexOptions.CultureInvariant,
            MatchTimeout);

        foreach (Match match in receiver.Matches(line))
        {
            if (!IsWriteOccurrence(line, match)) continue;

            string name = match.Groups["receiver"].Value;
            if (name.Equals("this", StringComparison.Ordinal))
            {
                if (declaredClasses.Contains(type)) return true;
                continue;
            }

            if (ReceiverNamesType(name, type)) return true;
        }

        return inEligibleInitializer;
    }

    /// <summary>
    /// Whether a receiver identifier names <paramref name="type"/>: equal to it ignoring case, or
    /// ending with it at a camel-case word boundary, so <c>job</c> and <c>existingJob</c> name
    /// <c>Job</c> while <c>superUserCache</c> does not name <c>User</c>.
    /// </summary>
    private static bool ReceiverNamesType(string name, string type)
    {
        if (name.Equals(type, StringComparison.OrdinalIgnoreCase)) return true;
        if (name.Length <= type.Length || !name.EndsWith(type, StringComparison.OrdinalIgnoreCase)) return false;

        char before = name[name.Length - type.Length - 1];
        char first = name[name.Length - type.Length];
        return !char.IsLetterOrDigit(before) || (char.IsLower(before) && char.IsUpper(first));
    }

    /// <summary>Whether the member occurrence at <paramref name="match"/> is the one an operator writes.</summary>
    private static bool IsWriteOccurrence(string line, Match match)
    {
        string after = line[(match.Index + match.Length)..].TrimStart();
        if (after.StartsWith("+=", StringComparison.Ordinal)
            || after.StartsWith("-=", StringComparison.Ordinal)
            || after.StartsWith("*=", StringComparison.Ordinal)
            || after.StartsWith("/=", StringComparison.Ordinal)
            || after.StartsWith("??=", StringComparison.Ordinal)
            || after.StartsWith("++", StringComparison.Ordinal)
            || after.StartsWith("--", StringComparison.Ordinal))
        {
            return true;
        }

        if (after.StartsWith('='))
            return !after.StartsWith("==", StringComparison.Ordinal) && !after.StartsWith("=>", StringComparison.Ordinal);

        string before = line[..match.Index].TrimEnd();
        return before.EndsWith("++", StringComparison.Ordinal) || before.EndsWith("--", StringComparison.Ordinal);
    }

    /// <summary>
    /// The line numbers of initialiser entries for <paramref name="member"/> inside a
    /// <c>new &lt;Type&gt;(…) { … }</c> or a <c>with { … }</c> whose receiver names the type.
    /// </summary>
    private static HashSet<int> InitializerEntryLines(string member, string text, string type)
    {
        string normalized = text.ReplaceLineEndings("\n");
        Regex starts = new(
            $@"\bnew\s+(?:(?:[A-Za-z_]\w*)\s*\.\s*)*(?<created>[A-Za-z_]\w*)\s*(?:\([^;{{}}]*\))?\s*\{{|(?<withReceiver>[A-Za-z_]\w*)\s+with\s*\{{",
            RegexOptions.CultureInvariant,
            MatchTimeout);

        HashSet<int> lines = [];
        foreach (Match start in starts.Matches(normalized))
        {
            bool eligible = start.Groups["withReceiver"].Success
                ? ReceiverNamesType(start.Groups["withReceiver"].Value, type)
                : string.Equals(start.Groups["created"].Value, type, StringComparison.OrdinalIgnoreCase);
            if (!eligible) continue;

            int open = start.Index + start.Length - 1;
            int close = MatchingBrace(normalized, open);
            Regex entry = new(
                $@"\b{Regex.Escape(member)}\s*=(?!=|>)",
                RegexOptions.CultureInvariant,
                MatchTimeout);
            foreach (Match candidate in entry.Matches(normalized[open..close]))
            {
                lines.Add(normalized.AsSpan(0, open + candidate.Index).Count('\n') + 1);
            }
        }

        return lines;
    }

    private static int MatchingBrace(string text, int open)
    {
        int depth = 0;
        for (int index = open; index < text.Length; index++)
        {
            if (text[index] == '{')
            {
                depth++;
            }
            else if (text[index] == '}')
            {
                depth--;
                if (depth == 0) return index + 1;
            }
        }

        return text.Length;
    }

    private static HashSet<string> DeclaredClassNames(string text)
    {
        Regex declarations = new(
            @"\b(?:class|struct|interface|record(?:\s+(?:class|struct))?)\s+(?<name>[A-Za-z_]\w*)",
            RegexOptions.CultureInvariant,
            MatchTimeout);
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in declarations.Matches(text))
            _ = names.Add(match.Groups["name"].Value);
        return names;
    }

    /// <summary>The last segment of a type name qualified with <c>.</c> or <c>::</c>.</summary>
    internal static string SimpleTypeName(string type)
    {
        string trimmed = type.Trim();
        int separator = Math.Max(trimmed.LastIndexOf("::", StringComparison.Ordinal), trimmed.LastIndexOf('.'));
        return separator < 0
            ? trimmed
            : trimmed[(separator + (trimmed[separator] == '.' ? 1 : 2))..].Trim();
    }

    private static bool IsComment(string trimmed) =>
        trimmed.StartsWith("//", StringComparison.Ordinal)
        || trimmed.StartsWith('#')
        || IsBlockCommentLine(trimmed);

    /// <summary>Whether a trimmed line is laid out as the inside of a block comment: <c>*</c>, then white space or nothing.</summary>
    internal static bool IsBlockCommentLine(string trimmed) =>
        trimmed.StartsWith('*') && (trimmed.Length == 1 || char.IsWhiteSpace(trimmed[1]));
}
