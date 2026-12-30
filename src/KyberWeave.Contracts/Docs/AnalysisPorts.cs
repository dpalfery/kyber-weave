using KyberWeave.Core.Configuration;
using KyberWeave.Core.Docs.Analysis.Embeddings;
using KyberWeave.Core.Docs.Analysis.Model;
using KyberWeave.Core.Docs.Analysis.Persistence;

namespace KyberWeave.Core.Docs.Analysis;

/// <summary>Infrastructure-neutral port for an optional embedding provider.</summary>
public interface IEmbeddingGenerator
{
    /// <summary>
    /// Stable identity of the provider configuration used as part of the vector cache key.
    /// Credentials must never contribute to this value.
    /// </summary>
    string GetProviderFingerprint(DocsAnalysisEmbeddingConfig config);

    /// <summary>
    /// Generates a vector for every input without blocking a thread.
    /// </summary>
    /// <param name="keys">The cache keys the vectors store under, in request order.</param>
    /// <param name="inputs">The texts to embed; input <c>i</c> stores under key <c>i</c>.</param>
    /// <param name="config">The endpoint, model, dimensions, batch size and timeout to send under.</param>
    /// <param name="cancellationToken">Cancels the in-flight endpoint calls.</param>
    /// <returns>The vectors in request order with the usage the endpoint reported.</returns>
    Task<EmbeddingGenerationResult> GenerateAsync(
        IReadOnlyCollection<EmbeddingCacheKey> keys,
        IReadOnlyCollection<string> inputs,
        DocsAnalysisEmbeddingConfig config,
        CancellationToken cancellationToken = default);
}

/// <summary>Infrastructure-neutral cache for reviewer verdicts and normalized vectors.</summary>
public interface IAnalysisPersistence
{
    bool IsAvailable { get; }

    IReadOnlyDictionary<string, PersistedClaim> LoadClaims(
        IReadOnlyCollection<string> claimIds);

    void SaveClaims(IReadOnlyCollection<PersistedClaim> claims);

    IReadOnlyDictionary<string, PersistedCandidateFingerprint> LoadCandidateFingerprints(
        IReadOnlyCollection<string> candidateIds);

    void SaveCandidateFingerprints(
        IReadOnlyCollection<PersistedCandidateFingerprint> candidates);

    IReadOnlyDictionary<string, AnalysisVerdict> LoadVerdicts(
        IReadOnlyCollection<string> candidateIds);

    void SaveVerdicts(IReadOnlyCollection<AnalysisVerdict> verdicts);

    /// <summary>
    /// Persists the current review evidence and its validated verdicts as one logical import.
    /// Stores with transactional support should override this operation; the default preserves
    /// compatibility with verdict-only adapters.
    /// </summary>
    void SaveReviewImport(
        IReadOnlyCollection<PersistedClaim> claims,
        IReadOnlyCollection<PersistedCandidateFingerprint> candidates,
        IReadOnlyCollection<AnalysisVerdict> verdicts);

    IReadOnlyDictionary<EmbeddingCacheKey, StoredEmbedding> LoadEmbeddings(
        IReadOnlyCollection<EmbeddingCacheKey> keys);

    void SaveEmbeddings(IReadOnlyCollection<StoredEmbedding> embeddings);
}
