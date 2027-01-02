using KyberDash.Data.Collector;

namespace KyberDash.Contracts.Repositories;

/// <summary>The context sizes a local model server has its models loaded with right now.</summary>
/// <remarks>
/// Ingest asks once for each turn, on its one loop. An implementation keeps an answer for a while and bounds each call,
/// so that a slow server or a large batch does not hold ingest up.
/// </remarks>
public interface ILoadedModelSizes
{
    /// <summary>
    /// Returns the size <paramref name="modelId"/> is loaded with, or <see langword="null"/> when the server is off,
    /// the model is not loaded, or the turn is too far from now for the current size to say anything about it. Whatever
    /// the server does, it does not throw.
    /// </summary>
    /// <param name="modelId">Model name the turn carries.</param>
    /// <param name="usedAt">When the turn ended, or when it started if it has no end.</param>
    /// <returns>The loaded size with the server's own name for the field.</returns>
    /// <exception cref="ArgumentException"><paramref name="modelId"/> is empty or blank.</exception>
    CollectedContextWindow? Find(string modelId, DateTimeOffset usedAt);
}
