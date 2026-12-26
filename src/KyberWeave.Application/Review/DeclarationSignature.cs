using System.Text.RegularExpressions;

namespace KyberWeave.Application.Review;

/// <summary>Separates a declaration's signature from the lines that do its work.</summary>
/// <remarks>
/// A lexical scan, not a parser. When it cannot find where the parameter list closes it drops
/// the first line only, because dropping too much could merge two bodies that differ.
/// </remarks>
internal static partial class DeclarationSignature
{
    /// <summary>
    /// Returns <paramref name="lines"/> without the signature. A constructor initializer, an expression
    /// body or a block that shares a line with the end of the signature is kept; return types and generic
    /// constraints are not.
    /// </summary>
    /// <param name="lines">The declaration's trimmed lines, without blank or comment lines.</param>
    /// <param name="name">The declared symbol's bare name, which its parameter list follows.</param>
    internal static IReadOnlyList<string> Strip(IReadOnlyList<string> lines, string name)
    {
        if (lines.Count == 0) return [];

        string[] afterFirstLine = [.. lines.Skip(1)];
        (int first, int open) = ParameterList(lines, name);
        if (open < 0) return afterFirstLine;

        int depth = 0;
        for (int i = first; i < lines.Count && lines[i] != "{"; i++)
        {
            int close = Closing(lines[i], i == first ? open : 0, '(', ')', ref depth);
            if (close >= 0) return BodyAfter(lines, i, lines[i][(close + 1)..].Trim());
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
        if (!ConstructorInitializer().IsMatch(text)) return false;

        int depth = 0;
        int close = Closing(text, 0, '(', ')', ref depth);
        return close >= 0 && text[(close + 1)..].All(c => c is '{' or '}' or ' ');
    }

    [GeneratedRegex(@"^: ?(?:base|this) ?\(", RegexOptions.CultureInvariant)]
    private static partial Regex ConstructorInitializer();

    /// <summary>
    /// The body from <paramref name="rest"/>, the text after the parameter list on line
    /// <paramref name="index"/>. A constraint clause runs until the body starts, wherever it wraps.
    /// </summary>
    private static IReadOnlyList<string> BodyAfter(IReadOnlyList<string> lines, int index, string rest)
    {
        bool inConstraints = false;
        while (true)
        {
            int start = BodyStart(rest);
            if (start >= 0)
            {
                string kept = rest[start..].TrimEnd('{', ' ');
                return kept.Any(c => c is not ('{' or '}' or ' ' or '=' or '>'))
                    ? [kept, .. lines.Skip(index + 1)]
                    : [.. lines.Skip(index + 1)];
            }

            index++;
            inConstraints |= ConstraintClause().IsMatch(rest) || (index < lines.Count && ConstraintClause().IsMatch(lines[index]));
            if (index >= lines.Count || !inConstraints)
            {
                return [.. lines.Skip(index)];
            }

            rest = lines[index];
        }
    }

    [GeneratedRegex(@"^where(?:\s|$)", RegexOptions.CultureInvariant)]
    private static partial Regex ConstraintClause();

    private static int BodyStart(string text)
    {
        if (ConstructorInitializer().IsMatch(text)) return 0;

        int arrow = text.IndexOf("=>", StringComparison.Ordinal);
        int brace = text.IndexOf('{', StringComparison.Ordinal);
        return arrow < 0 || (brace >= 0 && brace < arrow) ? brace : arrow;
    }

    /// <summary>
    /// The line and column where the parameter list opens, or a negative column when it is not found
    /// before the body. Leading attributes and a return type on its own line come first.
    /// </summary>
    private static (int Line, int Column) ParameterList(IReadOnlyList<string> lines, string name)
    {
        (int line, int column) = AfterAttributes(lines);
        for (; line < lines.Count; line++, column = 0)
        {
            int open = ParameterListStart(lines[line], column, name);
            if (open >= 0) return (line, open);
            if (lines[line].EndsWith('{') || lines[line].Contains("=>", StringComparison.Ordinal)) break;
        }

        return (0, -1);
    }

    private static (int Line, int Column) AfterAttributes(IReadOnlyList<string> lines)
    {
        int line = 0;
        int column = 0;
        while (line < lines.Count && lines[line][column] == '[')
        {
            int depth = 0;
            int close = Closing(lines[line], column, '[', ']', ref depth);
            while (close < 0 && ++line < lines.Count)
                close = Closing(lines[line], 0, '[', ']', ref depth);
            if (close < 0) return (0, 0);

            column = SkipSpace(lines[line], close + 1);
            if (column < lines[line].Length) continue;

            line++;
            column = 0;
        }

        return (line, column);
    }

    private static int ParameterListStart(string line, int start, string name)
    {
        if (name.Length == 0) return -1;

        for (int at = line.IndexOf(name, start, StringComparison.Ordinal);
             at >= 0;
             at = line.IndexOf(name, at + 1, StringComparison.Ordinal))
        {
            if (at > 0 && IsIdentifierPart(line[at - 1])) continue;

            int next = SkipSpace(line, SkipTypeParameters(line, SkipSpace(line, at + name.Length)));
            if (next < line.Length && line[next] == '(') return next;
        }

        return -1;
    }

    private static int SkipSpace(string line, int index) =>
        index < line.Length && line[index] == ' ' ? index + 1 : index;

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
    /// Finds the bracket that brings <paramref name="depth"/> back to zero, or -1 when the line
    /// ends first. Brackets inside string and character literals do not count.
    /// </summary>
    private static int Closing(string line, int start, char opening, char closing, ref int depth)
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

            if (c == opening) depth++;
            else if (c == closing && --depth == 0) return i;
        }

        return -1;
    }

    private static bool IsCharacterLiteral(string line, int index) =>
        index > 0 && index + 1 < line.Length && line[index - 1] == '\'' && line[index + 1] == '\'';

    private static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_';
}
