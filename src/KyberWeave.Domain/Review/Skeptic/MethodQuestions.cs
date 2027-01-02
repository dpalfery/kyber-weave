namespace KyberWeave.Domain.Review.Skeptic;

/// <summary>What someone must answer about one changed method.</summary>
/// <param name="Path">The repository-relative file.</param>
/// <param name="Name">The method.</param>
/// <param name="First">Its first line.</param>
/// <param name="Last">Its last line.</param>
/// <param name="Letters">The questions, each by its letter.</param>
/// <param name="Hints">What code already knows that helps to answer them.</param>
public sealed record MethodQuestions(string Path, string Name, int First, int Last, string Letters, IReadOnlyList<string> Hints);
