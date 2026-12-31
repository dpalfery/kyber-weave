namespace KyberWeave.Domain.Arbiter;

/// <summary>The outcome of one arbiter hook refresh over the registered projects.</summary>
/// <param name="Refreshed">Projects whose hooks were re-rendered.</param>
/// <param name="Failed">Projects whose refresh was attempted and failed.</param>
public readonly record struct ArbiterHookRefreshResult(int Refreshed, int Failed);
