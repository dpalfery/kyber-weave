using System.Collections.Concurrent;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Compares bodies by the runs of six words they share, as written and with every name and value blanked.</summary>
/// <param name="disk">Reads the source files.</param>
/// <param name="outliners">One parser for each kind of source file.</param>
/// <remarks>
/// The limits come from a trial on 22 known copies: they found 21, and a little over half of what they report was worth
/// raising. So the result is a lead for a reader and never a finding on its own.
/// </remarks>
public sealed class SimilarCodeFinder(IFileSystem disk, IEnumerable<ISourceOutliner> outliners) : ISimilarCodeFinder
{
    private const int RunLength = 6;
    private const int LeastWords = 30;
    private const int MostPairs = 20;
    private const int CandidatesEach = 25;

    // A run that stands in this many methods is how the language is written, not something that was copied.
    private const int CommonRun = 60;

    private const double ChangedShare = 0.6;
    private const double LeastShape = 0.7;
    private const double LeastWritten = 0.35;
    private const double LeastCalls = 0.5;

    private readonly ISourceOutliner[] _outliners = [.. outliners];

    /// <inheritdoc />
    public IReadOnlyList<SimilarMethods> Find(
        string root, IReadOnlyList<string> files, ReviewedChange change, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(change);

        Dictionary<string, HashSet<int>> added = change.Files
            .Where(file => file.Kind != ReviewChangeKind.Deleted && !TestFiles.Holds(file.Path) && OutlinerOf(file.Path) >= 0)
            .ToDictionary(file => file.Path, file => file.AddedLines.ToHashSet(), StringComparer.Ordinal);
        HashSet<int> languages = [.. added.Keys.Select(OutlinerOf)];
        if (languages.Count == 0)
            return [];

        Method[] all = ReadMethods(root, files.Where(path => languages.Contains(OutlinerOf(path)) && !TestFiles.Holds(path)), cancellationToken);
        int[] mine = [.. Enumerable.Range(0, all.Length).Where(number => IsMostlyNew(all[number], added))];
        Dictionary<ulong, List<int>> places = PlacesOf(all, mine);

        HashSet<int> isMine = [.. mine];
        return
        [
            .. mine.Select(number => BestMatch(number, all, places, isMine))
                .OfType<(SimilarMethods Pair, double Rank)>()
                .OrderByDescending(one => one.Rank)
                .ThenBy(one => one.Pair.Changed.Path, StringComparer.Ordinal)
                .Take(MostPairs)
                .Select(one => one.Pair)
        ];
    }

    private int OutlinerOf(string path) => Array.FindIndex(_outliners, one => one.Reads(path));

    private Method[] ReadMethods(string root, IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        ConcurrentBag<Method> read = [];
        _ = Parallel.ForEach(paths, new ParallelOptions { CancellationToken = cancellationToken }, path =>
        {
            try
            {
                int language = OutlinerOf(path);
                foreach (SourceMethod method in _outliners[language].Methods(disk.ReadAllText(Path.Combine(root, path))))
                {
                    if (method.Body.Count >= LeastWords)
                        read.Add(new Method(path, language, method));
                }
            }
            // slopwatch-ignore: SW003 a file that cannot be read has no methods to compare, and the rule check of the same review names it
            catch (Exception ex) when (ex is InvalidDataException || FileFailure.Is(ex))
            {
                // Nothing to compare.
            }
        });
        return [.. read.OrderBy(one => one.Path, StringComparer.Ordinal).ThenBy(one => one.Source.Line)];
    }

    private static bool IsMostlyNew(Method method, Dictionary<string, HashSet<int>> added)
    {
        if (!added.TryGetValue(method.Path, out HashSet<int>? lines))
            return false;

        int length = method.Source.EndLine - method.Source.Line + 1;
        return Enumerable.Range(method.Source.Line, length).Count(lines.Contains) >= ChangedShare * length;
    }

