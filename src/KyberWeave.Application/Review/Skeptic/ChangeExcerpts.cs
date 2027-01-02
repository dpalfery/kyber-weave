using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.FileSystem;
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

    // More than a worker's whole list. Nobody finds a mistake by reading that much data, and it costs as much as the rest of a large review.
    private const int LargeData = 50_000;

    // The mark, the line number, a space and the line end.
    private const int NumberWidth = 8;

    /// <summary>Changed files that hold nothing to read: binary, empty, only moved, a link, made by a tool, or a lot of data.</summary>
    /// <param name="change">The change.</param>
    internal static IEnumerable<string> Unreadable(ReviewedChange change) => change.Files.Where(file => !IsRead(file)).Select(file => file.Path);

    /// <summary>Changed data files that are too large for a worker to read. They are named instead.</summary>
    /// <param name="change">The change.</param>
    internal static IEnumerable<string> TooMuchData(ReviewedChange change) => change.Files.Where(IsTooMuchData).Select(file => file.Path);

    /// <summary>One or more excerpts for each file, none longer than asked unless a short file or a single hunk is.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="change">The change.</param>
    /// <param name="longest">The most characters in one excerpt.</param>
    /// <param name="isDivided">Whether a long hunk of a file is cut too. A new file is one hunk, however long it is, and a file with data is not worth a reader for every part.</param>
    internal IEnumerable<(string Title, ReviewChangedFile File, string Text)> Of(string root, ReviewedChange change, int longest, Predicate<string>? isDivided = null)
    {
        foreach (ReviewChangedFile file in change.Files.Where(IsRead))
        {
            if ((file.Kind == ReviewChangeKind.Deleted ? [] : Read(Path.Combine(root, file.Path))) is not { } source)
            {
                yield return ($"{file.Path} (it could not be read, so only the changed lines are here)", file, ShowOnly(file.Hunks));
                continue;
            }

            int around = IsText(file.Path) ? AroundText : AroundCode;
            IReadOnlyList<ReviewChangeHunk> hunks = isDivided?.Invoke(file.Path) == true ? [.. file.Hunks.SelectMany(hunk => Halve(hunk, longest / 2))] : file.Hunks;
            List<List<ReviewChangeHunk>> pieces = Cut(source, hunks, longest, around);
            for (int piece = 0; piece < pieces.Count; piece++)
            {
                string title = file.Path
                    + (file.Kind == ReviewChangeKind.Deleted ? " (deleted)" : file.OldPath is { } old ? $" (was {old})" : string.Empty)
                    + (pieces.Count > 1 ? string.Create(CultureInfo.InvariantCulture, $", part {piece + 1} of {pieces.Count}") : string.Empty);
                yield return (title, file, Show(source, pieces[piece], around));
            }
        }
    }

    /// <summary>Whether a file is written for people.</summary>
    /// <param name="path">The file.</param>
    internal static bool IsText(string path) => path.EndsWith(".md", StringComparison.OrdinalIgnoreCase);

    private static bool IsRead(ReviewChangedFile file) => file.Hunks.Count > 0 && !MadeByATool().IsMatch(file.Path) && !IsTooMuchData(file);

    private static bool IsTooMuchData(ReviewChangedFile file) =>
        Data().IsMatch(file.Path) && !MadeByATool().IsMatch(file.Path) && file.Hunks.Sum(hunk => hunk.Removed.Concat(hunk.Added).Sum(line => (long)line.Length + NumberWidth)) > LargeData;

    /// <summary>Divides the hunks, so that what is shown for each part, the lines around the hunks included, stays within the limit.</summary>
    private static List<List<ReviewChangeHunk>> Cut(string[] source, IReadOnlyList<ReviewChangeHunk> hunks, int longest, int around)
    {
        if (IsShort(source))
            return [[.. hunks]];

        List<List<ReviewChangeHunk>> pieces = [[]];
        int size = 0;
        int shown = 0;
        foreach (ReviewChangeHunk hunk in hunks)
        {
            int mine = SizeOf(hunk, shown);
            if (pieces[^1].Count > 0 && size + mine > longest)
            {
                pieces.Add([]);
                size = 0;
                mine = SizeOf(hunk, 0);
            }

            pieces[^1].Add(hunk);
            size += mine;
            shown = LastShown(hunk);
        }

        return pieces;

        int LastShown(ReviewChangeHunk hunk) => Math.Min(source.Length, hunk.NewStart + hunk.Added.Count + around - 1);

        int SizeOf(ReviewChangeHunk hunk, int alreadyShown)
        {
            int first = Math.Max(alreadyShown + 1, hunk.NewStart - around);
            return source.Take(LastShown(hunk)).Skip(first - 1).Concat(hunk.Removed).Sum(line => line.Length + NumberWidth);
        }
    }

    private static IEnumerable<ReviewChangeHunk> Halve(ReviewChangeHunk hunk, int longest)
    {
        int removed = hunk.Removed.Count;
        int added = hunk.Added.Count;
        if (removed + added < 2 || hunk.Removed.Concat(hunk.Added).Sum(line => line.Length + NumberWidth) <= longest)
            return [hunk];

        // Git names the line that removed lines stood after, when nothing came in their place.
        int goneAfter = added > 0 ? hunk.NewStart - 1 : hunk.NewStart;
        int cut = removed > 0 && added > 0 ? removed : (removed + added) / 2;
        ReviewChangeHunk[] halves = removed > 0
            ?
            [
                new(hunk.OldStart, goneAfter, [.. hunk.Removed.Take(cut)], []),
                added > 0 ? hunk with { Removed = [] } : new(hunk.OldStart + cut, goneAfter, [.. hunk.Removed.Skip(cut)], [])
            ]
            : [hunk with { Added = [.. hunk.Added.Take(cut)] }, hunk with { NewStart = hunk.NewStart + cut, Added = [.. hunk.Added.Skip(cut)] }];
        return halves.SelectMany(half => Halve(half, longest));
    }

    private string[]? Read(string path)
    {
        try
        {
            return files.ReadAllText(path).ReplaceLineEndings("\n").Split('\n');
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            return null;
        }
    }

    /// <summary>The changed lines as git gave them, without the lines around them.</summary>
    private static string ShowOnly(IReadOnlyList<ReviewChangeHunk> hunks) => string.Join("\n...\n", hunks.Select(hunk => string.Join('\n',
    [
        .. hunk.Removed.Select(line => $"-      {line}"),
        .. hunk.Added.Select((line, at) => string.Create(CultureInfo.InvariantCulture, $"+{hunk.NewStart + at,5} {line}"))
    ])));

    private static bool IsShort(string[] source) => source.Length <= WholeLines && source.Sum(line => line.Length) <= WholeCharacters;

    private static string Show(string[] source, List<ReviewChangeHunk> hunks, int around)
    {
        HashSet<int> added = [.. hunks.SelectMany(hunk => Enumerable.Range(hunk.NewStart, hunk.Added.Count))];

        // Git names the line that removed lines stood after, so they are shown before the next one.
        ILookup<int, IReadOnlyList<string>> removed = hunks.Where(hunk => hunk.Removed.Count > 0)
            .ToLookup(hunk => hunk.Added.Count > 0 ? hunk.NewStart : hunk.NewStart + 1, hunk => hunk.Removed);
        bool isWhole = IsShort(source);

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

    [GeneratedRegex(@"\.(?:jsonl?|csv|tsv|xml|svg|ya?ml|txt)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Data();
}
