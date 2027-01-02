using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using KyberWeave.Application.Review.Evidence;
using KyberWeave.Application.Review.Rules;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Finds numbers that the change types in although a constant in the same language already holds them.</summary>
/// <param name="files">Reads the code.</param>
public sealed partial class TypedNumbers(IFileSystem files)
{
    private const int FirstYear = 1900;
    private const int LastYear = 2100;

    /// <summary>At most one finding, with a list.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="listed">The repository's files.</param>
    /// <param name="sources">The changed code.</param>
    internal IReadOnlyList<SkepticFinding> Find(string root, IReadOnlyList<string> listed, IReadOnlyList<ChangedSource> sources)
    {
        List<(string Place, string Value, string Constant)> found = [];
        foreach (IGrouping<string?, (ChangedSource Source, int Line, string Value)> language in sources.SelectMany(NumbersIn).ToLookup(one => one.Source.Language))
        {
            HashSet<string> wanted = [.. language.Select(one => one.Value)];
            ILookup<string, (string Name, string Path, int Line, bool IsOpen)> constants = ConstantsIn(root, listed.Where(path => SourceLanguage.Of(path) == language.Key && !TestFiles.Holds(path)), wanted);
            foreach ((ChangedSource source, int line, string value) in language)
            {
                if (constants[value].Where(one => one.IsOpen || one.Path == source.Path).OrderByDescending(one => one.Path == source.Path).FirstOrDefault() is { Name: { } name } constant)
                    found.Add((string.Create(CultureInfo.InvariantCulture, $"{source.Path}:{line}"), value, string.Create(CultureInfo.InvariantCulture, $"`{name}` at `{constant.Path}:{constant.Line}`")));
            }
        }

        return found.Count == 0
            ? []
            :
            [
                new SkepticFinding(
                    ReviewFixLevel.Minor,
                    SkepticKind.Repeated,
                    found[0].Place,
                    found.Count == 1 ? $"`{found[0].Value}` is typed in, and a constant already holds it." : string.Create(CultureInfo.InvariantCulture, $"{found.Count} numbers are typed in, and a constant already holds each."))
                {
                    Proof = found.Count == 1 ? found[0].Constant : "both places of each number",
                    Fix = "use the constant, or move it to where both can reach it",
                    Details = found.Count == 1 ? [] : [.. found.Select(one => $"`{one.Place}`: `{one.Value}` is {one.Constant}")]
                }
            ];
    }

    private static IEnumerable<(ChangedSource Source, int Line, string Value)> NumbersIn(ChangedSource source)
    {
        if (source.Language is null)
            yield break;

        string[] lines = IndexedOutline.WithoutComments(source.Path, source.Text).Split('\n');
        foreach (int line in source.Added.Order().Where(line => !Definition().IsMatch(lines[line - 1])))
        {
            foreach (string value in LongNumber().Matches(lines[line - 1]).Select(ValueOf).Where(SaysSomething).Distinct(StringComparer.Ordinal))
                yield return (source, line, value);
        }
    }

    private ILookup<string, (string Name, string Path, int Line, bool IsOpen)> ConstantsIn(string root, IEnumerable<string> paths, HashSet<string> wanted)
    {
        List<(string Value, string Name, string Path, int Line, bool IsOpen)> constants = [];
        foreach (string path in paths)
        {
            string full = Path.Combine(root, path);
            if (!files.FileExists(full))
                continue;

            string text = Read(full);
            Match[] held = [.. Constant().Matches(text).Where(one => wanted.Contains(ValueOf(one)))];
            if (held.Length == 0)
                continue;

            // A constant in a comment or in quotes is one that nobody can use.
            string code = IndexedOutline.CodeOnly(path, text);
            constants.AddRange(held.Where(one => code[one.Index] == text[one.Index]).Select(one =>
                (ValueOf(one), one.Groups["name"].Value, path, text.AsSpan(0, one.Index).Count('\n') + 1, IsOpen(path, text[(text.LastIndexOf('\n', one.Index) + 1)..one.Index]))));
        }

        return constants.ToLookup(one => one.Value, one => (one.Name, one.Path, one.Line, one.IsOpen), StringComparer.Ordinal);
    }

    private string Read(string path)
    {
        try
        {
            return files.ReadAllText(path);
        }
        // slopwatch-ignore: SW003 a file that cannot be read has no constants to offer, and the rule check of the same review names it
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            return string.Empty;
        }
    }

    /// <summary>Whether other files may use a constant. The same number behind a closed one is most often chance.</summary>
    private static bool IsOpen(string path, string modifiers) => SourceLanguage.Of(path) switch
    {
        SourceLanguage.CSharp => modifiers.Contains("public", StringComparison.Ordinal) || modifiers.Contains("internal", StringComparison.Ordinal) || modifiers.Contains("protected", StringComparison.Ordinal),
        SourceLanguage.TypeScript => modifiers.Contains("export", StringComparison.Ordinal),
        SourceLanguage.Rust => modifiers.Contains("pub", StringComparison.Ordinal),
        _ => !modifiers.Contains("private", StringComparison.Ordinal)
    };

    private static string ValueOf(Match number) => number.Groups["value"].Value.Replace("_", string.Empty, StringComparison.Ordinal);

    /// <summary>Two people can choose 5000 or 4096 without thinking of the same thing. 1440 they cannot.</summary>
    private static bool SaysSomething(string digits) => digits.TrimEnd('0').Length > 1
        && long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out long value)
        && !BitOperations.IsPow2(value)
        && value is < FirstYear or > LastYear;

    [GeneratedRegex(@"(?<![\w.])(?<value>\d[\d_]{3,})(?:[uUlLfFdDmM]{1,2}|_?[iuf]\d+)?(?!\w|\.\d)", RegexOptions.CultureInvariant)]
    private static partial Regex LongNumber();

    [GeneratedRegex(@"\b(?:const|static\s+let|static\s+readonly)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Definition();

    // In TypeScript every local value is a const, and only one in capitals is meant for others.
    [GeneratedRegex(
        @"\bconst\s+(?:int|long|uint|ulong|short|ushort|double|float|decimal)\s+(?<name>\w+)\s*=\s*(?<value>\d[\d_]{3,})[uUlLfFdDmM]{0,2}\s*;|\b(?:const|static)\s+(?<name>[A-Z][A-Z0-9_]*)\b(?:\s*:\s*\w+)?\s*=\s*(?<value>\d[\d_]{3,})(?![\w.])|\bstatic\s+let\s+(?<name>\w+)(?:\s*:\s*\w+)?\s*=\s*(?<value>\d[\d_]{3,})(?![\w.])",
        RegexOptions.CultureInvariant)]
    private static partial Regex Constant();
}
