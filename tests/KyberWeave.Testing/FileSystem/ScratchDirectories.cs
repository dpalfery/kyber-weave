using KyberWeave.Contracts.Repositories;

namespace KyberWeave.Tests.FileSystem;

/// <summary>The directories a contract suite created through the file systems under test, removed when it ends.</summary>
internal sealed class ScratchDirectories : IDisposable
{
    private readonly List<(IWritableFileSystem Files, string Path)> _created = [];

    /// <summary>Creates one empty directory and remembers it.</summary>
    /// <param name="files">The file system to create it in.</param>
    /// <param name="prefix">The directory-name prefix.</param>
    /// <returns>The new directory.</returns>
    public string Create(IWritableFileSystem files, string prefix)
    {
        string path = files.CreateTemporaryDirectory(prefix);
        _created.Add((files, path));
        return path;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach ((IWritableFileSystem files, string path) in _created)
        {
            try
            {
                files.DeleteTreeNoFollow(path);
            }
            // slopwatch-ignore: SW003 Best-effort test cleanup; a leftover sits under the system temp directory
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Best effort: a leftover sits under the system temporary directory.
            }
        }
    }
}
