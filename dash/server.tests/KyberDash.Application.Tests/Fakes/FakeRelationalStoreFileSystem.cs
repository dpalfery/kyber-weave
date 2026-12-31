using KyberDash.Data.Repositories;

namespace KyberDash.Application.Tests.Fakes;

/// <summary>
/// In-memory <see cref="IRelationalStoreFileSystem"/> that records what a store creates and deletes
/// without touching disk.
/// </summary>
public class FakeRelationalStoreFileSystem : IRelationalStoreFileSystem
{
    private readonly Dictionary<string, DateTime> existingFiles = new(StringComparer.Ordinal);
    private readonly List<string> createdDirectories = [];
    private readonly List<string> deletedFiles = [];
    private DateTime clock = DateTime.UnixEpoch;

    /// <summary>Full paths of the directories created, in order.</summary>
    public IReadOnlyList<string> CreatedDirectories => createdDirectories;

    /// <summary>Full paths of the files deleted, in order.</summary>
    public IReadOnlyList<string> DeletedFiles => deletedFiles;

    /// <summary>Creates a file system holding a database file and its write-ahead log and shared-memory files.</summary>
    /// <param name="databasePath">Database file path.</param>
    /// <returns>The seeded file system.</returns>
    public static FakeRelationalStoreFileSystem WithDatabaseSet(string databasePath)
    {
        FakeRelationalStoreFileSystem fileSystem = new();
        fileSystem.AddExistingFile(databasePath);
        fileSystem.AddExistingFile(databasePath + "-wal");
        fileSystem.AddExistingFile(databasePath + "-shm");
        return fileSystem;
    }

    /// <summary>Makes a file exist. A file that already does keeps its creation time.</summary>
    /// <param name="path">File path.</param>
    public void AddExistingFile(string path)
    {
        clock = clock.AddSeconds(1);
        _ = existingFiles.TryAdd(Path.GetFullPath(path), clock);
    }

    /// <inheritdoc />
    public bool FileExists(string path) => existingFiles.ContainsKey(Path.GetFullPath(path));

    /// <inheritdoc />
    public DateTime? FileCreatedAtUtc(string path) =>
        existingFiles.TryGetValue(Path.GetFullPath(path), out DateTime createdAt) ? createdAt : null;

    /// <inheritdoc />
    public void CreateDirectory(string path) => createdDirectories.Add(Path.GetFullPath(path));

    /// <inheritdoc />
    public void DeleteFile(string path)
    {
        string fullPath = Path.GetFullPath(path);
        deletedFiles.Add(fullPath);
        existingFiles.Remove(fullPath);
    }
}
