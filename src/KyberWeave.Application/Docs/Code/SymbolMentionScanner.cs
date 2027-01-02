using System.Globalization;
using System.Text;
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

/// <summary>What a line that names a symbol does with it.</summary>
public enum MentionKind
{
    /// <summary>The code index links it to the symbol.</summary>
    Linked,

    /// <summary>It declares the symbol.</summary>
    Definition,

    /// <summary>It is code, and the index did not link it.</summary>
    Code,

    /// <summary>It is only a comment.</summary>
    Comment
}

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
    // CodeGraph reads each of these as PHP.
    private static readonly string[] PhpExtensions = [".php", ".module", ".install", ".theme", ".inc"];

    // The languages that can use each other's symbols.
    private static readonly string[][] LanguageFamilies =
    [
        [".cs", ".razor", ".cshtml", ".xaml", ".axaml"],
        [".ts", ".tsx", ".mts", ".cts", ".js", ".jsx", ".mjs", ".cjs", ".vue", ".svelte", ".astro", ".ets", ".xsjs", ".xsjslib"],
        [".py", ".pyi", ".pyw"],
        [".c", ".h", ".cc", ".cpp", ".cxx", ".hpp", ".hxx", ".m", ".mm", ".metal", ".cu", ".cuh"],
        [".java", ".kt", ".kts", ".scala", ".sc"],
        [".rb", ".rake"],
        PhpExtensions,
        [".tf", ".tfvars", ".tofu"],
    ];

    // Elsewhere a line that starts with "#" is code: a C directive, a Rust attribute, a JavaScript private field.
    // CodeGraph indexes no shell, PowerShell, Perl or TOML file, so none of those is ever searched.
    private static readonly HashSet<string> HashCommentExtensions = new(PhpExtensions, StringComparer.OrdinalIgnoreCase)
    {
        ".py", ".pyi", ".pyw", ".rb", ".rake", ".r", ".yml", ".yaml", ".nix", ".properties", ".tf", ".tfvars", ".tofu",
    };

    private static readonly (string Open, string Close)[] BlockComments =
        [("/*", "*/"), ("<!--", "-->"), ("@*", "*@")];

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    // The words that stand between two operands in the languages this searches: operators, then C# query clauses.
    private const string InfixWords =
        "and|as|async|div|do|downTo|else|extends|for|if|in|instanceof|insteadof|is|mod|not|or|rescue|satisfies|shl|shr|step"
        + "|switch|then|to|unless|until|when|while|with|xor"
        + "|ascending|by|descending|equals|from|group|into|join|let|on|orderby|select|where";

    // The words that stand before an operand or a type.
    private const string PrefixWords =
        "abstract|await|const|delete|dyn|impl|infer|keyof|lambda|mut|new|out|readonly|ref|return|throw|typeof|void|yield";

    // The words after which a name and "(" are a call. "async" also stands before a method's own name.
    private const string CallWords = $@"assert|await|case|new|return|throw|yield|(?!async\b)(?:{InfixWords})";

    private const string TypeArgumentList = "<(?:[^<>()=]|<[^<>()=]*>)*>";

    // The gap between two words in a row that are neither of these.
    private const string PlainGap = $@"(?<!\b(?:{PrefixWords}|{InfixWords}))(?<=\w)\s+(?!(?:{InfixWords})\b)\w";

    // Three such words in a row are prose, and so is a documentation tag: "* @see Writer", "* {@link Writer}".
    // Two words can be code, which declares a name after its type: "* b is Writer w".
    private static readonly Regex Prose = new(
        $@"^@\w+(?:\s+\{{|{PlainGap})|\{{@\w|{PlainGap}[\w']*{PlainGap}",
        RegexOptions.CultureInvariant,
        MatchTimeout);

    // A JavaScript generator method with its body: "* items<T>(all = {}): Type { const w = new Writer(); }".
    private static readonly Regex GeneratorMethod = new(
        """^\*\s*(?:[\w$#]+|\[.*\])\s*(?:<.*>)?\s*\(.*\)\s*(?::.*)?\{(?:[^@]|$)""",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
        MatchTimeout);

    // A quoted text in a line that can be prose, where a quote inside a word is an apostrophe: "the writer's".
    private static readonly Regex Quoted = new(
        """"
        "(?:\\.|[^"\\])*"|`(?:\\.|[^`\\])*`|(?<!\w)[BbFfRrUu]{0,2}'(?:\\.|[^'\\])*'
        """",
        RegexOptions.CultureInvariant,
        MatchTimeout);

    private static readonly Regex TypeArguments = new(@"(?<=\w)<[^=]*>", RegexOptions.CultureInvariant, MatchTimeout);

    // One pattern, so that the first to open wins: "//" in a string is no comment, and a quote in a comment no string.
    private static readonly Regex StringOrComment = new(
        """
        "(?:\\.|[^"\\])*(?:"|$)|'(?:\\.|[^'\\])*'|`(?:\\.|[^`\\])*(?:`|$)|//.*$|/\*.*?(?:\*/|$)
        """,
        RegexOptions.CultureInvariant,
        MatchTimeout);

    private static readonly Regex EndsInTypeOperator = new(
        @"\b(?:typeof|nameof)(?:[\s(]*\([^()]*|\s+[\w.:]*)$",
        RegexOptions.CultureInvariant,
        MatchTimeout);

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

    /// <summary>The extensions of the files that can use a symbol defined in <paramref name="definitionPaths"/>.</summary>
    /// <param name="definitionPaths">The files that define the symbol.</param>
    /// <returns>
    /// The extensions of each definition's own language, without repeats in either letter case; empty when no
    /// path has one.
    /// </returns>
    public static IReadOnlyList<string> Extensions(IEnumerable<string> definitionPaths)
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

    /// <summary>Keeps the mentions that are code, are not only a definition and are not already linked.</summary>
    /// <param name="name">The symbol's name, as written in source.</param>
    /// <param name="mentions">Every line that names the symbol.</param>
    /// <param name="linked">The lines the index links to the symbol.</param>
    /// <param name="definitions">Where the index says each definition starts, which can be an attribute above the name.</param>
    /// <returns>The mentions left, ordered by file and line.</returns>
    /// <remarks>
    /// A declaring line where the symbol name appears more than once in code (for example an inline constructor or enum
    /// member with the same name) is kept rather than risking hiding a real use on that line.
    /// </remarks>
    public static IReadOnlyList<SymbolMention> Unlinked(
        string name,
        IEnumerable<SymbolMention> mentions,
        IReadOnlySet<SourceLocation> linked,
        IEnumerable<SourceLocation> definitions)
    {
        return [.. Sort(name, mentions, linked, definitions).Where(one => one.Kind == MentionKind.Code).Select(one => one.Mention)];
    }

    /// <summary>Says of every mention what it is, so that a reader can see what <see cref="Unlinked"/> leaves out.</summary>
    /// <param name="name">The symbol's name, as written in source.</param>
    /// <param name="mentions">Every line that names the symbol.</param>
    /// <param name="linked">The lines the index links to the symbol.</param>
    /// <param name="definitions">Where the index says each definition starts, which can be an attribute above the name.</param>
    /// <returns>All mentions, ordered by file and line.</returns>
    public static IReadOnlyList<(SymbolMention Mention, MentionKind Kind)> Sort(
        string name,
        IEnumerable<SymbolMention> mentions,
        IReadOnlySet<SourceLocation> linked,
        IEnumerable<SourceLocation> definitions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(mentions);
        ArgumentNullException.ThrowIfNull(linked);
        ArgumentNullException.ThrowIfNull(definitions);

        (SymbolMention Mention, bool IsComment)[] all =
        [
            .. mentions
                .OrderBy(mention => mention.Location.FilePath, StringComparer.Ordinal)
                .ThenBy(mention => mention.Location.Line)
                .Select(mention => (mention, IsComment(mention)))
        ];
        SymbolMention[] code = [.. all.Where(one => !one.IsComment).Select(one => one.Mention)];
        HashSet<SourceLocation> defining =
        [
            .. definitions
                .Select(definition => Declaration(name, definition, code))
                .OfType<SymbolMention>()
                .Where(mention => Occurrences(CodeOnly(mention.Source), name) <= 1)
                .Select(mention => mention.Location)
        ];

        return
        [
            .. all.Select(one => (one.Mention, one.IsComment ? MentionKind.Comment
                : linked.Contains(one.Mention.Location) ? MentionKind.Linked
                : defining.Contains(one.Mention.Location) ? MentionKind.Definition
                : MentionKind.Code))
        ];
    }

    /// <summary>The line that declares the symbol, or null when none near the indexed start can.</summary>
    /// <remarks>
    /// The index can start a decorated type at its decorator, and a line of that decorator can name the type too:
    /// <c>Writer,</c>, which is also how an enum member is declared. So a line below the start gives way to a later
    /// one that can only be a declaration.
    /// </remarks>
    private static SymbolMention? Declaration(string name, SourceLocation definition, IEnumerable<SymbolMention> code)
    {
        SymbolMention[] candidates =
        [
            .. code.Where(mention =>
                mention.Location.FilePath.Equals(definition.FilePath, StringComparison.Ordinal)
                && mention.Location.Line >= definition.Line
                && mention.Location.Line - definition.Line <= MaxLinesToDeclaration
                && CanDeclare(mention.Source, name, belowStart: mention.Location.Line > definition.Line))
        ];
        SymbolMention? first = candidates.FirstOrDefault();
        return first is not null && first.Location.Line > definition.Line
                ? candidates.FirstOrDefault(mention => OnlyDeclares(mention.Source, name)) ?? first
                : first;
    }

    /// <summary>
    /// Whether the line declares the name after a keyword, or as a method: after its return type or a modifier,
    /// <c>public void Writer(</c>, or with its body, <c>Writer(options) {</c>. A bare <c>Writer(</c> can be a call,
    /// and the line above it is not known here, so a signature split just before its name is not recognised.
    /// An infix call of a method the program names itself, <c>x shouldBe Writer(</c>, cannot be told from a declaration.
    /// </summary>
    private static bool OnlyDeclares(string source, string name) => Regex.IsMatch(
        CodeOnly(source),
        @"\b(?:class|const|def|delegate|enum|fn|fun|func|function|interface|let|object|record|struct|trait|type|val|var)"
        + $@"\s+(?:{TypeArgumentList}\s*)?{Regex.Escape(name)}(?![\w$])"
        + $@"|^(?:(?!(?:{CallWords})\b)[\w$.]+(?:{TypeArgumentList})?[\[\]?*&]*\s+)+{Regex.Escape(name)}\s*(?:{TypeArgumentList})?\s*\("
        + $@"|^{Regex.Escape(name)}\s*\(.*\{{$",
        RegexOptions.CultureInvariant,
        MatchTimeout);

    /// <summary>The line with its strings and comments blanked.</summary>
    private static string CodeOnly(string source) =>
        StringOrComment.Replace(source, match => new string(' ', match.Length)).Trim();

    /// <summary>
    /// Whether the line can declare the symbol: it names it outside strings, comments, <c>typeof</c> and
    /// <c>nameof</c>, and outside the brackets of an attribute or a decorator. A line below the indexed start can be
    /// inside one that opened above it, so a name in any brackets there is a use: <c>imports: [Writer],</c>. So is the
    /// value of a key: <c>useExisting: Writer,</c>.
    /// </summary>
    private static bool CanDeclare(string source, string name, bool belowStart)
    {
        string code = CodeOnly(source);
        bool attribute = belowStart || code.StartsWith('[') || code.StartsWith('@') || code.StartsWith('#')
            || code.Count(character => character == ']') > code.Count(character => character == '[');
        // Brackets opened on an earlier line count as open from the start of this one.
        int openBefore = Math.Max(0, -OpenBrackets(code));
        foreach (int index in WholeWordIndices(code, name, allowTrailingDot: false))
        {
            string before = code[..index];
            if (EndsInTypeOperator.IsMatch(before) || (belowStart && IsKeyBefore(before, code[(index + name.Length)..]))) continue;
            if (!attribute || openBefore + OpenBrackets(before) <= 0) return true;
        }

        return false;
    }

    /// <summary>Whether the name is all that follows a colon, which is not the <c>::</c> of a qualified name.</summary>
    private static bool IsKeyBefore(string before, string after)
    {
        string key = before.TrimEnd();
        return key.EndsWith(':') && !key.EndsWith("::", StringComparison.Ordinal) && after.TrimStart() is "" or [',' or '}', ..];
    }

    private static int OpenBrackets(string code) =>
        code.Count(character => character is '[' or '(') - code.Count(character => character is ']' or ')');

    private static int Occurrences(string code, string name) =>
        WholeWordIndices(code, name, allowTrailingDot: true).Count();

    private static IEnumerable<int> WholeWordIndices(string code, string name, bool allowTrailingDot)
    {
        for (int index = code.IndexOf(name, StringComparison.Ordinal);
             index >= 0;
             index = code.IndexOf(name, index + 1, StringComparison.Ordinal))
        {
            int end = index + name.Length;
            bool wholeName = (index == 0 || !IsWordCharacter(code[index - 1]))
                && (end == code.Length || (!IsWordCharacter(code[end]) && (allowTrailingDot || code[end] != '.')));
            if (wholeName) yield return index;
        }
    }

    private static bool IsWordCharacter(char character) => char.IsLetterOrDigit(character) || character is '_' or '$';

    /// <summary>The text outside parentheses, where what a call or a pattern holds says nothing about the line.</summary>
    private static string OutsideParentheses(string source)
    {
        StringBuilder text = new(source.Length);
        int depth = 0;
        foreach (char character in source)
        {
            if (character == '(')
                depth++;
            else if (character == ')')
                depth = Math.Max(0, depth - 1);
            else if (depth == 0)
                text.Append(character);
        }

        return text.ToString();
    }

    /// <summary>Whether a line that starts with an asterisk is prose. A quoted text, or a name with its type arguments, is one word.</summary>
    private static bool IsProse(string source)
    {
        string unquoted = Quoted.Replace(source, "_");
        return !GeneratorMethod.IsMatch(unquoted)
            && Prose.IsMatch(TypeArguments.Replace(OutsideParentheses(unquoted[1..]), string.Empty).Trim());
    }

    /// <summary>
    /// Whether the line holds only a comment. Only the line is known, so text inside a longer comment is kept
    /// unless it follows an asterisk and has three plain words in a row: one line too many is safer than a hidden use.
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
            || (MemberWriteScanner.IsBlockCommentLine(source) && !source.EndsWith(';') && IsProse(source))
            || (source.StartsWith('#') && IsHashComment(source, Path.GetExtension(mention.Location.FilePath)));
    }

    /// <summary>Whether <c>#</c> starts a comment in the language; in PHP, <c>#[</c> starts an attribute instead.</summary>
    private static bool IsHashComment(string source, string extension) =>
        HashCommentExtensions.Contains(extension)
        && !(PhpExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase) && source.StartsWith("#[", StringComparison.Ordinal));
}
