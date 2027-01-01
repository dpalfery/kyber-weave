using KyberWeave.Contracts.Repositories;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Copies a repository without its history and without what git ignores, for work that must not touch the original.</summary>
internal static class RepositoryCopy
{
    /// <summary>Copies the listed files.</summary>
    /// <param name="disk">Reads and writes them.</param>
    /// <param name="root">The repository root.</param>
    /// <param name="files">The repository's files.</param>
    /// <param name="copy">The folder to copy them to.</param>
    internal static void Make(IWritableFileSystem disk, string root, IReadOnlyList<string> files, string copy)
    {
        foreach (string path in files)
        {
            string target = Path.Combine(copy, path);
            disk.CreateDirectory(Path.GetDirectoryName(target)!);
            disk.WriteAllBytes(target, disk.ReadAllBytes(Path.Combine(root, path)));
        }
    }
}
