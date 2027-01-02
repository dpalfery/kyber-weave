using System.Collections.Concurrent;
using System.Text;
using KyberWeave.Application.Review.Evidence;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Evidence;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Finds new lines inside a method that already stand elsewhere, whatever texts in quotes they hold.</summary>
/// <param name="files">Reads the code.</param>
/// <remarks>
/// It sees what a comparison of whole methods cannot: a block that was pasted into a longer one. Most of what it reports in a
/// rewrite is harmless, so the result is a lead for a reader and never a finding on its own.
/// </remarks>
public sealed class RepeatedLineFinder(IFileSystem files)
{
    private const int Fewest = 4;
    private const int FewestThatDoSomething = 3;
    private const int ShortestLine = 4;
    private const int MostPairs = 10;
    private const int CloseBy = 20;

    // Lines that stand in this many places are how the project writes such code.
    private const int Common = 10;

    private static readonly string[] NotCode = ["//", "/*", "*", "#", "using ", "import ", "namespace ", "[", "export {", "} from"];

    /// <summary>The places that repeat each other, the longest first.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="listed">The repository's files.</param>
    /// <param name="sources">The changed code.</param>
    /// <param name="known">The methods that look alike as a whole.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal IReadOnlyList<SimilarMethods> Find(
        string root, IReadOnlyList<string> listed, IReadOnlyList<ChangedSource> sources, IReadOnlyList<SimilarMethods> known, CancellationToken cancellationToken)
    {
        Block[] mine = [.. sources.Where(source => source.Language is not null).SelectMany(BlocksOf)];
        if (mine.Length == 0)
            return [];

        HashSet<string> wanted = [.. mine.Select(one => one.Words)];
        HashSet<string?> languages = [.. mine.Select(one => one.Source.Language)];
        ConcurrentBag<(string Words, Spot At)> spots = [];
        _ = Parallel.ForEach(
            listed.Where(path => languages.Contains(SourceLanguage.Of(path)) && !TestFiles.Holds(path) && files.FileExists(Path.Combine(root, path))),
            new ParallelOptions { CancellationToken = cancellationToken },
            path =>
            {
                Row[] rows = RowsOf(Read(Path.Combine(root, path)).ReplaceLineEndings("\n").Split('\n'));
                for (int at = 0; at + Fewest <= rows.Length; at++)
                {
                    string words = WordsOf(rows, at);
                    if (wanted.Contains(words))
                        spots.Add((words, new Spot(path, rows, at)));
                }
            });

        ILookup<string, Spot> places = spots.ToLookup(one => one.Words, one => one.At, StringComparer.Ordinal);
        List<SimilarMethods> leads = [];
        foreach (SimilarMethods pair in mine.Select(block => BestMatch(block, [.. places[block.Words]])).OfType<SimilarMethods>()
            .OrderByDescending(pair => pair.SameLines)
            .ThenBy(pair => pair.Changed.Path, StringComparer.Ordinal)
            .ThenBy(pair => pair.Changed.First)
            .Where(pair => !known.Any(other => Holds(other.Changed, pair.Changed) && Holds(other.Other, pair.Other))))
        {
            if (leads.Count == MostPairs)
                break;
            if (!leads.Any(lead => IsSameLead(lead, pair, sources)))
                leads.Add(pair);
        }

        return leads;
    }

    private string Read(string path)
    {
        try
        {
            return files.ReadAllText(path);
        }
        // slopwatch-ignore: SW003 a file that cannot be read has no lines to compare, and the rule check of the same review names it
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            return string.Empty;
        }
    }

    /// <summary>Every run of new lines inside one method that is long enough to compare.</summary>
    private static IEnumerable<Block> BlocksOf(ChangedSource source)
    {
        Row[] rows = RowsOf(source.Lines);
        for (int at = 0; at + Fewest <= rows.Length; at++)
        {
            Row[] run = rows[at..(at + Fewest)];
            if (run.All(row => source.Added.Contains(row.Line)) && run.Count(row => row.DoesSomething) >= FewestThatDoSomething
                && source.MethodAt(run[0].Line) is { } method && run[^1].Line <= method.EndLine && run[0].Line > method.Line)
            {
                yield return new Block(source, method, rows, at, WordsOf(rows, at));
            }
        }
    }

    private static SimilarMethods? BestMatch(Block block, Spot[] spots)
    {
        if (spots.Length > Common)
            return null;

        SimilarMethods? best = null;
        foreach (Spot spot in spots.OrderBy(one => one.Path, StringComparer.Ordinal).ThenBy(one => one.At))
        {
            bool isSameFile = spot.Path == block.Source.Path;
            if (isSameFile && Math.Abs(spot.At - block.At) < Fewest)
                continue;

            int length = Fewest;
            while (block.At + length < block.Rows.Length && spot.At + length < spot.Rows.Length
                && block.Rows[block.At + length] is var next && next.Words == spot.Rows[spot.At + length].Words
                && next.Line <= block.Method.EndLine && block.Source.Added.Contains(next.Line)
                && (!isSameFile || length < Math.Abs(spot.At - block.At)))
            {
                length++;
            }

            if (best is null || length > best.SameLines)
            {
                best = new SimilarMethods(
                    new LineRange(block.Source.Path, block.Rows[block.At].Line, block.Rows[block.At + length - 1].Line),
                    block.Method.Name,
                    new LineRange(spot.Path, spot.Rows[spot.At].Line, spot.Rows[spot.At + length - 1].Line),
                    Path.GetFileName(spot.Path),
                    1)
                {
                    SameLines = length
                };
            }
        }

        return best;
    }

    /// <summary>One lead is enough for each method and the place it repeats, whichever of the two is looked at first.</summary>
    private static bool IsSameLead(SimilarMethods one, SimilarMethods two, IReadOnlyList<ChangedSource> sources)
    {
        return (IsSamePlace(one.Changed, two.Changed) && IsSamePlace(one.Other, two.Other)) || (IsSamePlace(one.Changed, two.Other) && IsSamePlace(one.Other, two.Changed));

        bool IsSamePlace(LineRange here, LineRange there)
        {
            if (here.Path != there.Path)
                return false;

            // Where the methods of an unchanged file are is not known here, so lines close to each other count as one place.
            ChangedSource? source = sources.FirstOrDefault(changed => changed.Path == here.Path);
            return source?.MethodAt(here.First) is { } method
                ? method == source.MethodAt(there.First)
                : Math.Max(here.First, there.First) - Math.Min(here.Last, there.Last) <= CloseBy;
        }
    }

    private static bool Holds(LineRange outer, LineRange inner) => outer.Path == inner.Path && outer.First <= inner.First && inner.Last <= outer.Last;

    private static string WordsOf(Row[] rows, int at) => string.Join('\n', rows.Skip(at).Take(Fewest).Select(row => row.Words));

    private static Row[] RowsOf(string[] lines) =>
    [
        .. lines.Select((line, at) => new Row(at + 1, Plain(line.Trim())))
            .Where(row => row.Words.Count(char.IsLetterOrDigit) >= ShortestLine && !NotCode.Any(start => row.Words.StartsWith(start, StringComparison.Ordinal)))
    ];

    /// <summary>A line with one space between its words, and with every text in quotes made the same.</summary>
    private static string Plain(string line)
    {
        StringBuilder plain = new(line.Length);
        for (int at = 0; at < line.Length; at++)
        {
            char one = line[at];
            int end = one is '"' or '\'' or '`' ? EndOfText(line, at) : -1;
            if (end > 0)
            {
                _ = plain.Append("\"_\"");
                at = end;
            }
            else if (!char.IsWhiteSpace(one))
            {
                _ = plain.Append(one);
            }
            else if (!char.IsWhiteSpace(line[at - 1]))
            {
                _ = plain.Append(' ');
            }
        }

        return plain.ToString();
    }

    private static int EndOfText(string line, int start)
    {
        for (int at = start + 1; at < line.Length; at++)
        {
            if (line[at] == '\\')
                at++;
            else if (line[at] == line[start])
                return at;
        }

        return -1;
    }

    private sealed record Row(int Line, string Words)
    {
        // A list of values, a tag with its attributes and a check of an argument look alike everywhere.
        internal bool DoesSomething => !Words.EndsWith(',') && Words[0] != '<' && !Words.Contains("=\"_\"", StringComparison.Ordinal)
            && !Words.Contains("={", StringComparison.Ordinal) && !Words.Contains(".ThrowIf", StringComparison.Ordinal);
    }

    private sealed record Block(ChangedSource Source, MethodFacts Method, Row[] Rows, int At, string Words);

    private sealed record Spot(string Path, Row[] Rows, int At);
}
