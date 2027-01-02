using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.FileSystem;
using KyberWeave.Core.Processes;
using KyberWeave.Data.Processes;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Reads the change under review from git, with the files git does not track yet as new files.</summary>
/// <param name="changes">Lists what changed.</param>
/// <param name="programs">Starts git to read a file as it was at a commit.</param>
/// <param name="files">Reads the files git does not track.</param>
public sealed class ReviewChangeReader(IGitChangeReader changes, IProcessRunner programs, IFileSystem files) : IReviewChangeReader
{
    // A larger file nobody added to git is data or a build product, not something a person reviews line by line.
    private const long MaxUntrackedBytes = 2 * 1024 * 1024;

    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(60);

    /// <inheritdoc />
    public async Task<ReviewedChange> ReadAsync(string root, string baseRef, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseRef);

        string commit = changes.MergeBaseCommit(root, baseRef);
        if (commit.Length == 0)
            throw new InvalidOperationException($"'{baseRef}' and HEAD have no common commit");

        string patch = await changes.DiffMatchingSinceMergeBaseAsync(root, baseRef, ".", cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> all = changes.ResolveSince(root, commit);

        // A link can lead out of the repository, and what it leads to is no part of the change.
        List<ReviewChangedFile> changed =
        [
            .. UnifiedDiffParser.Parse(patch).Select(file => files.GetLinkTarget(Path.Combine(root, file.Path)) is null ? file : file with { Hunks = [] })
        ];

        // The old path of a moved file is gone. When a file stands there again, it is a new one.
        HashSet<string> known =
        [
            .. changed.Select(file => file.Path),
            .. changed.Select(file => file.OldPath).OfType<string>().Where(path => !files.FileExists(Path.Combine(root, path)))
        ];
        changed.AddRange(all.Where(path => !known.Contains(path)).Select(path => Untracked(root, path)));
        return new ReviewedChange(commit, [.. changed.OrderBy(file => file.Path, StringComparer.Ordinal)]);
    }

    /// <inheritdoc />
    public async Task<string?> ReadAtAsync(string root, string commit, string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // "./" makes the path relative to the folder git runs in, as every other path here is.
        ProcessResult result = await programs
            .RunAsync("git", ["show", $"{commit}:./{path}"], root, GitTimeout, maxOutputBytes: null, cancellationToken)
            .ConfigureAwait(false);
        return result.ExitCode == 0 ? result.StandardOutput : null;
    }

    private ReviewChangedFile Untracked(string root, string path)
    {
        string full = Path.Combine(root, path);
        string[] lines = [];
        try
        {
            if (files.GetLinkTarget(full) is null && files.GetLength(full) <= MaxUntrackedBytes)
            {
                string text = files.ReadAllText(full);
                if (text.Length > 0 && !text.Contains('\0', StringComparison.Ordinal))
                    lines = [.. text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n')];
            }
        }
        // slopwatch-ignore: SW003 a file that went away or cannot be read stays on the list of changed files, without lines to read
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            // The empty list of lines says it.
        }

        return new ReviewChangedFile(path, null, ReviewChangeKind.Added, lines.Length == 0 ? [] : [new ReviewChangeHunk(0, 1, [], lines)]);
    }
}
