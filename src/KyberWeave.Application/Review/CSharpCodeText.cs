namespace KyberWeave.Application.Review;

/// <summary>One source line beside a same-length copy that shows only its code.</summary>
/// <param name="Text">The line as written.</param>
/// <param name="Code">The line with literals and comments overwritten; a column means the same in both.</param>
/// <param name="StartsInLiteral">Whether the line continues a literal, where even a blank line is content.</param>
internal readonly record struct CSharpLine(string Text, string Code, bool StartsInLiteral)
{
    /// <summary>Whether the line is more than blank space, a comment or a preprocessor directive.</summary>
    internal bool HasContent => StartsInLiteral || (!string.IsNullOrWhiteSpace(Code) && !Code.StartsWith('#'));

    /// <summary>The rest of the line from <paramref name="column"/>.</summary>
    internal CSharpLine From(int column) => this with { Text = Text[column..], Code = Code[column..] };

    /// <summary>The line without a block-opening brace at its end. A brace inside a literal is content and stays.</summary>
    internal CSharpLine WithoutOpeningBrace()
    {
        if (!Code.AsSpan().TrimEnd(' ').EndsWith("{")) return this;

        int length = Code.AsSpan().TrimEnd("{ ").Length;
        return this with { Text = Text[..length], Code = Code[..length] };
    }
}

/// <summary>Hides the parts of C# source whose brackets and keywords are not code.</summary>
internal static class CSharpCodeText
{
    /// <summary>
    /// Pairs each line with a copy whose comments are spaces and whose literals are underscores, or dollar
    /// signs for an interpolated string, which can compute something.
    /// </summary>
    /// <param name="lines">Consecutive source lines that do not start inside a literal or comment.</param>
    internal static IReadOnlyList<CSharpLine> Read(IReadOnlyList<string> lines)
    {
        string text = string.Join('\n', lines);
        char[] masked = text.ToCharArray();
        bool[] startsInLiteral = new bool[lines.Count];
        HashSet<int> holeBreaks = [];
        int line = 0;

        for (int i = 0; i < text.Length;)
        {
            int end = TokenEnd(text, i, holeBreaks);
            char fill = text[i] == '/' ? ' ' : IsInterpolated(text, i) ? '$' : '_';
            int next = Math.Max(end, i + 1);
            for (int at = i; at < next; at++)
            {
                if (text[at] == '\n') startsInLiteral[++line] = end > i && fill != ' ' && !holeBreaks.Contains(at);
                else if (at < end) masked[at] = fill;
            }

            i = next;
        }

        string[] code = new string(masked).Split('\n');
        return [.. lines.Select((written, index) => new CSharpLine(written, code[index], startsInLiteral[index]))];
    }

    private static bool IsInterpolated(string text, int start) =>
        text[start] == '$' || text.AsSpan(start).StartsWith("@$");

    /// <summary>The end of the literal or comment that starts at <paramref name="start"/>, or <paramref name="start"/> when none does.</summary>
    /// <param name="text">The source.</param>
    /// <param name="start">Where to look.</param>
    /// <param name="holeBreaks">Collects the line breaks inside interpolation holes, which are code rather than text.</param>
    private static int TokenEnd(string text, int start, HashSet<int> holeBreaks)
    {
        ReadOnlySpan<char> rest = text.AsSpan(start);
        if (rest.StartsWith("//")) return IndexOrEnd(text, "\n", start);
        if (rest.StartsWith("/*")) return Math.Min(text.Length, IndexOrEnd(text, "*/", start + 2) + 2);
        if (rest[0] == '\'') return CharacterEnd(text, start);
        return rest[0] is '"' or '$' or '@' ? StringEnd(text, start, holeBreaks) : start;
    }

    /// <summary>The end of a character literal, or <paramref name="start"/> for an apostrophe that opens none.</summary>
    private static int CharacterEnd(string text, int start)
    {
        if (start + 2 >= text.Length) return start;
        if (text[start + 1] != '\\') return text[start + 2] == '\'' ? start + 3 : start;

        int close = text.IndexOf('\'', start + 3 <= text.Length ? start + 3 : start + 2);
        return close < 0 ? start : close + 1;
    }

    private static int StringEnd(string text, int start, HashSet<int> holeBreaks)
    {
        int quote = start;
        while (quote < text.Length && text[quote] is '$' or '@') quote++;
        int quotes = RunLength(text, quote, '"');
        if (quotes == 0) return start;

        ReadOnlySpan<char> prefix = text.AsSpan(start, quote - start);
        int dollars = prefix.Count('$');
        bool verbatim = prefix.Contains('@');
        return quotes >= 3 && !verbatim
            ? RawStringEnd(text, quote + quotes, quotes, dollars, holeBreaks)
            : QuotedStringEnd(text, quote + 1, verbatim, dollars > 0, holeBreaks);
    }

    /// <summary>The end of a one-quote string whose content starts at <paramref name="index"/>.</summary>
    private static int QuotedStringEnd(
        string text, int index, bool verbatim, bool interpolated, HashSet<int> holeBreaks)
    {
        while (index < text.Length)
        {
            char c = text[index];
            bool doubled = index + 1 < text.Length && text[index + 1] == c;
            if (c == '\n' && !verbatim) return index;
            if (c == '"' && !(verbatim && doubled)) return index + 1;

            if (c == '{' && interpolated && !doubled) index = HoleEnd(text, index + 1, holeBreaks);
            else index += c == '"' || (c == '\\' && !verbatim) || (c == '{' && interpolated) ? 2 : 1;
        }

        return text.Length;
    }

    /// <summary>
    /// The end of a raw string whose content starts at <paramref name="index"/>: as many quotes as opened it.
    /// An interpolated one opens a hole with as many braces as it has dollar signs.
    /// </summary>
    private static int RawStringEnd(string text, int index, int quotes, int dollars, HashSet<int> holeBreaks)
    {
        while (index < text.Length)
        {
            int run = RunLength(text, index, text[index]);
            if (text[index] == '"' && run >= quotes) return index + run;

            index += run;
            if (dollars > 0 && text[index - 1] == '{' && run >= dollars)
                index = Math.Min(text.Length, HoleEnd(text, index, holeBreaks) + dollars - 1);
        }

        return text.Length;
    }

    /// <summary>The position after the brace that closes an interpolation hole whose code starts at <paramref name="index"/>.</summary>
    private static int HoleEnd(string text, int index, HashSet<int> holeBreaks)
    {
        int depth = 0;
        while (index < text.Length)
        {
            int end = TokenEnd(text, index, holeBreaks);
            if (end > index)
            {
                if (text[index] == '/')
                    holeBreaks.UnionWith(Enumerable.Range(index, end - index).Where(at => text[at] == '\n'));
                index = end;
                continue;
            }

            char c = text[index];
            if (c == '\n') holeBreaks.Add(index);
            if (depth == 0 && c == '}') return index + 1;
            if (depth == 0 && c == ':')
            {
                // One colon starts a format, which is text up to the closing brace; two are an alias qualifier.
                if (RunLength(text, index, ':') == 1) return Math.Min(text.Length, IndexOrEnd(text, "}", index) + 1);
                index++;
            }
            else if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') depth--;

            index++;
        }

        return text.Length;
    }

    private static int RunLength(string text, int start, char value)
    {
        int end = start;
        while (end < text.Length && text[end] == value) end++;
        return end - start;
    }

    private static int IndexOrEnd(string text, string value, int start)
    {
        int at = start < text.Length ? text.IndexOf(value, start, StringComparison.Ordinal) : -1;
        return at < 0 ? text.Length : at;
    }
}
