using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Contracts.Services;

/// <summary>Breaks the changed lines on purpose, one at a time and only in a copy, to see whether a test notices.</summary>
public interface IDeliberateMistakeRunner
{
    /// <summary>Makes the copy, plants the mistakes and runs the unit tests against each.</summary>
    /// <param name="root">The repository root. Nothing in it changes.</param>
    /// <param name="files">The repository's files.</param>
    /// <param name="change">The change.</param>
    /// <param name="untested">Changed lines that no test runs. A mistake there tells nothing new, so none is made.</param>
    /// <param name="settings">Which test projects must notice.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    Task<MistakeResult> RunAsync(
        string root,
        IReadOnlyList<string> files,
        ReviewedChange change,
        IReadOnlyList<LineRange> untested,
        ReviewSkeptic settings,
        CancellationToken cancellationToken = default);

    /// <summary>Makes only the mistakes that someone named, and runs the unit tests against each.</summary>
    /// <param name="root">The repository root. Nothing in it changes.</param>
    /// <param name="files">The repository's files.</param>
    /// <param name="change">The change.</param>
    /// <param name="asked">The mistakes. The first one has the number 1 in the result.</param>
    /// <param name="settings">Which test projects must notice.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    Task<MistakeResult> RunAskedAsync(
        string root,
        IReadOnlyList<string> files,
        ReviewedChange change,
        IReadOnlyList<AskedMistake> asked,
        ReviewSkeptic settings,
        CancellationToken cancellationToken = default);
}
