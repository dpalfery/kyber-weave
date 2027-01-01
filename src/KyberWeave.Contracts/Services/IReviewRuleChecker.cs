using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Contracts.Services;

/// <summary>Checks the files of a repository against the project's own structure rules, without a model.</summary>
public interface IReviewRuleChecker
{
    /// <summary>Checks every listed file against every rule that covers it.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="files">The repository-relative files of the whole repository.</param>
    /// <param name="rules">The rules, already validated.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    Task<ReviewRuleResult> CheckAsync(
        string root,
        IReadOnlyList<string> files,
        IReadOnlyList<ReviewRule> rules,
        CancellationToken cancellationToken = default);
}
