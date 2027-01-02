using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Arbiter.Rules;
using KyberWeave.Core.Configuration;
namespace KyberWeave.Core.Review;

/// <summary>Whether a council gate would start for a changed set, using the same <c>applies-when</c> rules as the gate runner.</summary>
public static class ReviewGateApplicability
{
    private static readonly ArbiterRule GateSelectRule =
        ArbiterConfigDefaults.Product.Rules.Single(rule => rule.Id == ArbiterRuleIds.GateSelect);

    /// <summary>
    ///     The reason the gate does not apply, or null when it would start. A gate without
    ///     <c>applies-when</c> always applies; when <paramref name="changed"/> is null every gate applies.
    /// </summary>
    public static string? AppliesWhenReason(ReviewGate gate, IReadOnlyCollection<string>? changed)
    {
        ArgumentNullException.ThrowIfNull(gate);
        if (changed is null)
            return null;
        if (gate.AppliesWhen is null || gate.AppliesWhen.Paths.Count == 0)
            return null;

        ArbiterFactSet facts = new ArbiterFactSet()
            .With("gate.id", gate.Id, ArbiterFactLabel.Derived)
            .With("gate.applies-when.paths", gate.AppliesWhen.Paths.ToList(), ArbiterFactLabel.Derived)
            .With("review.changed-paths", changed.ToList(), ArbiterFactLabel.Derived);

        ArbiterOutcome outcome = RuleEngine.EvaluateStep0([GateSelectRule], facts, ArbiterTriggers.GateSelect);
        if (!string.Equals(outcome.CombinedEffect, RuleEffects.NotApplicable, StringComparison.Ordinal))
            return null;

        return $"no changed path matches applies-when paths [{string.Join(", ", gate.AppliesWhen.Paths)}]";
    }

    /// <summary>How many of the gates would execute processes, not only be admitted past include selection.</summary>
    public static int CountWouldExecute(IReadOnlyList<ReviewGate> gates, IReadOnlyCollection<string>? changed)
    {
        ArgumentNullException.ThrowIfNull(gates);
        if (changed is null)
            return gates.Count;

        int count = 0;
        foreach (ReviewGate gate in gates)
        {
            if (AppliesWhenReason(gate, changed) is null)
                count++;
        }

        return count;
    }
}
