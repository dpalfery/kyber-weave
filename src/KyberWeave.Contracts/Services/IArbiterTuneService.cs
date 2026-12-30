using KyberWeave.Core.Diagnostics;
using KyberWeave.Domain.Arbiter;

namespace KyberWeave.Contracts.Services;

/// <summary>Scores the step-1 answers in the decision log, read-only, so a threshold can be chosen from evidence.</summary>
public interface IArbiterTuneService
{
    /// <summary>
    /// Reads <c>decisions.jsonl</c> and <c>ledger.jsonl</c> under <c>artifacts/arbiter/</c> and tallies the step-1
    /// answers per rule. Fails closed: an unreadable log, or one holding a line that is not a complete record, is an
    /// error finding rather than an empty tally.
    /// </summary>
    /// <param name="repositoryPath">The repository whose log is read.</param>
    /// <param name="thresholds">The candidate thresholds whose flips are counted.</param>
    /// <param name="onlyRule">The one rule id to tally, or null for every rule.</param>
    /// <param name="report">Receives the findings.</param>
    /// <returns>The tally, or null when the log cannot be read whole; the findings say why.</returns>
    ArbiterTuneReport? Score(string repositoryPath, IReadOnlyList<double> thresholds, string? onlyRule, DiagnosticReport report);

    /// <summary>
    /// The same tally without blocking a thread: the repository root and the arbiter state directory are
    /// resolved while git runs, and the resolution is awaited rather than waited on.
    /// </summary>
    /// <param name="repositoryPath">The repository whose log is read.</param>
    /// <param name="thresholds">The candidate thresholds whose flips are counted.</param>
    /// <param name="onlyRule">The one rule id to tally, or null for every rule.</param>
    /// <param name="report">Receives the findings.</param>
    /// <param name="cancellationToken">Cancels the git run and kills the process tree.</param>
    /// <returns>The tally, or null when the log cannot be read whole; the findings say why.</returns>
    Task<ArbiterTuneReport?> ScoreAsync(
        string repositoryPath,
        IReadOnlyList<double> thresholds,
        string? onlyRule,
        DiagnosticReport report,
        CancellationToken cancellationToken = default);
}
