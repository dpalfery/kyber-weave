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

    /// <summary>Loads each session's records, with their tool calls and tool definitions but without any content text.</summary>
    /// <param name="sessionKeys">Session keys to read.</param>
    /// <returns>The records, by session key.</returns>
    Dictionary<string, List<CollectedRecord>> QueryContentFreeRecordsBySession(IReadOnlyList<string> sessionKeys);

    /// <summary>
    /// Loads only what a session list figure uses of each session's records: the record row, its parent, model,
    /// token counts, and reported cost and totals. Everything else is left unset.
    /// </summary>
    /// <param name="sessionKeys">Session keys to read.</param>
    /// <returns>The records, by session key.</returns>
    Dictionary<string, List<CollectedRecord>> QueryListFigureRecordsBySession(IReadOnlyList<string> sessionKeys);

    /// <summary>
    /// Loads only what a report figure uses of each session's records: what a list figure uses, the source, and
    /// the names of the tools offered and called. Everything else is left unset.
    /// </summary>
    /// <param name="sessionKeys">Session keys to read.</param>
    /// <returns>The records, by session key.</returns>
    Dictionary<string, List<CollectedRecord>> QueryReportFigureRecordsBySession(IReadOnlyList<string> sessionKeys);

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
