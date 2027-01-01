using KyberDash.Data.Collector;

namespace KyberDash.Contracts.Repositories;

/// <summary>The context sizes a local model server has its models loaded with right now.</summary>
public interface ILoadedModelSizes
{
    /// <summary>
    /// Returns the size <paramref name="modelId"/> is loaded with, or <see langword="null"/> when the server is off,
    /// the model is not loaded, or the turn is too old for the current size to say anything about it. Never throws for
    /// a server that fails.
    /// </summary>
    /// <param name="modelId">Model name the turn carries.</param>
    /// <param name="usedAt">When the turn ended.</param>
    /// <returns>The loaded size with the server's own name for the field.</returns>
    CollectedContextWindow? Find(string modelId, DateTimeOffset usedAt);
}
