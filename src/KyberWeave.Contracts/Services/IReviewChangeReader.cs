using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Contracts.Services;

/// <summary>Reads the change under review, and files as they were before it.</summary>
public interface IReviewChangeReader
{
    /// <summary>Everything that changed since <paramref name="baseRef"/> and <c>HEAD</c> parted, uncommitted and untracked files included.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="baseRef">The branch the change goes to.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <exception cref="InvalidOperationException">git could not say what changed.</exception>
    Task<ReviewedChange> ReadAsync(string root, string baseRef, CancellationToken cancellationToken = default);

    /// <summary>The text of a file at a commit, or null when the commit does not have it.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="commit">The commit.</param>
    /// <param name="path">The repository-relative path.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    Task<string?> ReadAtAsync(string root, string commit, string path, CancellationToken cancellationToken = default);
}
