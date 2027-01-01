using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Contracts.Repositories;

/// <summary>Reads what the code index knows about the source files in languages this product has no parser for.</summary>
public interface ISourceIndex
{
    /// <summary>Reads the index of one checkout. It never builds or updates the index.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>What the index recorded, or the reason it could not be read.</returns>
    Task<SourceIndexReading> ReadAsync(string root, CancellationToken cancellationToken = default);
}
