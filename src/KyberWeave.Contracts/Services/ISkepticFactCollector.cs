using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Contracts.Services;

/// <summary>Finds everything about a change that code can find, before a model reads it.</summary>
public interface ISkepticFactCollector
{
    /// <summary>Runs every check that the settings ask for.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="request">The options the command parsed.</param>
    /// <param name="needsTestProof">Whether to stop before the slow checks when nothing proves that the tests passed.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    Task<SkepticFactsResult> CollectAsync(string root, SkepticRequest request, bool needsTestProof, CancellationToken cancellationToken = default);
}
