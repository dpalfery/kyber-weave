namespace KyberWeave.Application.Review;

/// <summary>Hides the parts of C# source whose brackets and keywords are not code.</summary>
internal static class CSharpCodeText
{
    /// <summary>
    /// Returns <paramref name="lines"/> with every string and character literal overwritten by underscores
    /// and every comment by spaces. Each line keeps its length, so a column found here is the same column
    /// in the original.
    /// </summary>
    /// <param name="lines">Consecutive source lines that do not start inside a literal or comment.</param>
    internal static IReadOnlyList<string> Mask(IReadOnlyList<string> lines)
    {
        string text = string.Join('\n', lines);
        char[] masked = text.ToCharArray();

        for (int i = 0; i < text.Length;)
        {
            int end = TokenEnd(text, i);
            char fill = text[i] == '/' ? ' ' : '_';
            for (int at = i; at < end; at++)
            {
                if (masked[at] != '\n') masked[at] = fill;
            }

            i = Math.Max(end, i + 1);
        }

        return new string(masked).Split('\n');
    }

    /// <summary>The end of the literal or comment that starts at <paramref name="start"/>, or <paramref name="start"/> when none does.</summary>
    private static int TokenEnd(string text, int start)
    {
        ReadOnlySpan<char> rest = text.AsSpan(start);
        if (rest.StartsWith("//")) return LineEnd(text, start);
        if (rest.StartsWith("/*")) return After(text, "*/", start + 2);
        if (rest.StartsWith("@\"") || rest.StartsWith("@$\"") || rest.StartsWith("$@\""))
            return VerbatimEnd(text, text.IndexOf('"', start) + 1);
        if (rest.StartsWith("\"\"\""))
        {
            int quotes = rest.IndexOfAnyExcept('"');
            return quotes < 0 ? text.Length : After(text, new string('"', quotes), start + quotes);
        }

        if (rest[0] == '"') return EscapedEnd(text, start);
        return IsCharacterLiteral(rest) ? EscapedEnd(text, start) : start;
    }

    private static bool IsCharacterLiteral(ReadOnlySpan<char> rest) =>
        rest.Length > 2 && rest[0] == '\'' && (rest[1] == '\\' || rest[2] == '\'');

    /// <summary>The end of a one-line literal whose quote is at <paramref name="start"/>; a backslash escapes the next character.</summary>
    private static int EscapedEnd(string text, int start)
    {
        int line = LineEnd(text, start);
        for (int i = start + 1; i < line; i++)
        {
            if (text[i] == '\\') i++;
            else if (text[i] == text[start]) return i + 1;
        }

        return line;
    }

    /// <summary>The end of a verbatim string whose content starts at <paramref name="index"/>; a doubled quote is content.</summary>
    private static int VerbatimEnd(string text, int index)
    {
        for (; index < text.Length; index++)
        {
            if (text[index] != '"') continue;
            if (index + 1 >= text.Length || text[index + 1] != '"') return index + 1;
            index++;
        }

        return text.Length;
    }

    private static int LineEnd(string text, int start) => IndexOrEnd(text, "\n", start);

    private static int After(string text, string closing, int start) =>
        Math.Min(text.Length, IndexOrEnd(text, closing, start) + closing.Length);

    private static int IndexOrEnd(string text, string value, int start)
    {
        int at = text.IndexOf(value, start, StringComparison.Ordinal);
        return at < 0 ? text.Length : at;
    }
}
