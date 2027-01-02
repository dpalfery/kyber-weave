using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Domain.Git;
using KyberWeave.Domain.Processes;
using KyberWeave.Mcp;

namespace KyberWeave.Data.Docs.Mcp;

/// <summary>
/// Reads a checkout's identity: the branch and shared git directory from the working tree's own metadata, so the
/// provenance header costs no child process for them, and the short revision and dirty marker through git.
/// </summary>
/// <remarks>
/// Every file read goes through the file-system seam and every git call through the process seam. A missing git, a directory that is not a repository, or a failed command all yield <c>rev=unavailable</c> and
/// <c>dirty=unknown</c>, which are success paths for the header, never an invented value.
/// </remarks>
public sealed class GitCheckoutProbe(IFileSystem files, IProcessRunner process, IPathResolver paths) : IGitCheckoutProbe
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(5);

    /// <summary>The prefix git writes in <c>.git</c> when the checkout is a linked worktree.</summary>
    private const string GitDirPrefix = "gitdir:";

    /// <inheritdoc />
    public GitCheckoutLocation ReadLocation(string root)
    {
        string? gitDirectory = GitDirectoryFor(root);
        if (gitDirectory is null)
            return new GitCheckoutLocation(CorpusProvenance.Unavailable, CorpusProvenance.Unavailable);

        return new GitCheckoutLocation(ReadBranch(Path.Combine(gitDirectory, "HEAD")), CommonGitDirectory(gitDirectory));
    }

    /// <inheritdoc />
    public async Task<GitCheckoutRevision> ReadRevisionAsync(string root, CancellationToken cancellationToken = default)
    {
        string? revision = await RunGitAsync(root, ["rev-parse", "--short", "HEAD"], cancellationToken).ConfigureAwait(false);
        string? status = await RunGitAsync(root, ["status", "--porcelain", "--untracked-files=no"], cancellationToken).ConfigureAwait(false);
        string dirty = status is null
            ? "unknown"
            : status.Trim().Length == 0 ? "no" : "yes";
        return new GitCheckoutRevision(
            revision is null ? CorpusProvenance.Unavailable : CorpusProvenance.FirstLine(revision),
            dirty);
    }

    /// <inheritdoc />
    public long Fingerprint(string root)
    {
        string gitPath = Path.Combine(root, ".git");
        try
        {
            if (files.FileExists(gitPath))
            {
                long pointerStamp = (files.GetLastWriteTimeUtc(gitPath).Ticks * 31) + files.GetLength(gitPath);

                // Worktree / submodule indirection: the file itself notices a retarget.
                if (GitDirectoryFor(root) is not { } worktree) return 0;

                long linked = MixFile(pointerStamp, Path.Combine(worktree, "HEAD"));
                linked = MixFile(linked, Path.Combine(worktree, "index"));
                return MixRefs(linked, worktree);
            }

            if (!files.DirectoryExists(gitPath)) return 0;

            long stamp = 17;
            stamp = MixFile(stamp, Path.Combine(gitPath, "HEAD"));
            stamp = MixFile(stamp, Path.Combine(gitPath, "index"));
            return MixRefs(stamp, gitPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>
    /// The directory holding this checkout's own git metadata: <c>.git</c> itself in a normal
    /// checkout, or the worktree directory a linked worktree's <c>.git</c> file points at.
    /// </summary>
    private string? GitDirectoryFor(string root)
    {
        string dotGit = Path.Combine(root, ".git");
        if (files.DirectoryExists(dotGit)) return dotGit;
        if (!files.FileExists(dotGit)) return null;

        try
        {
            string pointer = files.ReadAllText(dotGit).Trim();
            if (!pointer.StartsWith(GitDirPrefix, StringComparison.Ordinal)) return null;

            string target = pointer[GitDirPrefix.Length..].Trim();
            return target.Length == 0 ? null : paths.GetFullPath(target, root);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// The git directory every worktree of this repository shares. A linked worktree's metadata
    /// directory carries a <c>commondir</c> file naming it; the main worktree is its own.
    /// </summary>
    private string CommonGitDirectory(string gitDirectory)
    {
        string pointer = Path.Combine(gitDirectory, "commondir");
        if (!files.FileExists(pointer)) return gitDirectory;

        try
        {
            string common = files.ReadAllText(pointer).Trim();
            return common.Length == 0 ? gitDirectory : paths.GetFullPath(common, gitDirectory);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or NotSupportedException)
        {
            return gitDirectory;
        }
    }

    /// <summary>The branch reported by <c>HEAD</c>, which is a ref name, a commit id when detached, or unavailable.</summary>
    private string ReadBranch(string headPath)
    {
        string head;
        try
        {
            if (!files.FileExists(headPath)) return CorpusProvenance.Unavailable;
            head = files.ReadAllText(headPath).Trim();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return CorpusProvenance.Unavailable;
        }

        const string localBranchPrefix = "ref: refs/heads/";
        const string refPrefix = "ref: refs/";

        if (head.StartsWith(localBranchPrefix, StringComparison.Ordinal))
            return head[localBranchPrefix.Length..];
        if (head.StartsWith(refPrefix, StringComparison.Ordinal))
            return head[refPrefix.Length..];

        // Anything left is a commit id: the checkout is detached, which is a real answer.
        return head.Length == 0 ? CorpusProvenance.Unavailable : CorpusProvenance.Detached;
    }

    /// <summary>
    /// Mixes the files that hold the tip a symbolic <c>HEAD</c> names: the loose ref and
    /// <c>packed-refs</c> under the git directory the repository's worktrees share. A commit, merge,
    /// <c>update-ref</c> or <c>pack-refs</c> moves one of them without touching this checkout's
    /// <c>HEAD</c>, which only names the branch.
    /// </summary>
    private long MixRefs(long stamp, string gitDirectory)
    {
        string? name = SymbolicRefName(Path.Combine(gitDirectory, "HEAD"));
        if (name is null) return stamp;

        string common = CommonGitDirectory(gitDirectory);
        stamp = MixFile(stamp, Path.Combine(common, name));
        return MixFile(stamp, Path.Combine(common, "packed-refs"));
    }

    /// <summary>The ref a symbolic <c>HEAD</c> names, or <c>null</c> when it is detached or unreadable.</summary>
    private string? SymbolicRefName(string headPath)
    {
        if (!files.FileExists(headPath)) return null;

        const string refPrefix = "ref:";
        string head = files.ReadAllText(headPath).Trim();
        return head.StartsWith(refPrefix, StringComparison.Ordinal)
            ? head[refPrefix.Length..].Trim()
            : null;
    }

    private long MixFile(long stamp, string path)
    {
        if (!files.FileExists(path)) return stamp;
        stamp = (stamp * 31) + files.GetLastWriteTimeUtc(path).Ticks;
        stamp = (stamp * 31) + files.GetLength(path);
        return stamp;
    }

    private async Task<string?> RunGitAsync(
        string root,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        ProcessRunRequest request = new()
        {
            Program = "git",
            Arguments = ["-c", "core.fsmonitor=false", .. arguments],
            WorkingDirectory = root,
            Timeout = GitTimeout,
            StandardInput = string.Empty,
        };

        try
        {
            ProcessRunResult result = await process.RunAsync(request, cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0 && !result.TimedOut ? result.StandardOutput : null;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception
            or FileNotFoundException
            or DirectoryNotFoundException
            or InvalidOperationException)
        {
            return null;
        }
    }
}
