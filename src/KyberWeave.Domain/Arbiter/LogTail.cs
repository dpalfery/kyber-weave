namespace KyberWeave.Domain.Arbiter;

/// <summary>What one windowed read of an append-only log found, and what it could not show.</summary>
/// <param name="Lines">The whole lines in the window, in file order.</param>
/// <param name="Truncated">Whether the log was longer than the window, so older lines were not read.</param>
/// <param name="Unreadable">Why a log that exists could not be read; null when it was read or is absent.</param>
public readonly record struct LogTail(IReadOnlyList<string> Lines, bool Truncated, string? Unreadable);
