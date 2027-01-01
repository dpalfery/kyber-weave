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
        return indexed with
        {
            Types = [.. indexed.Types.Where(type => !tests.Contains(type.Line)).Select(type => Spelled(type, lines))],
            Uses = [.. indexed.Uses.Where(use => !tests.Contains(use.Line))],
            Imports = [.. indexed.Imports.Where(import => !tests.Contains(import.Line))],
            Texts = [.. TextsIn(string.Join('\n', lines), isRust).Where(one => !tests.Contains(one.Line))]
        };
    }

    private static SourceType Spelled(SourceType type, string[] lines)
    {
        string declaration = string.Join(' ', lines.Skip(type.Line - 1).Take(LongestDeclaration));
        Match match = Declaration().Matches(declaration).FirstOrDefault(one => one.Groups["name"].Value == type.Name) ?? Match.Empty;
        return match.Success
            ? type with { Kind = match.Groups["kind"].Value, Modifiers = [.. match.Groups["modifiers"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Union(type.Modifiers)] }
            : type;
    }

    /// <summary>Rust keeps the tests of a file in the file itself. They end at the brace that stands as far in as they started.</summary>
    private static IEnumerable<int> RustTestLines(string[] lines)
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

    // A comment is matched too, so that a quote inside it opens nothing. A quote that is not closed on its line is an apostrophe.
    [GeneratedRegex(
        """"
        //[^\n]*|/\*[\s\S]*?\*/|"""(?<text>[\s\S]*?)"""|"(?<text>(?:\\.|[^"\\\n])*)"|'(?<text>(?:\\.|[^'\\\n])*)'|`(?<text>(?:\\.|[^`\\])*)`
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
