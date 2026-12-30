using KyberWeave.Domain.Git;

namespace KyberWeave.Contracts.Repositories;

/// <summary>Names the working tree a directory belongs to and the git directory its sibling worktrees share.</summary>
public interface IGitWorktreeIdentity
{
    /// <summary>Asks git for the working tree's top level and the git directory its worktrees share.</summary>
    /// <param name="directory">A directory inside the working tree.</param>
    /// <param name="cancellationToken">Cancels the git child.</param>
    /// <returns>The worktree roots, or the reason git could not name them.</returns>
    Task<GitWorktreeRoots> TryRootsAsync(string directory, CancellationToken cancellationToken = default);
}
