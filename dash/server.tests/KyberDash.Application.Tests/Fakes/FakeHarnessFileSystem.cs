using KyberDash.Data.Collector.Sources;

namespace KyberDash.Application.Tests.Fakes;

/// <summary>
/// Empty in-memory <see cref="IHarnessFileSystem"/>: no directories or files exist. Sufficient for
/// ingestion call sites that never run discovery; tests that seed local sources use <see cref="InMemoryHarnessFileSystem"/>.
/// </summary>
public sealed class FakeHarnessFileSystem : IHarnessFileSystem
{
    /// <inheritdoc />
    public bool DirectoryExists(string path) => false;

    /// <inheritdoc />
    public bool FileExists(string path) => false;

    /// <inheritdoc />
    public IEnumerable<string> EnumerateFiles(string directoryPath, string searchPattern, bool recursive) => [];

    /// <inheritdoc />
    public IEnumerable<string> EnumerateDirectories(string directoryPath) => [];

    /// <inheritdoc />
    public bool TryGetFileStats(string filePath, out long lengthBytes, out DateTimeOffset lastWriteUtc)
    {
        lengthBytes = 0;
        lastWriteUtc = default;
        return false;
    }

    /// <inheritdoc />
    public string ReadAllText(string filePath) => throw new FileNotFoundException($"No such file: '{filePath}'.");

    /// <inheritdoc />
    public string ReadAllText(string filePath, long maxBytes) => ReadAllText(filePath);

    /// <inheritdoc />
    public string GetFullPath(string path) => Path.GetFullPath(path);
}
