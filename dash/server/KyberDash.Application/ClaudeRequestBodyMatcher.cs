using KyberDash.Contracts.Repositories;

namespace KyberDash.Application;

/// <summary>
/// The rule that picks the model call a Claude Code request-body log was sent for: the call the log names
/// when it is a candidate, otherwise the call that started nearest the log, within a short window, that had
/// not already ended. A tie is no match, so a body is never attached to a guess.
/// </summary>
public static class ClaudeRequestBodyMatcher
{
    /// <summary>How far a call's start may be from the log's timestamp.</summary>
    public static readonly TimeSpan MatchWindow = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The longest call whose log-derived record, stamped when the call ended, is still searched for: the
    /// stored stamp of such a call is its start plus its duration.
    /// </summary>
    public static readonly TimeSpan MaxLoggedCallDuration = TimeSpan.FromMinutes(30);

    /// <summary>The earliest stored timestamp a call matching a log at <paramref name="at"/> can carry.</summary>
    /// <param name="at">The log's timestamp.</param>
    /// <returns>The inclusive lower bound.</returns>
    public static DateTimeOffset SearchFrom(DateTimeOffset at) => at - MatchWindow;

    /// <summary>The latest stored timestamp a call matching a log at <paramref name="at"/> can carry.</summary>
    /// <param name="at">The log's timestamp.</param>
    /// <returns>The inclusive upper bound.</returns>
    public static DateTimeOffset SearchTo(DateTimeOffset at) => at + MatchWindow + MaxLoggedCallDuration;

    /// <summary>Selects the call a body belongs to.</summary>
    /// <param name="namedSpanId">The span the log names, or <see langword="null"/> when it names none.</param>
    /// <param name="at">The log's timestamp.</param>
    /// <param name="calls">The model calls in the log's trace, or in its session when it names no trace.</param>
    /// <returns>The chosen call, or <see langword="null"/> when none qualifies or two tie.</returns>
    public static StoredModelCallCandidate? Select(
        string? namedSpanId,
        DateTimeOffset at,
        IReadOnlyList<StoredModelCallCandidate> calls)
    {
        ArgumentNullException.ThrowIfNull(calls);

        if (!string.IsNullOrEmpty(namedSpanId))
        {
            foreach (StoredModelCallCandidate call in calls)
            {
                if (string.Equals(call.RecordId, namedSpanId, StringComparison.Ordinal))
                {
                    return call;
                }
            }
        }

        StoredModelCallCandidate? best = null;
        TimeSpan bestDistance = TimeSpan.MaxValue;
        bool tied = false;
        foreach (StoredModelCallCandidate call in calls)
        {
            (DateTimeOffset start, DateTimeOffset? end) = Span(call);
            TimeSpan distance = (start - at).Duration();
            if (distance > MatchWindow || (end is { } ended && at > ended))
            {
                continue;
            }

            if (distance < bestDistance)
            {
                best = call;
                bestDistance = distance;
                tied = false;
            }
            else if (distance == bestDistance)
            {
                tied = true;
            }
        }

        return tied ? null : best;
    }

    /// <summary>
    /// A call's start and, when known, its end. A record with a duration and no end was stamped by the log
    /// that reported the finished call, so its stamp is its end and its start is the stamp less the duration.
    /// </summary>
    private static (DateTimeOffset Start, DateTimeOffset? End) Span(StoredModelCallCandidate call)
    {
        bool hasDuration = call.ReportedDurationMs is > 0;
        if (call.EndedAt is null && hasDuration)
        {
            return (call.StartedAt - TimeSpan.FromMilliseconds(call.ReportedDurationMs!.Value), call.StartedAt);
        }

        if (call.EndedAt is { } ended)
        {
            return (call.StartedAt, ended);
        }

        return (call.StartedAt, null);
    }
}
