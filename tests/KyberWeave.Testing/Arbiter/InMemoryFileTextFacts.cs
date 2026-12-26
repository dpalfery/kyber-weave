using KyberWeave.Core.Arbiter.Facts;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;

namespace KyberWeave.Tests.Arbiter;

/// <summary>Builds <see cref="FileTextFacts"/> over an in-memory file system, so a test needs no disk.</summary>
internal static class InMemoryFileTextFacts
{
    /// <summary>The excerpt reader over the repository file store, path resolver and environment of <paramref name="files"/>.</summary>
    /// <param name="files">The in-memory file system the repository lives in.</param>
    internal static FileTextFacts Create(InMemoryFileSystem files) =>
        new(
            new InMemoryRepositoryFileStore(files),
            new FakePathResolver(files),
            new FakeProcessEnvironment(
                currentDirectory: ArbiterTestRoots.Under("work"),
                isFileSystemCaseInsensitive: !files.CaseSensitive));

    /// <summary>Writes a repository file, creating its directory.</summary>
    /// <param name="files">The in-memory file system the repository lives in.</param>
    /// <param name="root">The repository root.</param>
    /// <param name="relativePath">The file's path under <paramref name="root"/>.</param>
    /// <param name="content">The file's text.</param>
    /// <returns><paramref name="relativePath"/>, the form a review comment cites.</returns>
    internal static string WriteRepoFile(InMemoryFileSystem files, string root, string relativePath, string content)
    {
        string full = Path.Combine(root, relativePath);
        files.CreateDirectory(Path.GetDirectoryName(full)!);
        files.WriteAllText(full, content);
        return relativePath;
    }
}
