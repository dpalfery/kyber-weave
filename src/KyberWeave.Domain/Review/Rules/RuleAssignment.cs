namespace KyberWeave.Domain.Review.Rules;

/// <summary>What a worker is asked that makes rules from guidance.</summary>
/// <param name="Files">The guidance files it is about.</param>
/// <param name="Text">The assignment.</param>
public sealed record RuleAssignment(IReadOnlyList<string> Files, string Text);
