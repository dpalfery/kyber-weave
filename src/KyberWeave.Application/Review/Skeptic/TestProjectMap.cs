using System.Text.RegularExpressions;
using KyberWeave.Application.Review.Rules;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.FileSystem;
using KyberWeave.Core.Review;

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
    /// <param name="notes">Receives the project files that could not be read.</param>
    internal IReadOnlyDictionary<string, IReadOnlyList<string>> Reach(string root, IReadOnlyList<string> listed, IReadOnlyList<string> wanted, List<string> notes)
    {
        string[] projects = [.. listed.Where(IsProject)];
        Dictionary<string, string[]> references = new(StringComparer.Ordinal);
        foreach (string project in projects)
            references[project] = [.. ReferencesOf(root, project, notes).Select(reference => Resolve(project, reference, projects)).OfType<string>()];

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
                foreach (string next in references[project].Where(seen.Add))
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

    private IReadOnlyList<string> ReferencesOf(string root, string project, List<string> notes)
    {
        try
        {
            return ProjectFileOutliner.ProjectPaths(files.ReadAllText(Path.Combine(root, project)));
        }
        catch (Exception ex) when (ex is InvalidDataException || FileFailure.Is(ex))
        {
            notes.Add($"`{project}` could not be read, so nobody knows which projects it references: {ex.Message}");
            return [];
        }
    }

    /// <summary>The project that a reference leads to. Two projects can have the same name, so its path decides.</summary>
    private static string? Resolve(string project, string reference, string[] projects)
    {
        List<string> parts = [.. project.Split('/')[..^1]];
        foreach (string part in reference.Trim().Replace('\\', '/').Split('/'))
        {
            if (part == ".." && parts.Count > 0)
                parts.RemoveAt(parts.Count - 1);
            else if (part != ".")
                parts.Add(part);
        }

        string path = string.Join('/', parts);
        if (Array.Find(projects, one => string.Equals(one, path, StringComparison.OrdinalIgnoreCase)) is { } exact)
            return exact;

        // Only a build knows what a property in a path stands for. The name is enough when one project has it.
        string[] named = parts.Count > 0 && reference.Contains("$(", StringComparison.Ordinal)
            ? [.. projects.Where(one => string.Equals(one.Split('/')[^1], parts[^1], StringComparison.OrdinalIgnoreCase))]
            : [];
        return named.Length == 1 ? named[0] : null;
    }

    private static bool IsProject(string path) => path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"Integration|EndToEnd|E2E|Acceptance|Testing\.csproj$", RegexOptions.CultureInvariant)]
    private static partial Regex SlowTests();
}
