namespace KyberWeave.Domain.Review.Skeptic;

/// <summary>How often the workers of skeptic reviews used one tool.</summary>
/// <param name="Tool">Its name.</param>
/// <param name="Calls">How many calls.</param>
/// <param name="Failed">How many of them gave no answer.</param>
/// <param name="Reviews">In how many reviews.</param>
public sealed record SkepticToolUse(string Tool, int Calls, int Failed, int Reviews);
