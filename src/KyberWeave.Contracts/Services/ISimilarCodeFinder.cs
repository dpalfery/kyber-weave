using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Contracts.Services;

/// <summary>Finds methods elsewhere that look like one the change adds.</summary>
/// <remarks>It is a lead, not a finding: whether the two do the same job needs judgment.</remarks>
public interface ISimilarCodeFinder
{
    /// <summary>Compares the methods of the change with every other product method in the same language.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="files">The repository's files.</param>
    /// <param name="change">The change.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    IReadOnlyList<SimilarMethods> Find(string root, IReadOnlyList<string> files, ReviewedChange change, CancellationToken cancellationToken = default);
}
