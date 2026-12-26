using System.Text.RegularExpressions;

namespace KyberWeave.Application.Review;

/// <summary>Separates a C# declaration's signature from the lines that do its work.</summary>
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
        IReadOnlyList<string> code = CSharpCodeText.Mask(lines);
        (int first, int open) = ParameterList(code, name);
        if (open < 0) return afterFirstLine;

        int depth = 0;
        for (int i = first; i < code.Count && code[i].Trim() != "{"; i++)
        {
            int close = Closing(code[i], i == first ? open : 0, '(', ')', ref depth);
            if (close >= 0) return BodyAfter(lines, code, i, close + 1);
        }

        return afterFirstLine;
    }

    /// <summary>
    /// Whether a signature-free body is only a constructor initializer that passes its arguments on
    /// unchanged: every class in an inheritance chain has to repeat one, so there is no shared home it
    /// could move to. An argument that calls, creates or combines something is work worth comparing.
    /// </summary>
    internal static bool IsForwardingOnly(IReadOnlyList<string> body)
    {
        string code = string.Join(' ', CSharpCodeText.Mask(body));
        if (!ConstructorInitializer().IsMatch(code)) return false;

        int depth = 0;
        int close = Closing(code, 0, '(', ')', ref depth);
        if (close < 0 || !code[(close + 1)..].All(c => c is '{' or '}' or ' ')) return false;

        string arguments = code[(code.IndexOf('(', StringComparison.Ordinal) + 1)..close];
        return string.IsNullOrWhiteSpace(arguments) || arguments.Split(',').All(a => PassedOnArgument().IsMatch(a.Trim()));
    }

    /// <summary>A name, member or literal, with an optional argument name and passing mode.</summary>
    [GeneratedRegex(@"^(?:@?\w+ ?: ?)?(?:(?:ref|out|in) )?-?@?\w+(?:\.\w+)*!?$", RegexOptions.CultureInvariant)]
    private static partial Regex PassedOnArgument();

    [GeneratedRegex(@"^: ?(?:base|this) ?\(", RegexOptions.CultureInvariant)]
    private static partial Regex ConstructorInitializer();

    /// <summary>
    /// The body after the parameter list, which ends before <paramref name="column"/> on line
    /// <paramref name="index"/>. A constraint clause runs until the body starts, wherever it wraps.
    /// </summary>
    private static IReadOnlyList<string> BodyAfter(
        IReadOnlyList<string> lines,
        IReadOnlyList<string> code,
        int index,
        int column)
    {
        bool inConstraints = false;
        for (; index < code.Count; index++, column = 0)
        {
            int start = BodyStart(code[index], column);
            if (start >= 0)
            {
                bool hasCode = code[index][start..].Any(c => c is not ('{' or '}' or ' ' or '=' or '>'));
                return hasCode
                    ? [lines[index][start..].TrimEnd('{', ' '), .. lines.Skip(index + 1)]
                    : [.. lines.Skip(index + 1)];
            }

            inConstraints |= ConstraintClause().IsMatch(code[index][column..].Trim())
                || (index + 1 < code.Count && ConstraintClause().IsMatch(code[index + 1]));
            if (!inConstraints) return [.. lines.Skip(index + 1)];
        }

        return [];
    }

    [GeneratedRegex(@"^where(?:\s|$)", RegexOptions.CultureInvariant)]
    private static partial Regex ConstraintClause();

    private static int BodyStart(string code, int column)
    {
        column = SkipSpace(code, column);
        if (ConstructorInitializer().IsMatch(code[column..])) return column;

        int arrow = code.IndexOf("=>", column, StringComparison.Ordinal);
        int brace = code.IndexOf('{', column);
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
            if (lines[line].TrimEnd().EndsWith('{') || lines[line].Contains("=>", StringComparison.Ordinal)) break;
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
    /// Finds the bracket that brings <paramref name="depth"/> back to zero, or -1 when the line ends first.
    /// </summary>
    private static int Closing(string code, int start, char opening, char closing, ref int depth)
    {
        for (int i = start; i < code.Length; i++)
        {
            if (code[i] == opening) depth++;
            else if (code[i] == closing && --depth == 0) return i;
        }

        return -1;
    }

    private static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_';
}
