using KyberWeave.Core.Docs.Validation;

namespace KyberWeave.Domain.Arbiter;

/// <summary>The task a lookup found, or null with the reason there was not exactly one match.</summary>
/// <param name="Match">The task and the plan it belongs to, or null when nothing matched.</param>
/// <param name="Reason">Why nothing was found; null when <paramref name="Match"/> is not null.</param>
public sealed record PlanTaskTargetLookup(PlanTaskTargetMatch? Match, string? Reason);
