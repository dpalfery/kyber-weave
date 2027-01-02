using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Contracts.Services;

/// <summary>Tells exactly which code a repository holds.</summary>
public interface ICodeFingerprinter
{
    /// <summary>Reads every file git does not ignore.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    Task<CodeFingerprint> ReadAsync(string root, CancellationToken cancellationToken = default);
}
