namespace KyberWeave.Domain.Arbiter;

/// <summary>What <c>arbiter audit</c> found in the ledger and the decision log.</summary>
/// <param name="Findings">The findings counted, matching the warning and info diagnostics it added.</param>
/// <param name="EventCount">The ledger events read, in scope or not.</param>
/// <param name="Attestations">The attestations listed for information, in the order they are printed.</param>
/// <param name="ModelEvaluations">The decision-model answers behind the dispatches in scope.</param>
/// <param name="ImplementationDispatches">The dispatches in scope that went to implementation agents.</param>
public sealed record ArbiterAuditReport(
    int Findings,
    int EventCount,
    IReadOnlyList<string> Attestations,
    int ModelEvaluations,
    int ImplementationDispatches);
