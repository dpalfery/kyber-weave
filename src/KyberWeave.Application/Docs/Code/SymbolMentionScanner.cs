using System.Globalization;
using System.Text.RegularExpressions;

namespace KyberWeave.Core.Docs.Code;

/// <summary>One line of source, by file and one-based line number.</summary>
/// <param name="FilePath">The repository-relative path, as git prints it.</param>
/// <param name="Line">The one-based line number.</param>
public readonly record struct SourceLocation(string FilePath, int Line);

/// <summary>One line of source that names a symbol.</summary>
/// <param name="Location">Where the line is.</param>
/// <param name="Source">The line with its surrounding white space trimmed.</param>
public sealed record SymbolMention(SourceLocation Location, string Source);

/// <summary>
/// Finds the source lines that name a symbol and that the code index did not link to it.
/// </summary>
/// <remarks>
/// CodeGraph does not link a C# type named only as a type argument, in most <c>typeof</c> expressions
/// or as the receiver of a static call, so a registered and used type can come back with no caller.
/// A text match finds those lines. It can also match another symbol with the same name, which the
/// caller states in its answer.
/// </remarks>
public static class SymbolMentionScanner
{
    private static readonly string[][] LanguageFamilies =
    [
        [".cs", ".razor", ".cshtml", ".xaml", ".axaml"],
        [".ts", ".tsx", ".mts", ".cts", ".js", ".jsx", ".mjs", ".cjs", ".vue", ".svelte"],
    ];

    private static readonly (string Open, string Close)[] BlockComments =
        [("/*", "*/"), ("<!--", "-->"), ("@*", "*@")];

    // Two words in a row are prose, except after an operator keyword: "* Writer does this", not "* Factor + 1".
    private static readonly Regex Prose = new(
        @"(?<!\bnew)(?<!\bawait)(?<=[\w,.:;])\s+\w",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    // The index can put a definition's start on the first of several attribute lines. A longer gap means
    // the file changed after it was indexed, and a use further down must not be taken for the declaration.
    private const int MaxLinesToDeclaration = 30;

    /// <summary>Whether <paramref name="name"/> is one identifier, which a whole-word search can find.</summary>
    /// <param name="name">The name to check.</param>
    /// <returns>True when every character is a letter, a digit, <c>_</c> or <c>$</c>, and the first is not a digit.</returns>
    public static bool IsIdentifier(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Length > 0
            && !char.IsDigit(name[0])
            && name.All(character => char.IsLetterOrDigit(character) || character is '_' or '$');
    }

    /// <summary>The file globs that can use a symbol defined in <paramref name="definitionPaths"/>.</summary>
    /// <param name="definitionPaths">The files that define the symbol.</param>
    /// <returns>
    /// The globs of each definition's own language, in either letter case and without repeats; empty when no
    /// path has an extension.
    /// </returns>
    public static IReadOnlyList<string> Globs(IEnumerable<string> definitionPaths)
    {
        ArgumentNullException.ThrowIfNull(definitionPaths);
        return
        [
            .. definitionPaths
                .Select(Path.GetExtension)
                .OfType<string>()
                .Where(extension => extension.Length > 0)
                .SelectMany(extension =>
                    LanguageFamilies.FirstOrDefault(family => family.Contains(extension, StringComparer.OrdinalIgnoreCase))
                    ?? [extension])
                .Select(extension => ":(icase)*" + extension)
                .Distinct(StringComparer.OrdinalIgnoreCase)
        ];
    }

    /// <summary>Reads the output of <c>git grep -n -z</c>.</summary>
    /// <param name="output">The path, line number and text of each match, one match per line.</param>
    /// <returns>The matches, in the order git printed them.</returns>
    /// <exception cref="FormatException">A line is not in that shape.</exception>
    public static IReadOnlyList<SymbolMention> Parse(string output)
    {
        ArgumentNullException.ThrowIfNull(output);
        List<SymbolMention> mentions = [];
        foreach (string match in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = match.Split('\0', 3);
            if (parts.Length != 3
                || parts[0].Length == 0
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int line)
                || line < 1)
            {
                throw new FormatException("git grep returned a line that is not a path, a line number and text");
            }

            mentions.Add(new SymbolMention(new SourceLocation(parts[0], line), parts[2].Trim()));
        }

        return mentions;
    }

