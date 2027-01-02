using System.Globalization;
using KyberWeave.Application.Review.Rules;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Has rules made from changed guidance, saves them, and holds the change against them in the same review.</summary>
/// <param name="guidance">Writes the assignments, and checks and saves the rules.</param>
/// <param name="changes">Reads the change.</param>
/// <param name="lister">Lists the repository's files.</param>
/// <param name="structure">Checks the change.</param>
public sealed class FreshRules(IGuidanceRuleMaker guidance, IReviewChangeReader changes, IRepositoryFileLister lister, StructureFacts structure)
{
    /// <summary>The assignments for the guidance that is new or changed since rules were made from it.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="config">An explicit configuration file, or null.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<IReadOnlyList<WrittenJob>> AskAsync(string root, string? config, CancellationToken cancellationToken)
    {
        IReadOnlyList<RuleAssignment> asked = await guidance.AssignmentsAsync(root, config, cancellationToken).ConfigureAwait(false);
        return
        [
            .. asked.Select((one, at) => new WrittenJob(
                new SkepticJob(string.Create(CultureInfo.InvariantCulture, $"rules{at + 1}"), SkepticPart.Rules, one.Files, one.Text.Length), one.Text))
        ];
    }

    /// <summary>Saves the rules and adds what they find.</summary>
    /// <param name="state">The review.</param>
    /// <param name="about">The guidance files the worker was given.</param>
    /// <param name="answer">What the worker wrote.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The review with the new findings, or why the rules were refused.</returns>
    internal async Task<(SkepticReviewState State, string? Refused)> UseAsync(
        SkepticReviewState state, IReadOnlyList<string> about, string answer, CancellationToken cancellationToken)
    {
        if (await guidance.AcceptAsync(state.Root, state.Request.Config, about, answer, cancellationToken).ConfigureAwait(false) is { } refused)
            return (state, refused);

        // The file with the rules is now part of the change, but this review wrote it, not the author.
        ReviewedChange read = await changes.ReadAsync(state.Root, state.Request.BaseRef ?? ConfigRegConfig.DefaultBaseBranch, cancellationToken).ConfigureAwait(false);
        ReviewedChange change = read with { Files = [.. read.Files.Where(file => file.Path != ReviewRuleSet.GeneratedFile)] };
        IReadOnlyList<string> files = await lister.ListAsync(state.Root, cancellationToken).ConfigureAwait(false);
        (_, List<SkepticFinding> findings, List<string> notes) =
            await structure.FindAsync(state.Root, files, change, commit: null, state.Request.Config, cancellationToken).ConfigureAwait(false);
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
                    .. state.Notes.Union(notes, StringComparer.Ordinal),
                    $"Rules were made from {FileNames.Short(about)}. Commit `{ReviewRuleSet.GeneratedFile}`, so that the new ones count from the next review on."
                ]
            },
            null);
    }
}
