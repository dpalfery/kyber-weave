using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Contracts.Services;

/// <summary>Loads the structure rules of a project.</summary>
public interface IReviewRuleSource
{
    /// <summary>Loads the rules from the files on disk, or as they were at a commit.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="commit">The commit to read them from, or null for the files on disk.</param>
    /// <param name="config">An explicit configuration file, or null for the project's own.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    Task<ReviewRuleSet> LoadAsync(string root, string? commit, string? config, CancellationToken cancellationToken = default);
}
