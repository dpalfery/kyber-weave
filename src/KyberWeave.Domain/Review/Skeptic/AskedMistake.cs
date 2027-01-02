namespace KyberWeave.Domain.Review.Skeptic;

/// <summary>A mistake that a worker named, to find out whether a test notices it.</summary>
/// <param name="Path">The repository-relative file.</param>
/// <param name="Line">The line of the code.</param>
/// <param name="Old">The code as it is.</param>
/// <param name="New">The code with the mistake. Empty when the mistake is to leave the code out.</param>
public sealed record AskedMistake(string Path, int Line, string Old, string New);
