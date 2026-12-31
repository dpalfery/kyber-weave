namespace KyberWeave.Domain.Arbiter;

/// <summary>The outcome of probing for a local Ollama daemon.</summary>
/// <param name="Detected">True when a 0.35 or later daemon answered.</param>
/// <param name="Version">The version the daemon reported, or null when none did.</param>
public sealed record OllamaProbeResult(bool Detected, string? Version);
