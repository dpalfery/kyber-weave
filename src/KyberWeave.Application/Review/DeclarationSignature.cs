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
    /// <param name="lines">The declaration's trimmed lines, without lines that hold no code.</param>
    /// <param name="name">The declared symbol's bare name, which its parameter list follows.</param>
    internal static IReadOnlyList<CSharpLine> Strip(IReadOnlyList<CSharpLine> lines, string name)
    {
        if (lines.Count == 0) return [];

        CSharpLine[] afterFirstLine = [.. lines.Skip(1)];
        (int first, int open) = ParameterList(lines, name);
        if (open < 0) return afterFirstLine;

        int depth = 0;
        for (int i = first; i < lines.Count && lines[i].Code.Trim() != "{"; i++)
        {
            int close = Closing(lines[i].Code, i == first ? open : 0, '(', ')', ref depth);
            if (close >= 0) return BodyAfter(lines, i, close + 1);
        }

        return afterFirstLine;
    }

    /// <summary>
    /// Whether a signature-free body is only a constructor initializer that passes its arguments on
    /// unchanged: every class in an inheritance chain has to repeat one, so there is no shared home it
    /// could move to. An argument that calls, creates or combines something is work worth comparing.
    /// </summary>
    internal static bool IsForwardingOnly(IReadOnlyList<CSharpLine> body)
    {
        string code = string.Join(' ', body.Select(line => line.Code));
        if (!ConstructorInitializer().IsMatch(code)) return false;

        int depth = 0;
        int close = Closing(code, 0, '(', ')', ref depth);
        if (close < 0 || !code[(close + 1)..].All(c => c is '{' or '}' or ' ')) return false;

        string arguments = code[(code.IndexOf('(', StringComparison.Ordinal) + 1)..close];
        return string.IsNullOrWhiteSpace(arguments) || arguments.Split(',').All(a => PassedOnArgument().IsMatch(a.Trim()));
    }

    /// <summary>
    /// A name, member or literal, with an optional argument name and passing mode. Only a number may carry
    /// a sign, because negating a name computes something.
    /// </summary>
    [GeneratedRegex(
        @"^(?:@?\w+ *: *)?(?:(?:ref|out|in) +)?(?:@?\w+!?(?:(?:\.|::)@?\w+!?)*"
        + @"|[+-]? *(?:0[xXbB]\w+|(?=\.?\d)[\d_]*\.?[\d_]*(?:[eE][+-]?\d+)?[a-zA-Z]{0,2}))$",
        RegexOptions.CultureInvariant)]
    private static partial Regex PassedOnArgument();

    [GeneratedRegex(@"^: *(?:base|this) *\(", RegexOptions.CultureInvariant)]
    private static partial Regex ConstructorInitializer();

    /// <summary>What is left of a constructor initializer on a line that wraps before its arguments.</summary>
    [GeneratedRegex(@"^: *(?:base|this)? *$", RegexOptions.CultureInvariant)]
    private static partial Regex WrappedConstructorInitializer();

    /// <summary>
    /// The body after the parameter list, which ends before <paramref name="column"/> on line
    /// <paramref name="index"/>. A constraint clause runs until the body starts, wherever it wraps.
    /// </summary>
    private static IReadOnlyList<CSharpLine> BodyAfter(IReadOnlyList<CSharpLine> lines, int index, int column)
    {
        bool inConstraints = false;
        for (; index < lines.Count; index++, column = 0)
        {
            CSharpLine rest = lines[index].From(column);
            int start = BodyStart(rest.Code);
            if (start >= 0)
            {
                CSharpLine body = rest.From(start);
                bool hasCode = body.Code.Any(c => c is not ('{' or '}' or ' ' or '=' or '>'));
                return hasCode
                    ? [body.WithoutOpeningBrace(), .. lines.Skip(index + 1)]
                    : [.. lines.Skip(index + 1)];
            }

            inConstraints |= ConstraintClause().IsMatch(rest.Code.Trim())
                || (index + 1 < lines.Count && ConstraintClause().IsMatch(lines[index + 1].Code.Trim()));
            if (!inConstraints) return [.. lines.Skip(index + 1)];
        }

        return [];
    }

    [GeneratedRegex(@"^where(?:\s|$)", RegexOptions.CultureInvariant)]
    private static partial Regex ConstraintClause();

    private static int BodyStart(string code)
    {
        int column = SkipSpace(code, 0);
        string rest = code[column..];
        if (ConstructorInitializer().IsMatch(rest) || WrappedConstructorInitializer().IsMatch(rest)) return column;

        int arrow = code.IndexOf("=>", StringComparison.Ordinal);
        int brace = code.IndexOf('{', StringComparison.Ordinal);
        return arrow < 0 || (brace >= 0 && brace < arrow) ? brace : arrow;
    }

    /// <summary>
    /// The line and column where the parameter list opens, or a negative column when it is not found
    /// before the body. Leading attributes and a return type on its own line come first.
    /// </summary>
    private static (int Line, int Column) ParameterList(IReadOnlyList<CSharpLine> lines, string name)
    {
        (int line, int column) = AfterAttributes(lines);
        for (; line < lines.Count; line++, column = 0)
        {
            string code = lines[line].Code;
            int open = ParameterListStart(code, column, name);
            int body = BodyStart(code[column..]);
            if (open >= 0 && (body < 0 || open < column + body))
            {
                if (open < code.Length) return (line, open);
                if (line + 1 < lines.Count && lines[line + 1].Code.TrimStart().StartsWith('('))
                    return (line + 1, SkipSpace(lines[line + 1].Code, 0));
            }

            if (body >= 0) break;
        }

        return (0, -1);
    }

    private static (int Line, int Column) AfterAttributes(IReadOnlyList<CSharpLine> lines)
    {
        int line = 0;
        int column = SkipSpace(lines[0].Code, 0);
        while (line < lines.Count && lines[line].Code[column] == '[')
        {
            int depth = 0;
            int close = Closing(lines[line].Code, column, '[', ']', ref depth);
            while (close < 0 && ++line < lines.Count)
                close = Closing(lines[line].Code, 0, '[', ']', ref depth);
            if (close < 0) return (0, 0);

            column = SkipSpace(lines[line].Code, close + 1);
            if (column < lines[line].Code.Length) continue;

            line++;
            column = line < lines.Count ? SkipSpace(lines[line].Code, 0) : 0;
        }

        return (line, column);
    }

    /// <summary>
    /// The column where the parameter list opens after <paramref name="name"/>, the line's length when the
    /// name ends the line and the list can only open on the next one, or -1.
    /// </summary>
    private static int ParameterListStart(string line, int start, string name)
    {
        if (name.Length == 0) return -1;

        for (int at = line.IndexOf(name, start, StringComparison.Ordinal);
             at >= 0;
             at = line.IndexOf(name, at + 1, StringComparison.Ordinal))
        {
            if (at > 0 && IsIdentifierPart(line[at - 1])) continue;

            int next = SkipSpace(line, SkipTypeParameters(line, SkipSpace(line, at + name.Length)));
            if (next == line.Length || line[next] == '(') return next;
        }

        return -1;
    }

    private static int SkipSpace(string line, int index)
    {
        while (index < line.Length && line[index] == ' ') index++;
        return index;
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
