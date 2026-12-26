using KyberDash.Data.Collector.Sources;

namespace KyberDash.Data.Tests.Harnesses;

/// <summary>For a source that must never touch the file system: every call throws, failing the test.</summary>
internal sealed class ForbiddenHarnessFileSystem : IHarnessFileSystem
{
    public bool DirectoryExists(string path) => throw new NotSupportedException();

    public bool FileExists(string path) => throw new NotSupportedException();

    public IEnumerable<string> EnumerateFiles(string directoryPath, string searchPattern, bool recursive) =>
        throw new NotSupportedException();

    public IEnumerable<string> EnumerateDirectories(string directoryPath) => throw new NotSupportedException();

    public bool TryGetFileStats(string filePath, out long lengthBytes, out DateTimeOffset lastWriteUtc) =>
        throw new NotSupportedException();

    public string ReadAllText(string filePath) => throw new NotSupportedException();

    public string ReadAllText(string filePath, long maxBytes) => throw new NotSupportedException();

    public string GetFullPath(string path) => throw new NotSupportedException();
}
