using System.Security.Cryptography;
using System.Text.RegularExpressions;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Completes what the code index recorded about a file with what only the file's own text says.</summary>
internal static partial class IndexedOutline
{
    // A declaration can start with attributes on lines of their own.
    private const int LongestDeclaration = 8;

    /// <summary>Whether the index saw the file as it is now.</summary>
    /// <param name="content">The bytes of the file.</param>
    /// <param name="indexed">What the index recorded.</param>
    internal static bool IsCurrent(byte[] content, IndexedSource indexed) =>
        string.Equals(Convert.ToHexStringLower(SHA256.HashData(content)), indexed.ContentHash, StringComparison.Ordinal);

    /// <summary>The outline with each type in the language's own word, its modifiers and the texts in quotes.</summary>
    /// <param name="path">The repository-relative path.</param>
    /// <param name="text">The text of the file.</param>
    /// <param name="indexed">What the index recorded.</param>
    internal static SourceOutline Complete(string path, string text, SourceOutline indexed)
    {
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        bool isRust = path.EndsWith(".rs", StringComparison.OrdinalIgnoreCase);
        HashSet<int> tests = isRust ? [.. RustTestLines(lines)] : [];
        string whole = string.Join('\n', lines);
        HashSet<int> imports = [.. indexed.Imports.Select(import => import.Line)];
        return indexed with
        {
            Types = [.. indexed.Types.Where(type => !tests.Contains(type.Line)).Select(type => Spelled(type, lines))],
            Uses =
            [
                .. indexed.Uses.Concat(ChainsIn(whole, isRust).Where(use => !imports.Contains(use.Line)))
                    .Where(use => !tests.Contains(use.Line))
                    .Distinct()
            ],
            Imports = [.. indexed.Imports.Where(import => !tests.Contains(import.Line))],
            Texts = [.. TextsIn(whole, isRust).Where(one => !tests.Contains(one.Line))]
        };
    }

    /// <summary>
    /// Every dotted name outside comments and texts, each step of a chain by itself, as a C# file gives them: <c>A.b</c> and
    /// <c>A.b.c</c>. The index has the calls, but not every member that is only read.
    /// </summary>
    private static IEnumerable<SourceName> ChainsIn(string text, bool isRust)
    {
        string code = Blanked(text, isRust ? RustTextOrComment() : TextOrComment());
        int line = 1;
        int counted = 0;
        foreach (Match chain in Chain().Matches(code))
        {
            line += code.AsSpan(counted, chain.Index - counted).Count('\n');
            counted = chain.Index;
            string soFar = chain.Groups["first"].Value;
            foreach (Capture step in chain.Groups["step"].Captures)
            {
                soFar += step.Value.TrimStart('?', '!');
                yield return new SourceName(soFar, line);
            }

            if (isRust && chain.Groups["macro"].Success)
                yield return new SourceName(chain.Value, line);
        }
    }

    /// <summary>The text with its comments and its texts in quotes blanked, every line as long as it was.</summary>
    /// <param name="path">The repository-relative path, which tells the language.</param>
    /// <param name="text">The text of the file.</param>
    internal static string CodeOnly(string path, string text) => Blanked(text, TextOrCommentIn(path));

    /// <summary>The text with only its comments blanked, every line as long as it was.</summary>
    /// <param name="path">The repository-relative path, which tells the language.</param>
    /// <param name="text">The text of the file.</param>
    internal static string WithoutComments(string path, string text) =>
        TextOrCommentIn(path).Replace(text, match => match.Value[0] is '/' or '#' ? NotALineBreak().Replace(match.Value, " ") : match.Value);

    private static Regex TextOrCommentIn(string path) => Path.GetExtension(path).ToUpperInvariant() switch
    {
        ".RS" => RustTextOrComment(),
        ".PY" or ".RB" or ".SH" => TextOrHashComment(),
        _ => TextOrComment()
    };

    private static string Blanked(string text, Regex blank) => blank.Replace(text, match => NotALineBreak().Replace(match.Value, " "));

    private static SourceType Spelled(SourceType type, string[] lines)
    {
        string declaration = string.Join(' ', lines.Skip(type.Line - 1).Take(LongestDeclaration));
        Match match = Declaration().Matches(declaration).FirstOrDefault(one => one.Groups["name"].Value == type.Name) ?? Match.Empty;
        return match.Success
            ? type with { Kind = match.Groups["kind"].Value, Modifiers = [.. match.Groups["modifiers"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Union(type.Modifiers)] }
            : type;
    }

    /// <summary>Rust keeps the tests of a file in the file itself. They end at the brace that stands as far in as they started.</summary>
    /// <param name="lines">The lines of the file.</param>
    internal static IEnumerable<int> RustTestLines(string[] lines)
    {
        for (int at = 0; at < lines.Length; at++)
        {
            if (lines[at].Trim() != "#[cfg(test)]")
                continue;

            string end = lines[at][..^lines[at].TrimStart().Length] + "}";
            for (; at < lines.Length; at++)
            {
                yield return at + 1;
                if (lines[at].TrimEnd() == end)
                    break;
            }
        }
    }

    private static IEnumerable<SourceName> TextsIn(string text, bool isRust)
    {
        int line = 1;
        int counted = 0;
        foreach (Match match in (isRust ? RustTextOrComment() : TextOrComment()).Matches(text))
        {
            line += text.AsSpan(counted, match.Index - counted).Count('\n');
            counted = match.Index;
            if (match.Groups["text"].Success)
                yield return new SourceName(match.Groups["text"].Value, line);
        }
    }

    [GeneratedRegex(
        @"(?<modifiers>(?:\b[A-Za-z]+(?:\([^)]*\))?\s+)*)\b(?<kind>class|struct|enum|interface|trait|protocol|actor|extension|typealias|type)\s+(?<name>\w+)",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Declaration();

    [GeneratedRegex(@"(?<![\w$.:)\]])(?<first>[A-Za-z_$][\w$]*)(?:(?<step>[?!]?\.[A-Za-z_$][\w$]*|::\w+)+|(?<macro>!)(?=[(\[{]))", RegexOptions.CultureInvariant)]
    private static partial Regex Chain();

    [GeneratedRegex(@"[^\n]")]
    private static partial Regex NotALineBreak();

    [GeneratedRegex(""""#[^\n]*|"""[\s\S]*?"""|'''[\s\S]*?'''|"(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])*'"""", RegexOptions.CultureInvariant)]
    private static partial Regex TextOrHashComment();

    // A comment is matched too, so that a quote inside it opens nothing. A quote that is not closed on its line is an
    // apostrophe, and so is one right after a letter, as in the text of a JSX element.
    [GeneratedRegex(
        """"
        //[^\n]*|/\*[\s\S]*?\*/|"""(?<text>[\s\S]*?)"""|"(?<text>(?:\\.|[^"\\\n])*)"|(?<!\w)'(?<text>(?:\\.|[^'\\\n])*)'|`(?<text>(?:\\.|[^`\\])*)`
        """",
        RegexOptions.CultureInvariant)]
    private static partial Regex TextOrComment();

    // In Rust one quote also starts a lifetime, and a text can go on over several lines.
    [GeneratedRegex(
        """"
        //[^\n]*|/\*[\s\S]*?\*/|r#"(?<text>[\s\S]*?)"#|"(?<text>(?:\\[\s\S]|[^"\\])*)"|'(?:\\.|[^'\\\n])'
        """",
        RegexOptions.CultureInvariant)]
    private static partial Regex RustTextOrComment();
}
