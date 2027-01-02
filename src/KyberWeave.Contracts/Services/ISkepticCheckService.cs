using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Contracts.Services;

/// <summary>Writes the part of a skeptic review that needs no model.</summary>
public interface ISkepticCheckService
{
    /// <summary>Checks the change and reports what code alone can find.</summary>
    /// <param name="request">The options the command parsed.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    Task<ReviewCommandResult> RunAsync(SkepticRequest request, CancellationToken cancellationToken = default);
}
