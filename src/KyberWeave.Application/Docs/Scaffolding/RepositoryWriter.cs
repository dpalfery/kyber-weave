using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;

namespace KyberWeave.Core.Docs.Scaffolding;

/// <summary>Writes scaffolded files, refusing every path that lands outside the repository root.</summary>
/// <param name="files">Reads and writes the repository's files.</param>
/// <param name="paths">Resolves a relative path under the root.</param>
/// <param name="environment">Says whether the file system folds case.</param>
internal sealed class RepositoryWriter(IRepositoryFileStore files, IPathResolver paths, IProcessEnvironment environment)
{
    /// <summary>
    /// Resolves <paramref name="relativePath"/> under <paramref name="repoRoot"/>, refusing
    /// anything that lands outside it.
    /// </summary>
    /// <remarks>
    /// <see cref="Path.Combine(string, string)"/> returns its second argument outright when
    /// that argument is rooted, and <c>..</c> segments walk upward, so an unchecked
    /// operator-supplied path places files anywhere the process can reach.
    /// </remarks>
    internal string RequireContained(string repoRoot, string relativePath, string parameterName)
    {
        string absolute = paths.GetFullPath(
            Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)),
            repoRoot);

        string boundary = RepositoryBoundary.For(repoRoot, Path.DirectorySeparatorChar);
        if (!RepositoryBoundary.IsWithin(absolute, boundary, environment.IsFileSystemCaseInsensitive))
        {
            throw new ArgumentException(
                $"Refusing to write outside the repository root: '{relativePath}' resolves to '{absolute}'.",
                parameterName);
        }

        return absolute;
    }

    /// <summary>The containing folder of a file path, refusing a path that names none.</summary>
    internal static string RequireDirectoryName(string absolutePath) =>
        Path.GetDirectoryName(absolutePath)
            ?? throw new InvalidOperationException($"The path '{absolutePath}' has no containing folder.");

    /// <summary>Writes one file, leaving an existing one alone unless <paramref name="force"/> is set.</summary>
    internal ScaffoldedFile Write(string repoRoot, string relativePath, string content, bool force)
    {
        // Enforced per write as well as up front, so the invariant holds for every path
        // this type will ever emit, not only the ones routed through the docs root.
        string absolute = RequireContained(repoRoot, relativePath, nameof(relativePath));

        bool existed = files.FileExists(absolute);
        if (existed && !force)
            return new ScaffoldedFile(relativePath, ScaffoldOutcome.Skipped);

        files.CreateDirectory(RequireDirectoryName(absolute));
        files.WriteAllText(absolute, content);
        return new ScaffoldedFile(
            relativePath, existed ? ScaffoldOutcome.Updated : ScaffoldOutcome.Created);
    }
}
