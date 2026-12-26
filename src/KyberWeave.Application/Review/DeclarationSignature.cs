namespace KyberWeave.Application.Review;

/// <summary>Separates a declaration's signature from the lines that do its work.</summary>
/// <remarks>
/// A lexical scan, not a parser. When it cannot find where the parameter list closes it drops
/// the first line only, because dropping too much could merge two bodies that differ.
/// </remarks>
internal static class DeclarationSignature
{
    private static readonly string[] ConstructorInitializers = [": base(", ": this("];

    /// <summary>
    /// Returns <paramref name="lines"/> without the signature. Code that shares a line with the end
    /// of the signature, such as an expression body or a constructor initializer, is kept.
    /// </summary>
    /// <param name="lines">The declaration's trimmed lines, without blank or comment lines.</param>
    /// <param name="name">The declared symbol's bare name, which its parameter list follows.</param>
    internal static IReadOnlyList<string> Strip(IReadOnlyList<string> lines, string name)
    {
        if (lines.Count == 0) return [];

        string[] afterFirstLine = [.. lines.Skip(1)];
        int open = ParameterListStart(lines[0], name);
        if (open < 0) return afterFirstLine;

        int depth = 0;
        for (int i = 0; i < lines.Count && lines[i] != "{"; i++)
        {
            int close = ClosingParenthesis(lines[i], i == 0 ? open : 0, ref depth);
            if (close < 0) continue;

            string rest = lines[i][(close + 1)..].TrimEnd('{', ' ').TrimStart();
            bool keep = i == 0 ? StartsWithInitializer(rest) : rest.Length > 0;
            return keep ? [rest, .. lines.Skip(i + 1)] : [.. lines.Skip(i + 1)];
        }

        return afterFirstLine;
    }

    /// <summary>
    /// Whether a signature-free body is only a constructor initializer: every class in an inheritance
    /// chain has to repeat one, so there is no shared home it could move to.
    /// </summary>
    internal static bool IsForwardingOnly(IReadOnlyList<string> body)
    {
        string text = string.Join(' ', body);
        if (!StartsWithInitializer(text)) return false;

        int depth = 0;
        int close = ClosingParenthesis(text, 0, ref depth);
        return close >= 0 && text[(close + 1)..].All(c => c is '{' or '}' or ' ');
    }

    private static bool StartsWithInitializer(string text) =>
        ConstructorInitializers.Any(prefix => text.StartsWith(prefix, StringComparison.Ordinal));

    private static int ParameterListStart(string line, string name)
    {
        if (name.Length == 0) return -1;

        for (int at = line.IndexOf(name, StringComparison.Ordinal);
             at >= 0;
             at = line.IndexOf(name, at + 1, StringComparison.Ordinal))
        {
            if (at > 0 && IsIdentifierPart(line[at - 1])) continue;

            int next = SkipTypeParameters(line, at + name.Length);
            if (next < line.Length && line[next] == '(') return next;
        }

        return -1;
    }

    private static int SkipTypeParameters(string line, int index)
    {
        if (index >= line.Length || line[index] != '<') return index;

        int depth = 0;
        for (; index < line.Length; index++)
        {
            if (line[index] == '<') depth++;
            else if (line[index] == '>' && --depth == 0) return index + 1;
        }

        return index;
    }

    /// <summary>
    /// Finds the parenthesis that brings <paramref name="depth"/> back to zero, or -1 when the line
    /// ends first. Parentheses inside string and character literals do not count.
    /// </summary>
    private static int ClosingParenthesis(string line, int start, ref int depth)
    {
        bool inString = false;
        for (int i = start; i < line.Length; i++)
        {
            char c = line[i];
            if (inString && c == '\\')
            {
                i++;
                continue;
            }

            if (c == '"') inString = !inString;
            if (inString || IsCharacterLiteral(line, i)) continue;

            if (c == '(') depth++;
            else if (c == ')' && --depth == 0) return i;
        }

        return -1;
    }

    private static bool IsCharacterLiteral(string line, int index) =>
        index > 0 && index + 1 < line.Length && line[index - 1] == '\'' && line[index + 1] == '\'';

    private static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_';
}
