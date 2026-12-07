namespace KyberDash.Domain;

/// <summary>
/// ADR 0009 decision 4 for tool calls: a call both an OTLP source and a file source captured is
/// one call, never two. Within one session, tool rows whose non-empty call id appears under both
/// source kinds are one call; the preferred source's row counts. Rows sharing a call id within one
/// source kind, and calls only one source saw, all keep counting.
/// </summary>
public static class PairedToolCall
{
    /// <summary>Raw attribute key carrying a hydrated record's tool call id.</summary>
    public const string CallIdRawKey = "tool.call_id";

    /// <summary>
    /// The non-empty call ids both source kinds carry in one session.
    /// </summary>
    /// <param name="rows">The session's tool rows, each with its call id and whether it is a file row.</param>
    /// <returns>The call ids present in both an OTLP row and a file row.</returns>
    public static HashSet<string> SharedCallIds(IEnumerable<(string? CallId, bool IsFileSource)> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        HashSet<string> otlp = new(StringComparer.Ordinal);
        HashSet<string> file = new(StringComparer.Ordinal);
        foreach ((string? callId, bool isFileSource) in rows)
        {
            if (string.IsNullOrEmpty(callId))
            {
                continue;
            }

            _ = (isFileSource ? file : otlp).Add(callId);
        }

        otlp.IntersectWith(file);
        return otlp;
    }

    /// <summary>
    /// Whether one tool row counts, once the session's shared call ids are known.
    /// </summary>
    /// <param name="sharedCallIds">The call ids both source kinds carry, from <see cref="SharedCallIds"/>.</param>
    /// <param name="callId">The row's non-empty call id, or <see langword="null"/> when it carries none.</param>
    /// <param name="isFileSource">Whether the row comes from a file source.</param>
    /// <param name="preferFile">Whether the file row wins a shared call; otherwise the OTLP row does.</param>
    /// <returns>
    /// <see langword="true"/> for a call one source saw, a row with no call id, and the preferred
    /// source's row of a shared call; <see langword="false"/> for the other source's copy.
    /// </returns>
    public static bool Counts(IReadOnlySet<string> sharedCallIds, string? callId, bool isFileSource, bool preferFile)
    {
        ArgumentNullException.ThrowIfNull(sharedCallIds);
        return string.IsNullOrEmpty(callId)
            || !sharedCallIds.Contains(callId)
            || preferFile == isFileSource;
    }
}
