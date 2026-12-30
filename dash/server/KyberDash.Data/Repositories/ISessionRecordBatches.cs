using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Domain;

namespace KyberDash.Data.Repositories;

/// <summary>Loads what a figure needs for many sessions at once, in a fixed number of statements per batch of keys.</summary>
internal interface ISessionRecordBatches
{
    /// <summary>Loads the sessions with these keys, in storage order.</summary>
    /// <param name="keys">Distinct session keys.</param>
    /// <returns>The sessions found.</returns>
    IReadOnlyList<CollectedSession> QuerySessionsByKeys(IReadOnlyList<string> keys);

    /// <summary>Loads each session's records without any content text.</summary>
    /// <param name="sessionKeys">Session keys to read.</param>
    /// <param name="includeToolMetadata">Whether to load each record's tool call as well.</param>
    /// <returns>The records, by session key.</returns>
    Dictionary<string, List<CollectedRecord>> QueryContentFreeRecordsBySession(
        IReadOnlyList<string> sessionKeys,
        bool includeToolMetadata = false);

    /// <summary>Loads each session's stored turn entries.</summary>
    /// <param name="sessionKeys">Session keys to read.</param>
    /// <returns>The turns, by session key.</returns>
    Dictionary<string, IReadOnlyList<StoredSessionTurn>> QuerySessionTurnsBySession(IReadOnlyList<string> sessionKeys);

    /// <summary>Loads each session's ingest problems.</summary>
    /// <param name="sessionKeys">Session keys to read.</param>
    /// <returns>The problems, by session key.</returns>
    Dictionary<string, List<Problem>> QuerySessionIngestProblemsBySession(IReadOnlyList<string> sessionKeys);

    /// <summary>Loads one session's ingest problems.</summary>
    /// <param name="sessionKey">Session key to read.</param>
    /// <returns>The session's problems; empty when it has none.</returns>
    List<Problem> QuerySessionIngestProblems(string sessionKey);
}
