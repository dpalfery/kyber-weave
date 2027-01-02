using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Contracts.Services;

/// <summary>Runs a skeptic review in steps. Between two steps someone starts the workers it asks for.</summary>
public interface ISkepticReviewService
{
    /// <summary>Runs every check that needs no judgment, and writes the first assignments.</summary>
    /// <param name="request">What to review, and what was asked for.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>A <c>start:</c> line for each worker and the command that comes next, or a report that says why nothing was reviewed.</returns>
    Task<ReviewCommandResult> StartAsync(SkepticStartRequest request, CancellationToken cancellationToken = default);

    /// <summary>Reads the answers of the workers and decides what comes next.</summary>
    /// <param name="work">The folder of the review, as the last step printed it.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>More <c>start:</c> or <c>again:</c> lines, or the report.</returns>
    Task<ReviewCommandResult> NextAsync(string work, CancellationToken cancellationToken = default);
}
