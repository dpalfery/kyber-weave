using KyberDash.Contracts.Services;

namespace KyberDash.Application.Tests.Fakes;

/// <summary>In-memory <see cref="ICaptureFileSystem"/> for Factory plugin install tests.</summary>
internal sealed class InMemoryCaptureFileSystem : ICaptureFileSystem
{
    private readonly Dictionary<string, string> files = new(StringComparer.Ordinal);
    private readonly HashSet<string> directories = new(StringComparer.Ordinal);
    private readonly HashSet<string> unreadable = new(StringComparer.Ordinal);
    /// <summary>How many upcoming writes still throw.</summary>
    public int RemainingWriteFailures { get; set; }

    /// <summary>Successful writes allowed before later writes throw. Negative means unused.</summary>
    public int SuccessfulWritesBeforeFailure { get; set; } = -1;

    /// <summary>When <see langword="true"/>, every write throws.</summary>
    public bool FailWrites { get; set; }

    /// <summary>Paths written so far, in order.</summary>
    public List<string> WrittenPaths { get; } = [];

    /// <summary>Makes later reads of <paramref name="path"/> fail.</summary>
    /// <param name="path">File path.</param>
    public void MakeUnreadable(string path) => unreadable.Add(Normalize(path));

    /// <inheritdoc />
    public bool FileExists(string path) => files.ContainsKey(Normalize(path));

    /// <inheritdoc />
    public bool DirectoryExists(string path) => directories.Contains(Normalize(path));

    /// <inheritdoc />
    public bool TryReadAllText(string path, out string content)
    {
        string normalized = Normalize(path);
        if (unreadable.Contains(normalized) || !files.TryGetValue(normalized, out string? stored))
        {
            content = string.Empty;
            return false;
        }

        content = stored;
        return true;
    }

    /// <inheritdoc />
    public void CreateDirectory(string path)
    {
        string? current = Normalize(path);
        while (!string.IsNullOrEmpty(current))
        {
            _ = directories.Add(current);
            current = Path.GetDirectoryName(current);
        }
    }

    /// <inheritdoc />
    public void WriteAllText(string path, string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (FailWrites || RemainingWriteFailures > 0 || SuccessfulWritesBeforeFailure == 0)
        {
            if (RemainingWriteFailures > 0)
                RemainingWriteFailures--;
            throw new IOException("simulated write failure");
        }

        if (SuccessfulWritesBeforeFailure > 0)
            SuccessfulWritesBeforeFailure--;

        string normalized = Normalize(path);
        string? parent = Path.GetDirectoryName(normalized);
        if (!string.IsNullOrEmpty(parent))
            CreateDirectory(parent);

        files[normalized] = content;
        WrittenPaths.Add(normalized);
    }

    /// <inheritdoc />
    public void DeleteFile(string path) => files.Remove(Normalize(path));

    /// <summary>Adds a file without recording it as an installer write.</summary>
    /// <param name="path">File path.</param>
    /// <param name="content">File text.</param>
    public void Seed(string path, string content)
    {
        string normalized = Normalize(path);
        string? parent = Path.GetDirectoryName(normalized);
        if (!string.IsNullOrEmpty(parent))
            CreateDirectory(parent);
        files[normalized] = content;
    }

    /// <summary>Returns every stored path.</summary>
    public IReadOnlyCollection<string> Paths => files.Keys;

    /// <summary>Reads a seeded or written file for assertions.</summary>
    /// <param name="path">File path.</param>
    public string ReadAllText(string path) =>
        TryReadAllText(path, out string content)
            ? content
            : throw new FileNotFoundException($"No such file: '{path}'.");

    private static string Normalize(string path) => Path.GetFullPath(path);
}
