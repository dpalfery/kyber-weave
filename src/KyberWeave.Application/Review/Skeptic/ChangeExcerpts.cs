using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Shows each changed file with its line numbers and the lines around the change, as a worker reads it.</summary>
/// <param name="files">Reads the files as they are now.</param>
public sealed partial class ChangeExcerpts(IFileSystem files)
{
    // A short file is easier to judge whole. In a long one, a document needs less around a change: a line there can be a paragraph.
    private const int WholeLines = 400;
    private const int WholeCharacters = 40_000;
    private const int AroundCode = 60;
    private const int AroundText = 10;

    /// <summary>Changed files that hold nothing to read: binary, empty, only moved, or made by a tool.</summary>
    /// <param name="change">The change.</param>
    internal static IEnumerable<string> Unreadable(ReviewedChange change) =>
        change.Files.Where(file => file.Hunks.Count == 0 || MadeByATool().IsMatch(file.Path)).Select(file => file.Path);

    /// <summary>One or more excerpts for each file, none longer than asked unless a single hunk is.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="change">The change.</param>
    /// <param name="longest">The most characters in one excerpt.</param>
    internal IEnumerable<(string Title, ReviewChangedFile File, string Text)> Of(string root, ReviewedChange change, int longest)
    {
        foreach (ReviewChangedFile file in change.Files.Where(file => file.Hunks.Count > 0 && !MadeByATool().IsMatch(file.Path)))
        {
            List<List<ReviewChangeHunk>> pieces = Cut(file.Hunks, longest);
            string[] source = file.Kind == ReviewChangeKind.Deleted ? [] : files.ReadAllText(Path.Combine(root, file.Path)).ReplaceLineEndings("\n").Split('\n');
            for (int piece = 0; piece < pieces.Count; piece++)
            {
                string title = file.Path
                    + (file.Kind == ReviewChangeKind.Deleted ? " (deleted)" : file.OldPath is { } old ? $" (was {old})" : string.Empty)
                    + (pieces.Count > 1 ? string.Create(CultureInfo.InvariantCulture, $", part {piece + 1} of {pieces.Count}") : string.Empty);
                yield return (title, file, Show(source, pieces[piece], IsText(file.Path) ? AroundText : AroundCode));
            }
        }
    }

    /// <summary>Whether a file is written for people.</summary>
    /// <param name="path">The file.</param>
    internal static bool IsText(string path) => path.EndsWith(".md", StringComparison.OrdinalIgnoreCase);

    private static List<List<ReviewChangeHunk>> Cut(IReadOnlyList<ReviewChangeHunk> hunks, int longest)
    {
        List<List<ReviewChangeHunk>> pieces = [[]];
        int size = 0;
        foreach (ReviewChangeHunk hunk in hunks)
        {
            int mine = hunk.Added.Concat(hunk.Removed).Sum(line => line.Length + 8);
            if (pieces[^1].Count > 0 && size + mine > longest)
            {
                pieces.Add([]);
                size = 0;
            }

            pieces[^1].Add(hunk);
            size += mine;
        }

        return pieces;
    }

    private static string Show(string[] source, List<ReviewChangeHunk> hunks, int around)
    {
        HashSet<int> added = [.. hunks.SelectMany(hunk => Enumerable.Range(hunk.NewStart, hunk.Added.Count))];

        // Git names the line that removed lines stood after, so they are shown before the next one.
        ILookup<int, IReadOnlyList<string>> removed = hunks.Where(hunk => hunk.Removed.Count > 0)
            .ToLookup(hunk => hunk.Added.Count > 0 ? hunk.NewStart : hunk.NewStart + 1, hunk => hunk.Removed);
        bool isWhole = source.Length <= WholeLines && source.Sum(line => line.Length) <= WholeCharacters;

        StringBuilder text = new();
        int last = 0;
        for (int line = 1; line <= source.Length + 1; line++)
        {
            foreach (string gone in removed[line].SelectMany(lines => lines))
                _ = text.Append("-      ").Append(gone).Append('\n');
            if (line > source.Length || !(isWhole || hunks.Exists(hunk => line >= hunk.NewStart - around && line < hunk.NewStart + hunk.Added.Count + around)))
                continue;
            if (line != last + 1)
                _ = text.Append("...\n");
            _ = text.Append(CultureInfo.InvariantCulture, $"{(added.Contains(line) ? '+' : ' ')}{line,5} {source[line - 1]}\n");
            last = line;
        }

        return text.ToString().TrimEnd();
    }

    [GeneratedRegex(@"\.lock$|(?:^|/)(?:package-lock|packages\.lock)\.json$|\.min\.(?:js|css)$|\.generated\.", RegexOptions.CultureInvariant)]
    private static partial Regex MadeByATool();
}