    /// <summary>Keeps the mentions that are code, are not a definition and are not already linked.</summary>
    /// <param name="name">The symbol's name, as written in source.</param>
    /// <param name="mentions">Every line that names the symbol.</param>
    /// <param name="linked">The lines the index links to the symbol.</param>
    /// <param name="definitions">Where the index says each definition starts, which can be an attribute above the name.</param>
    /// <returns>The mentions left, ordered by file and line.</returns>
    public static IReadOnlyList<SymbolMention> Unlinked(
        string name,
        IEnumerable<SymbolMention> mentions,
        IReadOnlySet<SourceLocation> linked,
        IEnumerable<SourceLocation> definitions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(mentions);
        ArgumentNullException.ThrowIfNull(linked);
        ArgumentNullException.ThrowIfNull(definitions);

        SymbolMention[] code =
        [
            .. mentions
                .Where(mention => !IsComment(mention))
                .OrderBy(mention => mention.Location.FilePath, StringComparer.Ordinal)
                .ThenBy(mention => mention.Location.Line)
        ];
        HashSet<SourceLocation> defining =
        [
            .. definitions
                .Select(definition => code.FirstOrDefault(mention =>
                    mention.Location.FilePath.Equals(definition.FilePath, StringComparison.Ordinal)
                    && mention.Location.Line >= definition.Line
                    && mention.Location.Line - definition.Line <= MaxLinesToDeclaration
                    && !IsAttributeLine(mention.Source, name)))
                .OfType<SymbolMention>()
                .Select(mention => mention.Location)
        ];

        return [.. code.Where(mention => !linked.Contains(mention.Location) && !defining.Contains(mention.Location))];
    }

    /// <summary>
    /// Whether the line is part of an attribute or a decorator and names the symbol only inside its brackets, so
    /// the declaration is on a later line.
    /// </summary>
    private static bool IsAttributeLine(string source, string name)
    {
        bool closesAnEarlierLine = source.Count(character => character == ']') > source.Count(character => character == '[');
        if (!source.StartsWith('[') && !source.StartsWith('@') && !closesAnEarlierLine) return false;

        // Brackets opened on an earlier line count as open from the start of this one.
        int depth = Math.Max(
            0,
            source.Count(character => character is ']' or ')') - source.Count(character => character is '[' or '('));
        for (int index = 0; index < source.Length; index++)
        {
            char character = source[index];
            if (character is '[' or '(')
            {
                depth++;
            }
            else if (character is ']' or ')')
            {
                depth = Math.Max(0, depth - 1);
            }
            else if (depth == 0)
            {
                if (string.CompareOrdinal(source, index, "//", 0, 2) == 0) return true;
                if (IsWordAt(source, index, name)) return false;
            }
        }

        return true;
    }

    private static bool IsWordAt(string source, int index, string word)
    {
        int end = index + word.Length;
        return string.CompareOrdinal(source, index, word, 0, word.Length) == 0
            && (index == 0 || !IsWordCharacter(source[index - 1]))
            && (end >= source.Length || !IsWordCharacter(source[end]));
    }

    private static bool IsWordCharacter(char character) => char.IsLetterOrDigit(character) || character == '_';

    /// <summary>
    /// Whether the line holds only a comment. Only the line is known, so text inside a longer comment that
    /// carries no marker, or a short line after an asterisk, is kept: one line too many is safer than a hidden use.
    /// </summary>
    private static bool IsComment(SymbolMention mention)
    {
        string source = mention.Source;
        while (true)
        {
            // JSX writes a comment as an expression: {/* text */}, with or without white space inside the braces.
            string inner = source.StartsWith('{') ? source[1..].TrimStart() : source;
            (string open, string close) = Array.Find(BlockComments, block => inner.StartsWith(block.Open, StringComparison.Ordinal));
            if (open is null) break;

            int end = inner.IndexOf(close, open.Length, StringComparison.Ordinal);
            if (end < 0) return true;

            bool braced = inner.Length != source.Length;
            source = inner[(end + close.Length)..].TrimStart();
            if (braced && source.StartsWith('}')) source = source[1..].TrimStart();
        }

        return source.Length == 0
            || source.StartsWith("//", StringComparison.Ordinal)
            || (MemberWriteScanner.IsBlockCommentLine(source) && !source.EndsWith(';') && Prose.IsMatch(source[1..].Trim()))
            || (source.StartsWith('#') && Path.GetExtension(mention.Location.FilePath).ToUpperInvariant() is (".PY" or ".PYI"));
    }
}
