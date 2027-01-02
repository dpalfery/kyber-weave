using System.Globalization;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Breaks the change on purpose after its tests passed, for the receipt.</summary>
/// <param name="changes">Reads the change.</param>
/// <param name="lister">Lists the repository's files.</param>
/// <param name="untested">Finds the changed lines no test ran, where a mistake would tell nothing new.</param>
/// <param name="mistakes">Makes the mistakes, in a copy.</param>
/// <remarks>This belongs to the test run and not to the review: a review never runs the code it reads.</remarks>
public sealed class MistakeProofs(
    IReviewChangeReader changes, IRepositoryFileLister lister, IUntestedLineFinder untested, IDeliberateMistakeRunner mistakes)
{
    /// <summary>Makes the mistakes, and says in one line what came of it.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="baseRef">The branch the change goes to.</param>
    /// <param name="settings">The settings of the review.</param>
    /// <param name="testedAt">When the tests started, which tells their coverage report from an older one.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<(MistakeProof? Proof, string Line)> RunAsync(
        string root, string baseRef, ReviewSkeptic settings, DateTimeOffset testedAt, CancellationToken cancellationToken)
    {
        ReviewedChange change;
        try
        {
            change = await changes.ReadAsync(root, baseRef, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            return (null, $"NO MISTAKES — the change since '{baseRef}' could not be read ({ex.Message}).");
        }

        IReadOnlyList<string> files = await lister.ListAsync(root, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<LineRange> never = settings.Coverage ? untested.Find(root, change, testedAt).Lines : [];
        MistakeResult result = await mistakes.RunAsync(root, files, change, never, settings, cancellationToken).ConfigureAwait(false);
        return (new MistakeProof(change.BaseCommit, result), $"MISTAKES — {Describe(result)}");
    }

    /// <summary>What came of it, in one sentence.</summary>
    /// <param name="result">The result.</param>
    internal static string Describe(MistakeResult result) => result.Tried == 0
        ? "No mistake could be tried on purpose in this change."
        : string.Create(
            CultureInfo.InvariantCulture,
            $"The tests noticed {result.Tried - result.Unnoticed.Count} of {result.Tried} mistakes made on purpose.{(result.NotTried > 0 ? $" {result.NotTried} more were not tried to the end." : string.Empty)}");
}
