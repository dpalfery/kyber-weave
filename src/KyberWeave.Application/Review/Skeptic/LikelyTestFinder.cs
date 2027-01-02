using System.Text.RegularExpressions;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Names the test classes that most likely notice a mistake in a file: the ones that changed with it, and the ones that name its types.</summary>
/// <param name="files">Reads the tests.</param>
/// <param name="outliners">Finds the types a file declares.</param>
/// <remarks>A guess that only saves time: a mistake these tests miss is still tried on all the others.</remarks>
public sealed partial class LikelyTestFinder(IFileSystem files, IEnumerable<ISourceOutliner> outliners)
{
    // Long enough to hold the tests of one file, and short enough for a command line.
    private const int MostClasses = 60;
    private const int ShortestName = 4;

    private readonly ISourceOutliner[] _outliners = [.. outliners];

    /// <summary>The classes to try first, for each changed file and test project that has any.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="listed">The repository's files.</param>
    /// <param name="change">The change.</param>
    /// <param name="reached">Each changed file with the test projects that reach it.</param>
    internal IReadOnlyDictionary<(string File, string Project), string[]> Find(
        string root, IReadOnlyList<string> listed, ReviewedChange change, IReadOnlyList<(string File, IReadOnlyList<string> Projects)> reached)
    {
        HashSet<string> changed = [.. change.Files.Select(file => file.Path)];
        Dictionary<string, TestFile[]> tests = reached.SelectMany(one => one.Projects).Distinct(StringComparer.Ordinal)
            .ToDictionary(project => project, project => ReadTests(root, listed, project), StringComparer.Ordinal);

        Dictionary<(string, string), string[]> likely = [];
        foreach ((string file, IReadOnlyList<string> projects) in reached)
        {
            HashSet<string> names = [.. TypesOf(files.ReadAllText(Path.Combine(root, file)), file).Where(name => name.Length >= ShortestName).SelectMany(name => new[] { name, $"I{name}" })];
            foreach (string project in projects)
            {
                string[] classes =
                [
                    .. tests[project].Where(test => changed.Contains(test.Path) || test.Words.Overlaps(names))
                        .OrderByDescending(test => changed.Contains(test.Path))
                        .SelectMany(test => test.Classes)
                        .Distinct(StringComparer.Ordinal)
                        .Take(MostClasses)
                ];
                if (classes.Length > 0)
                    likely[(file, project)] = classes;
            }
        }

        return likely;
    }

    private TestFile[] ReadTests(string root, IReadOnlyList<string> listed, string project)
    {
        string folder = project[..(project.LastIndexOf('/') + 1)];
        return
        [
            .. listed.Where(path => path.StartsWith(folder, StringComparison.Ordinal) && !IsProject(path) && _outliners.Any(one => one.Reads(path)))
                .AsParallel().AsOrdered()
                .Select(path =>
                {
                    string text = files.ReadAllText(Path.Combine(root, path));
                    return new TestFile(path, [.. TypesOf(text, path)], [.. Word().Matches(text).Select(word => word.Value)]);
                })
        ];
    }

    private IEnumerable<string> TypesOf(string text, string path) => _outliners.First(one => one.Reads(path)).Outline(text).Types.Select(type => type.Name);

    private static bool IsProject(string path) => path.EndsWith("proj", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\b\p{Lu}\w+\b", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    private sealed record TestFile(string Path, string[] Classes, HashSet<string> Words);
}
