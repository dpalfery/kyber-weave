namespace KyberWeave.Domain.Review.Evidence;

/// <summary>Code that is often wrong, and that only a reader can judge.</summary>
/// <param name="Line">The line.</param>
/// <param name="Letter">The question it raises.</param>
/// <param name="What">What stands there.</param>
public sealed record Suspicion(int Line, char Letter, string What);
