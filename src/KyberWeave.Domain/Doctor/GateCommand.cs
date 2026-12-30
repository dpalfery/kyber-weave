namespace KyberWeave.Domain.Doctor;

/// <summary>One command the repository's review gates start, as the doctor checks it.</summary>
/// <param name="GateId">The gate that starts it.</param>
/// <param name="Os"><c>windows</c> or <c>unix</c> when the gate runs only there; null for everywhere.</param>
/// <param name="Run">The program and its arguments.</param>
/// <param name="WorkingDirectory">Repository-relative directory the gate runs in; null means the repository root.</param>
public sealed record GateCommand(string GateId, string? Os, IReadOnlyList<string> Run, string? WorkingDirectory = null);
