using KyberDash.Domain;

namespace KyberDash.Application;

/// <summary>What one session adds to its harness's token and tool totals.</summary>
/// <param name="Input">Combined input tokens.</param>
/// <param name="CacheRead">Cache-read tokens.</param>
/// <param name="OfferedTools">Number of distinct tools offered.</param>
/// <param name="InvokedOfferedTools">Number of those tools the session invoked.</param>
internal sealed record SessionTotals(long Input, long CacheRead, int OfferedTools, int InvokedOfferedTools);

/// <summary>
/// Keeps each session's totals between projection passes, so an update reads the records of the sessions
/// that changed and no others.
/// </summary>
/// <remarks>
/// The kept totals stand for one watermark. A pass that did not start from that watermark, because another
/// process ran a pass or a pass here was never noted, empties the cache instead of trusting it. Sessions a
/// pass deferred are never kept: another process can rebuild them without moving the watermark.
/// </remarks>
internal sealed class SessionTotalsCache
{
    private readonly Dictionary<string, SessionTotals> totalsBySession = new(StringComparer.Ordinal);
    private HashSet<string> deferredSessions = new(StringComparer.Ordinal);
    private ProjectionWatermark? watermark;

    /// <summary>Moves the cache past one pass, dropping every session the pass may have changed.</summary>
    /// <param name="scope">What the pass covered.</param>
    /// <param name="deferredKeys">Sessions the pass left for a later one.</param>
    public void Advance(ProjectionPassScope scope, IReadOnlyList<string> deferredKeys)
    {
        if (scope.Since is null || scope.Since != watermark)
        {
            totalsBySession.Clear();
        }

        deferredSessions = new HashSet<string>(deferredKeys, StringComparer.Ordinal);
        foreach (string key in scope.ChangedKeys.Concat(deferredKeys))
        {
            totalsBySession.Remove(key);
        }

        watermark = scope.Through;
    }

    /// <summary>Returns the totals of <paramref name="sessionKeys"/>, reading only those not kept.</summary>
    /// <param name="sessionKeys">Every session in the store; sessions absent from it are forgotten.</param>
    /// <param name="read">Reads the totals of the sessions it is given.</param>
    /// <returns>The totals, by session key.</returns>
    public IReadOnlyDictionary<string, SessionTotals> Resolve(
        IReadOnlyCollection<string> sessionKeys,
        Func<IReadOnlyList<string>, Dictionary<string, SessionTotals>> read)
    {
        HashSet<string> live = new(sessionKeys, StringComparer.Ordinal);
        foreach (string gone in totalsBySession.Keys.Where(key => !live.Contains(key)).ToList())
        {
            totalsBySession.Remove(gone);
        }

        Dictionary<string, SessionTotals> resolved = read([.. sessionKeys.Where(key => !totalsBySession.ContainsKey(key))]);
        foreach (KeyValuePair<string, SessionTotals> entry in totalsBySession)
        {
            resolved[entry.Key] = entry.Value;
        }

        foreach (KeyValuePair<string, SessionTotals> entry in resolved)
        {
            if (!deferredSessions.Contains(entry.Key))
            {
                totalsBySession[entry.Key] = entry.Value;
            }
        }

        return resolved;
    }
}
