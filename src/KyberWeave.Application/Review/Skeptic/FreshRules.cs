using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Saves the rules a worker made from changed review guidance, and holds the change against them in the same review.</summary>
/// <param name="guidance">Checks and saves the rules.</param>
/// <param name="changes">Reads the change.</param>
/// <param name="lister">Lists the repository's files.</param>
/// <param name="structure">Checks the change.</param>
public sealed class FreshRules(IGuidanceRuleMaker guidance, IReviewChangeReader changes, IRepositoryFileLister lister, StructureFacts structure)
{
    /// <summary>Saves the rules and adds what they find.</summary>
    /// <param name="state">The review.</param>
    /// <param name="answer">What the worker wrote.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The review with the new findings, or why the rules were refused.</returns>
    internal async Task<(SkepticReviewState State, string? Refused)> UseAsync(SkepticReviewState state, string answer, CancellationToken cancellationToken)
    {
        if (guidance.Accept(state.Root, answer) is { } refused)
            return (state, refused);

        // The file with the rules is now part of the change, but this review wrote it, not the author.
        ReviewedChange read = await changes.ReadAsync(state.Root, state.Request.BaseRef ?? ConfigRegConfig.DefaultBaseBranch, cancellationToken).ConfigureAwait(false);
        ReviewedChange change = read with { Files = [.. read.Files.Where(file => file.Path != ReviewRuleSet.GeneratedFile)] };
        IReadOnlyList<string> files = await lister.ListAsync(state.Root, cancellationToken).ConfigureAwait(false);
        (_, List<SkepticFinding> findings, List<string> notes) =
            await structure.FindAsync(state.Root, files, change, commit: null, cancellationToken).ConfigureAwait(false);
        return (
            state with
            {
                Findings =
                [
                    .. findings.Where(finding => finding.Severity <= state.Settings.MinimumSeverity),
                    .. state.Findings.Where(finding => finding.Kind != SkepticKind.Structure)
                ],
                Notes =
                [
                    .. state.Notes,
                    $"New rules were made from `{ReviewRuleSet.GuidanceFile}`. Commit `{ReviewRuleSet.GeneratedFile}`, so that they count from the next review on.",
                    .. notes.Except(state.Notes, StringComparer.Ordinal)
                ]
            },
            null);
    }
}
