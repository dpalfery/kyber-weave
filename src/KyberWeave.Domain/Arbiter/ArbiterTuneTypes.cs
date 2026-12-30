using KyberWeave.Core.Arbiter.Facts;

namespace KyberWeave.Domain.Arbiter;

/// <summary>One step-1 answer kept with the threshold it was judged by and the return it pairs with.</summary>
/// <param name="DecisionId">The decision that recorded the answer.</param>
/// <param name="Confidence">The answer's confidence, a finite number between 0 and 1.</param>
/// <param name="Threshold">The threshold the answer was judged by, or null when the decision recorded none.</param>
/// <param name="Shadow">Whether the answer was recorded as a shadow answer rather than enforced.</param>
/// <param name="Model">The <c>delegate.model</c> answer's model row, when the decision carries one.</param>
/// <param name="Result">The paired return's <c>RESULT</c>, when the ledger has one.</param>
public sealed record ArbiterTuneSample(
    string DecisionId,
    double Confidence,
    double? Threshold,
    bool Shadow,
    ArbiterModelBlock? Model,
    string? Result);

/// <summary>How many answers would change side at one candidate threshold.</summary>
/// <param name="Threshold">The candidate threshold.</param>
/// <param name="Changed">The answers whose side the candidate would flip.</param>
public sealed record ArbiterTuneThreshold(double Threshold, int Changed);

/// <summary>One rule's scored answers: the counts, the histogram and the samples behind them.</summary>
/// <param name="Id">The rule id.</param>
/// <param name="Scored">The answers the tally could place.</param>
/// <param name="Shadow">The scored answers recorded as shadow.</param>
/// <param name="Enforced">The scored answers that were enforced.</param>
/// <param name="Unreadable">The answers whose confidence was not a finite number between 0 and 1.</param>
/// <param name="Histogram">One bin per tenth of the confidence interval, low to high.</param>
/// <param name="Thresholds">The flips at each candidate threshold, in the order the candidates were given.</param>
/// <param name="Samples">The scored answers, in decision-log order.</param>
public sealed record ArbiterTuneRule(
    string Id,
    int Scored,
    int Shadow,
    int Enforced,
    int Unreadable,
    IReadOnlyList<int> Histogram,
    IReadOnlyList<ArbiterTuneThreshold> Thresholds,
    IReadOnlyList<ArbiterTuneSample> Samples);

/// <summary>What the decision log and the ledger say about the scored answers.</summary>
/// <param name="Rules">One entry per rule with a scored answer, ordered by rule id.</param>
/// <param name="TruncationNote">The note to print when the log window was truncated, or null.</param>
public sealed record ArbiterTuneReport(IReadOnlyList<ArbiterTuneRule> Rules, string? TruncationNote);
