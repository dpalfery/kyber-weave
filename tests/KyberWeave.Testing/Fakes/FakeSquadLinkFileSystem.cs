using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Tests.FileSystem;

namespace KyberWeave.Tests.Fakes;

/// <summary>
/// Remembers links without creating them, so a test needs no permission to link. Given a file system, deleting a tree
/// also deletes that tree's files there; without one, only the remembered links go.
/// </summary>
internal sealed class FakeSquadLinkFileSystem(InMemoryFileSystem? files = null) : ISquadLinkFileSystem
{
    private readonly Dictionary<string, string> _fileLinks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _folderLinks = new(StringComparer.Ordinal);

    /// <summary>The directories the code under test asked to delete, in order.</summary>
    public List<string> DeletedTrees { get; } = new();

    public void CreateFileLink(string linkPath, string targetPath)
    {
        _fileLinks[Normalize(linkPath)] = Normalize(targetPath);
    }

    public void CreateFolderLink(string linkPath, string targetPath)
    {
        _folderLinks[Normalize(linkPath)] = Normalize(targetPath);
    }

    public bool IsLink(string path)
    {
        string normalized = Normalize(path);
        return _fileLinks.ContainsKey(normalized) || _folderLinks.ContainsKey(normalized);
    }

    public bool IsLinkTo(string linkPath, string expectedTarget)
    {
        string normalizedLink = Normalize(linkPath);
        string normalizedExpected = Normalize(expectedTarget);

        if (_fileLinks.TryGetValue(normalizedLink, out string? actualTarget))
            return string.Equals(actualTarget, normalizedExpected, StringComparison.Ordinal);

        if (_folderLinks.TryGetValue(normalizedLink, out string? actualFolderTarget))
            return string.Equals(actualFolderTarget, normalizedExpected, StringComparison.Ordinal);

        return false;
    }

    public void DeleteTreeNoFollow(string directoryPath)
    {
        DeletedTrees.Add(directoryPath);
        string prefix = Normalize(directoryPath) + "/";
        List<string> fileKeysToRemove =
            _fileLinks.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        foreach (string key in fileKeysToRemove) _fileLinks.Remove(key);

        List<string> folderKeysToRemove =
            _folderLinks.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        foreach (string key in folderKeysToRemove) _folderLinks.Remove(key);

        if (files?.DirectoryExists(directoryPath) == true) files.DeleteTreeNoFollow(directoryPath);
    }

    private static string Normalize(string path)
    {
        return path.Replace('\\', '/').TrimEnd('/');
    }
}
