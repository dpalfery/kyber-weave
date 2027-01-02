using System.Text.Json;
using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Tools;

/// <summary>Keeps what each tool reported about the commit a change starts from, so that the next review of the change need not ask again.</summary>
/// <param name="disk">Holds one file for each tool.</param>
public sealed class KeptToolResults(IWritableFileSystem disk)
{
    /// <summary>What is known about a commit, or null when the tool, its command or its version is another one.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="tool">The tool.</param>
    /// <param name="commit">The commit.</param>
    /// <param name="version">The name and version the tool gives itself today.</param>
    internal ToolReading? Find(string root, ReviewTool tool, string commit, string version)
    {
        try
        {
            string path = PathOf(root, tool);
            return disk.FileExists(path)
                && JsonSerializer.Deserialize<Kept>(disk.ReadAllText(path)) is { Reading: { Results: not null } reading } kept
                && kept.Commit == commit && reading.Tool == version && (kept.Command ?? []).SequenceEqual(tool.Run, StringComparer.Ordinal)
                    ? reading
                    : null;
        }
        catch (Exception ex) when (ex is JsonException || FileFailure.Is(ex))
        {
            return null;
        }
    }

    /// <summary>Keeps a reading, in place of the one before.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="tool">The tool.</param>
    /// <param name="commit">The commit.</param>
    /// <param name="reading">What the tool reported about it.</param>
    internal void Keep(string root, ReviewTool tool, string commit, ToolReading reading)
    {
        SkepticWorkFolder.KeepCacheOutOfGit(disk, root);
        string path = PathOf(root, tool);
        disk.CreateDirectory(Path.GetDirectoryName(path)!);
        disk.WriteAllTextAtomic(path, JsonSerializer.Serialize(new Kept(commit, tool.Run, reading)));
    }

    private static string PathOf(string root, ReviewTool tool) => Path.Combine(root, UserStatePaths.AnalysisToolsRelativeDirectory, $"{tool.Id}.json");

    private sealed record Kept(string? Commit, IReadOnlyList<string>? Command, ToolReading? Reading);
}
