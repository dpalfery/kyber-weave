using KyberWeave.Contracts.Repositories;
using KyberWeave.Domain.Files;
using KyberWeave.Domain.Processes;

namespace KyberWeave.Application.Review.Tools;

/// <summary>Copies the files of a commit to a folder, without links. The repository, its files and its index stay as they are.</summary>
/// <param name="disk">Makes the folder.</param>
/// <param name="programs">Starts git.</param>
public sealed class CommitCopy(IWritableFileSystem disk, IProcessRunner programs)
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromMinutes(5);

    /// <summary>Copies the files.</summary>
    /// <param name="root">The repository root, or a folder in the repository to copy only that.</param>
    /// <param name="commit">The commit.</param>
    /// <param name="folder">Where the copy goes.</param>
    /// <param name="cancellationToken">Cancels the copying.</param>
    /// <returns>What went wrong, or null.</returns>
    internal async Task<string?> MakeAsync(string root, string commit, string folder, CancellationToken cancellationToken)
    {
        disk.CreateDirectory(folder);
        Dictionary<string, string> own = new(StringComparer.Ordinal) { ["GIT_INDEX_FILE"] = $"{folder}-index" };

        // Git writes a commit to a folder through an index, so it gets one of its own.
        (string? repository, string? problem) = await GitAsync(root, own, ["rev-parse", "--absolute-git-dir"], cancellationToken).ConfigureAwait(false);
        if (problem is null)
            (_, problem) = await GitAsync(root, own, ["read-tree", $"{commit}:./"], cancellationToken).ConfigureAwait(false);
        if (problem is null)
        {
            own["GIT_DIR"] = repository!;
            own["GIT_WORK_TREE"] = folder;
            (_, problem) = await GitAsync(folder, own, ["checkout-index", "--all", "--quiet"], cancellationToken).ConfigureAwait(false);
        }

        if (problem is null)
            RemoveLinks(folder);
        return problem;
    }

    // The copy of the changed code has no links either, and a tool would report the difference as new.
    private void RemoveLinks(string folder)
    {
        foreach (FileSystemEntry entry in disk.EnumerateEntries(folder).ToArray())
        {
            if (entry.IsLink)
                disk.DeleteTreeNoFollow(entry.Path);
            else if (entry.IsDirectory)
                RemoveLinks(entry.Path);
        }
    }

    private async Task<(string? Output, string? Problem)> GitAsync(
        string folder, IReadOnlyDictionary<string, string> variables, string[] arguments, CancellationToken cancellationToken)
    {
        ProcessRunResult result = await programs.RunAsync(
            new ProcessRunRequest
            {
                Program = "git",
                Arguments = arguments,
                WorkingDirectory = folder,
                AddedEnvironment = new Dictionary<string, string>(variables, StringComparer.Ordinal),
                Timeout = GitTimeout
            },
            cancellationToken).ConfigureAwait(false);
        return result is { ExitCode: 0, TimedOut: false }
            ? (result.StandardOutput.Trim(), null)
            : (null, $"git could not copy the files of the commit ({(result.TimedOut ? "it took too long" : result.StandardError.Trim())})");
    }
}