    /// <summary>Which methods hold each run of words that a method of the change also holds.</summary>
    private static Dictionary<ulong, List<int>> PlacesOf(Method[] all, int[] mine)
    {
        Dictionary<ulong, List<int>> places = mine.SelectMany(number => all[number].Shape).Distinct().ToDictionary(run => run, _ => new List<int>());
        for (int number = 0; number < all.Length; number++)
        {
            foreach (ulong run in all[number].Shape)
            {
                if (places.TryGetValue(run, out List<int>? holders))
                    holders.Add(number);
            }
        }

        return places;
    }

    private static (SimilarMethods Pair, double Rank)? BestMatch(int number, Method[] all, Dictionary<ulong, List<int>> places, HashSet<int> isMine)
    {
        Method one = all[number];
        (SimilarMethods Pair, double Rank)? best = null;
        foreach (int candidate in one.Shape
            .Select(run => places[run])
            .Where(holders => holders.Count <= CommonRun)
            .SelectMany(holders => holders)
            .CountBy(holder => holder)
            .OrderByDescending(shared => shared.Value)
            .ThenBy(shared => shared.Key)
            .Take(CandidatesEach)
            .Select(shared => shared.Key))
        {
            Method other = all[candidate];

            // Two new methods that look alike are one pair, and a function inside another is not a copy of it.
            if (candidate == number || (isMine.Contains(candidate) && candidate < number) || other.Language != one.Language || Overlap(one, other))
                continue;

            double shape = Share(one.Shape, other.Shape);
            double written = Share(one.Written, other.Written);
            if (shape < LeastShape || (written < LeastWritten && Share(one.Calls, other.Calls) < LeastCalls))
                continue;

            if (best is null || shape + written > best.Value.Rank)
                best = (new SimilarMethods(one.Place, one.Source.Name, other.Place, other.Source.Name, Math.Round(shape, 2)), shape + written);
        }

        return best;
    }

    private static bool Overlap(Method one, Method other) =>
        one.Path == other.Path && one.Source.Line <= other.Source.EndLine && other.Source.Line <= one.Source.EndLine;

    private static double Share<T>(HashSet<T> one, HashSet<T> other)
    {
        int both = one.Count(other.Contains);
        int either = one.Count + other.Count - both;
        return either == 0 ? 0 : (double)both / either;
    }

    private sealed class Method
    {
        internal Method(string path, int language, SourceMethod source)
        {
            Path = path;
            Language = language;
            Source = source;
            Written = Runs(source.Body, word => word.Text);
            Shape = Runs(source.Body, word => word.Kind == SourceWordKind.Shape ? word.Text : word.Kind.ToString());
            Calls = [.. CallsIn(source.Body)];
        }

        internal string Path { get; }

        internal int Language { get; }

        internal SourceMethod Source { get; }

        internal HashSet<ulong> Written { get; }

        internal HashSet<ulong> Shape { get; }

        internal HashSet<string> Calls { get; }

        internal LineRange Place => new(Path, Source.Line, Source.EndLine);

        /// <summary>The names called, without <c>nameof</c> and constructors: every guard and every error has those.</summary>
        private static IEnumerable<string> CallsIn(IReadOnlyList<SourceWord> words)
        {
            for (int at = 0; at + 1 < words.Count; at++)
            {
                if (words[at] is { Kind: SourceWordKind.Name, Text: not "nameof" } && words[at + 1].Text == "(" && (at == 0 || words[at - 1].Text != "new"))
                    yield return words[at].Text;
            }
        }

        private static HashSet<ulong> Runs(IReadOnlyList<SourceWord> words, Func<SourceWord, string> text)
        {
            ulong[] hashes = [.. words.Select(word => Hash(text(word)))];
            HashSet<ulong> runs = [];
            for (int first = 0; first + RunLength <= hashes.Length; first++)
            {
                ulong run = FirstHash;
                for (int next = first; next < first + RunLength; next++)
                    run = (run ^ hashes[next]) * HashFactor;
                _ = runs.Add(run);
            }

            return runs;
        }

        // FNV-1a: the same on every machine, which string.GetHashCode is not.
        private const ulong FirstHash = 14695981039346656037;
        private const ulong HashFactor = 1099511628211;

        private static ulong Hash(string text)
        {
            ulong hash = FirstHash;
            foreach (char one in text)
                hash = (hash ^ one) * HashFactor;
            return hash;
        }
    }
}
