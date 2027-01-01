using System.Globalization;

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
        [("/*", "*/"), ("<!--", "-->"), ("@*", "*@"), ("{/*", "*/}")];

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
    /// <param name="mentions">Every line that names the symbol.</param>
    /// <param name="linked">The lines the index links to the symbol.</param>
    /// <param name="definitions">Where the index says each definition starts, which can be an attribute above the name.</param>
    /// <returns>The mentions left, ordered by file and line.</returns>
    public static IReadOnlyList<SymbolMention> Unlinked(
        IEnumerable<SymbolMention> mentions,
        IReadOnlySet<SourceLocation> linked,
        IEnumerable<SourceLocation> definitions)
    {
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
                    && !IsAttributeLine(mention.Source)))
                .OfType<SymbolMention>()
                .Select(mention => mention.Location)
        ];

        return [.. code.Where(mention => !linked.Contains(mention.Location) && !defining.Contains(mention.Location))];
    }

    private static bool IsAttributeLine(string source) =>
        (source.StartsWith('[') && source.EndsWith(']')) || (source.StartsWith('@') && source.EndsWith(')'));

    /// <summary>
    /// Whether the line starts as a comment and holds nothing after it. Only the line is known, so text inside
    /// a longer comment that carries no marker is kept: one line too many is safer than a hidden use.
    /// </summary>
    private static bool IsComment(SymbolMention mention)
    {
        string source = mention.Source;
        while (Array.Find(BlockComments, block => source.StartsWith(block.Open, StringComparison.Ordinal)) is { Open: not null } comment)
        {
            int close = source.IndexOf(comment.Close, comment.Open.Length, StringComparison.Ordinal);
            if (close < 0) return true;
            source = source[(close + comment.Close.Length)..].TrimStart();
        }

        return source.Length == 0
            || source.StartsWith("//", StringComparison.Ordinal)
            || (MemberWriteScanner.IsBlockCommentLine(source) && !source.EndsWith(';'))
            || (source.StartsWith('#') && Path.GetExtension(mention.Location.FilePath).ToUpperInvariant() is (".PY" or ".PYI"));
    }
}
