using KyberWeave.Core.Configuration;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Knows which files the setting <c>review.skeptic.rule-sources</c> means.</summary>
/// <remarks>
/// An entry is a file, a folder, which stands for the Markdown files in it and below it, or a glob. An entry that starts
/// with <c>!</c> leaves out what it names, wherever it stands in the list.
/// </remarks>
internal static class RuleSourceList
{
    private const char LeaveOut = '!';

    /// <summary>The places of a project that keeps to the documentation layout of this product.</summary>
    /// <param name="docsRoots">The folders that hold its documentation.</param>
    internal static IReadOnlyList<string> Usual(IReadOnlyList<string> docsRoots) =>
    [
        ReviewRuleSet.GuidanceFile,
        .. docsRoots.Select(root => DocsLayout.Folder(root, DocsLayout.Standards)),
        .. docsRoots.Select(root => DocsLayout.Folder(root, DocsLayout.Rules)),
        .. docsRoots.Select(root => LeaveOut + DocsLayout.SkillsPool(root)),
        $"{LeaveOut}**/README.md"
    ];

    /// <summary>Whether a path is one of the files.</summary>
    /// <param name="sources">The entries.</param>
    /// <param name="path">The repository-relative path.</param>
    internal static bool Holds(IReadOnlyList<string> sources, string path) =>
        sources.Any(source => source[0] != LeaveOut && Means(source, path))
        && !sources.Any(source => source[0] == LeaveOut && Means(source.TrimStart(LeaveOut), path));

    /// <summary>The files, in the order of the entries that name them.</summary>
    /// <param name="sources">The entries.</param>
    /// <param name="paths">The repository's files.</param>
    internal static IReadOnlyList<string> Select(IReadOnlyList<string> sources, IEnumerable<string> paths)
    {
        string[] held = [.. paths.Where(path => Holds(sources, path)).Order(StringComparer.Ordinal)];
        return [.. sources.SelectMany(source => held.Where(path => Means(source, path))).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The entries that name no file at all, which is most likely a typing error.</summary>
    /// <param name="sources">The entries.</param>
    /// <param name="paths">The repository's files.</param>
    internal static IReadOnlyList<string> WithoutFiles(IReadOnlyList<string> sources, IReadOnlyList<string> paths) =>
        [.. sources.Where(source => source[0] != LeaveOut && !paths.Any(path => Means(source, path)))];

    private static bool Means(string source, string path)
    {
        string name = source.Trim().TrimEnd('/');
        if (name.StartsWith("./", StringComparison.Ordinal))
            name = name[2..];
        return name.Contains('*', StringComparison.Ordinal)
            ? PathGlob.IsMatch(name, path)
            : string.Equals(name, path, StringComparison.Ordinal)
                || (path.StartsWith($"{name}/", StringComparison.Ordinal) && path.EndsWith(".md", StringComparison.OrdinalIgnoreCase));
    }
}
