using KyberWeave.Core.Review;

namespace KyberWeave.Contracts.Services;

/// <summary>Reports where a change breaks the project's own structure rules, without a model.</summary>
public interface IReviewRulesService
{
    /// <summary>Checks the repository the request names.</summary>
    /// <param name="request">The options the command parsed.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    Task<ReviewCommandResult> RunAsync(ReviewRulesRequest request, CancellationToken cancellationToken = default);
}
