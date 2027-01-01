using System.Text.RegularExpressions;
using KyberWeave.Application.Review.Rules;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Says which test projects reach a .NET project through its project references.</summary>
/// <param name="files">Reads the project files.</param>
public sealed partial class TestProjectMap(IFileSystem files)
{
    /// <summary>The project a source file belongs to: the nearest project file above it.</summary>
    /// <param name="path">The repository-relative source file.</param>
    /// <param name="listed">The repository's files.</param>
    internal static string? ProjectOf(string path, IReadOnlyList<string> listed) => listed
        .Where(IsProject)
        .Where(project => path.StartsWith(project[..(project.LastIndexOf('/') + 1)], StringComparison.Ordinal))
        .MaxBy(project => project.LastIndexOf('/'));

    /// <summary>For each project, the test projects that reference it, directly or through another.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="listed">The repository's files.</param>
    /// <param name="wanted">The test projects to use, as globs; empty takes every test project that is not an integration test.</param>
    internal IReadOnlyDictionary<string, IReadOnlyList<string>> Reach(string root, IReadOnlyList<string> listed, IReadOnlyList<string> wanted)
    {
        ProjectFileOutliner outliner = new();
        Dictionary<string, string> byName = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string[]> references = new(StringComparer.Ordinal);
        foreach (string project in listed.Where(IsProject))
        {
            SourceOutline outline = outliner.Outline(files.ReadAllText(Path.Combine(root, project)));
            byName[Path.GetFileNameWithoutExtension(project)] = project;
            references[project] = [.. outline.Projects.Select(one => one.Text)];
        }

        Regex[] patterns = [.. wanted.Select(PathGlob.Compile)];
        IEnumerable<string> tests = references.Keys.Where(project => patterns.Length > 0
            ? patterns.Any(pattern => pattern.IsMatch(project))
            : Path.GetFileNameWithoutExtension(project).Contains("Test", StringComparison.Ordinal) && !SlowTests().IsMatch(project));

        Dictionary<string, List<string>> reach = new(StringComparer.Ordinal);
        foreach (string test in tests.Order(StringComparer.Ordinal))
        {
            HashSet<string> seen = new(StringComparer.Ordinal) { test };
            Queue<string> waiting = new([test]);
            while (waiting.TryDequeue(out string? project))
            {
                foreach (string next in references[project].Select(name => byName.GetValueOrDefault(name)).OfType<string>().Where(seen.Add))
                {
                    waiting.Enqueue(next);
                    if (!reach.TryGetValue(next, out List<string>? mine))
                        reach[next] = mine = [];
                    mine.Add(test);
                }
            }
        }

        return reach.ToDictionary(one => one.Key, one => (IReadOnlyList<string>)one.Value, StringComparer.Ordinal);
    }

    private static bool IsProject(string path) => path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"Integration|EndToEnd|E2E|Acceptance|Testing\.csproj$", RegexOptions.CultureInvariant)]
    private static partial Regex SlowTests();
}
