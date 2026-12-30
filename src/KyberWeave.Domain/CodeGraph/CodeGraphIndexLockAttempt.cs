namespace KyberWeave.Domain.CodeGraph;

/// <summary>The outcome of trying to take the CodeGraph index lock.</summary>
/// <param name="Lock">The held lock, released when disposed; null when it was not taken.</param>
/// <param name="Failure">
/// Null when another run holds the lock, and the reason when the lock path itself cannot be used.
/// </param>
public sealed record CodeGraphIndexLockAttempt(IDisposable? Lock, string? Failure);
