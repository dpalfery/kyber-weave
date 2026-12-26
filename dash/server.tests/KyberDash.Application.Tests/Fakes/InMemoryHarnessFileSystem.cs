using System.Text;
using KyberDash.Data.Collector.Sources;

namespace KyberDash.Application.Tests.Fakes;

/// <summary>
/// Seeded in-memory <see cref="IHarnessFileSystem"/>: adding a file also creates its parent
/// directories. Use <see cref="FakeHarnessFileSystem"/> when no file should exist.
/// </summary>
public sealed class InMemoryHarnessFileSystem : IHarnessFileSystem
{
    private readonly Dictionary<string, (string Content, long LengthBytes, DateTimeOffset LastWriteUtc)> files = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Exception> readFailures = new(StringComparer.Ordinal);
    private readonly HashSet<string> hiddenStats = new(StringComparer.Ordinal);
    private readonly HashSet<string> directories = new(StringComparer.Ordinal);
    private readonly List<string> readPaths = [];

    /// <summary>Every path read so far, in order, including reads that failed.</summary>
    public IReadOnlyList<string> ReadPaths => readPaths;

    /// <summary>Adds or replaces a file and creates its parent directories.</summary>
    /// <param name="path">File path.</param>
    /// <param name="content">File text.</param>
    /// <param name="lastWriteUtc">Reported write time.</param>
    public void AddFile(string path, string content, DateTimeOffset lastWriteUtc)
    {
        string normalized = Path.GetFullPath(path);
        files[normalized] = (content, Encoding.UTF8.GetByteCount(content), lastWriteUtc);

        string? dir = Path.GetDirectoryName(normalized);
        while (!string.IsNullOrEmpty(dir))
        {
            _ = directories.Add(dir);
            dir = Path.GetDirectoryName(dir);
        }
    }

    /// <summary>Makes the file report <paramref name="lengthBytes"/> as its size while its content stays the same.</summary>
    /// <param name="path">Path of a file already added.</param>
    /// <param name="lengthBytes">Size to report.</param>
    public void ReportLength(string path, long lengthBytes)
    {
        string normalized = Path.GetFullPath(path);
        files[normalized] = files[normalized] with { LengthBytes = lengthBytes };
    }

    /// <summary>Makes reading <paramref name="path"/> throw while the file stays listed with its stats.</summary>
    /// <param name="path">File path.</param>
    /// <param name="exception">Exception to throw.</param>
    public void ThrowOnRead(string path, Exception exception) =>
        readFailures[Path.GetFullPath(path)] = exception;

    /// <summary>
    /// Makes <see cref="TryGetFileStats"/> and reads fail for <paramref name="path"/> while the file
    /// stays listed, as for a file removed or locked after it was enumerated.
    /// </summary>
    /// <param name="path">File path.</param>
    public void MakeUnreadable(string path)
    {
        _ = hiddenStats.Add(Path.GetFullPath(path));
        ThrowOnRead(path, new IOException("simulated unreadable file"));
    }

    /// <inheritdoc />
    public bool DirectoryExists(string path) => directories.Contains(Path.GetFullPath(path));

    /// <inheritdoc />
    public bool FileExists(string path) => files.ContainsKey(Path.GetFullPath(path));

    /// <inheritdoc />
    public IEnumerable<string> EnumerateFiles(string directoryPath, string searchPattern, bool recursive)
    {
        string root = Path.GetFullPath(directoryPath);
        return files.Keys
            .Where(file => IsUnder(file, root, recursive) && MatchesPattern(Path.GetFileName(file), searchPattern))
            .OrderBy(static file => file, StringComparer.Ordinal)
            .ToList();
    }

    /// <inheritdoc />
    public IEnumerable<string> EnumerateDirectories(string directoryPath)
    {
        string root = Path.GetFullPath(directoryPath);
        return directories
            .Where(directory => string.Equals(Path.GetDirectoryName(directory), root, StringComparison.Ordinal))
            .OrderBy(static directory => directory, StringComparer.Ordinal)
            .ToList();
    }

    /// <inheritdoc />
    public bool TryGetFileStats(string filePath, out long lengthBytes, out DateTimeOffset lastWriteUtc)
    {
        string normalized = Path.GetFullPath(filePath);
        if (!hiddenStats.Contains(normalized)
            && files.TryGetValue(normalized, out (string Content, long LengthBytes, DateTimeOffset LastWriteUtc) entry))
        {
            lengthBytes = entry.LengthBytes;
            lastWriteUtc = entry.LastWriteUtc;
            return true;
        }

        lengthBytes = 0;
        lastWriteUtc = default;
        return false;
    }

    /// <inheritdoc />
    public string ReadAllText(string filePath)
    {
        string normalized = Path.GetFullPath(filePath);
        readPaths.Add(normalized);
        if (readFailures.TryGetValue(normalized, out Exception? exception))
        {
            throw exception;
        }

        return files.TryGetValue(normalized, out (string Content, long LengthBytes, DateTimeOffset LastWriteUtc) entry)
            ? entry.Content
            : throw new FileNotFoundException("Fake file not found.", normalized);
    }

    /// <inheritdoc />
    public string ReadAllText(string filePath, long maxBytes) => RequireWithin(filePath, ReadAllText(filePath), maxBytes);

    /// <inheritdoc />
    public string GetFullPath(string path) => Path.GetFullPath(path);

    /// <summary>Returns the text when its UTF-8 size is within the limit, and throws as a bounded file read does otherwise.</summary>
    /// <param name="filePath">Path named in the exception.</param>
    /// <param name="text">File text.</param>
    /// <param name="maxBytes">Largest allowed size.</param>
    /// <returns><paramref name="text"/>.</returns>
    public static string RequireWithin(string filePath, string text, long maxBytes) =>
        Encoding.UTF8.GetByteCount(text) <= maxBytes
            ? text
            : throw new InvalidDataException($"'{filePath}' holds more than {maxBytes} bytes.");

    private static bool IsUnder(string file, string root, bool recursive)
    {
        string? parent = Path.GetDirectoryName(file);
        return parent is not null
            && (string.Equals(parent, root, StringComparison.Ordinal)
                || (recursive && parent.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)));
    }

    private static bool MatchesPattern(string fileName, string pattern)
    {
        if (string.Equals(pattern, "*", StringComparison.Ordinal))
        {
            return true;
        }

        if (pattern.StartsWith("*.", StringComparison.Ordinal))
        {
            return fileName.EndsWith(pattern[1..], StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(fileName, pattern, StringComparison.OrdinalIgnoreCase);
    }
}
