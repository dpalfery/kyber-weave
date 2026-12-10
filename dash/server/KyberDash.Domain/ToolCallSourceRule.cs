using KyberDash.Data.Collector;

namespace KyberDash.Domain;

/// <summary>
/// Which captured tool-call rows count for one session. A paired Droid session first keeps one
/// capture source's rows — the transcript file's when it has tool records, the plugin's otherwise —
/// and then a call both source kinds still carry counts once (<see cref="PairedToolCall"/>).
/// </summary>
public static class ToolCallSourceRule
{
    /// <summary>The harness id a Factory/Droid capture is attributed to.</summary>
    public const string DroidHarnessId = "droid";

    /// <summary>The capture source a paired Droid session keeps its tool rows from.</summary>
    private enum DroidFilter
    {
        /// <summary>No Droid pairing applies; every tool row counts.</summary>
        None,

        /// <summary>The transcript file's tool rows only.</summary>
        File,

        /// <summary>The plugin's (OTLP) tool rows only.</summary>
        Otlp,
    }

    /// <summary>Resolves the Droid capture source from a session's records.</summary>
    private static DroidFilter ResolveDroidFilter(IEnumerable<CollectedRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        bool hasFileRecord = false;
        bool hasOtherRecord = false;
        bool hasFileToolRecord = false;
        foreach (CollectedRecord record in records)
        {
            if (!string.Equals(record.HarnessId, DroidHarnessId, StringComparison.Ordinal))
            {
                continue;
            }

            if (IsFileSourceName(record.SourceName))
            {
                hasFileRecord = true;
                hasFileToolRecord |= record.Op == RecordOp.ToolInvoke;
            }
            else
            {
                hasOtherRecord = true;
            }
        }

        if (!hasFileRecord || !hasOtherRecord)
        {
            return DroidFilter.None;
        }

        return hasFileToolRecord ? DroidFilter.File : DroidFilter.Otlp;
    }

    /// <summary>Whether the Droid capture choice keeps one tool row.</summary>
    private static bool CountsAsDroidToolCall(DroidFilter filter, string harnessId, bool isFileSource)
    {
        if (filter == DroidFilter.None)
        {
            return true;
        }

        if (!string.Equals(harnessId, DroidHarnessId, StringComparison.Ordinal))
        {
            return false;
        }

        return filter == DroidFilter.File ? isFileSource : !isFileSource;
    }

    /// <summary>Whether a record's source name comes from a captured file rather than a wire source.</summary>
    private static bool IsFileSourceName(string? sourceName) =>
        sourceName is not null && sourceName.StartsWith(CanonSynth.FileSourcePrefix, StringComparison.Ordinal);

    /// <summary>
    /// The session's tool rows that count, in input order: the Droid source choice first, then one
    /// row per call both source kinds still carry.
    /// </summary>
    /// <param name="records">The session's records.</param>
    /// <param name="preferFile">Whether the file row wins a shared call; otherwise the OTLP row does.</param>
    /// <returns>The counted tool rows.</returns>
    public static IReadOnlyList<CollectedRecord> CountedToolCalls(IReadOnlyList<CollectedRecord> records, bool preferFile) =>
        CountedToolCalls(records, records, preferFile);

    /// <summary>
    /// The candidate tool rows that count, in input order: the Droid source choice resolved from
    /// every session record, applied to the candidates, then one row per call both source kinds
    /// still carry.
    /// </summary>
    /// <param name="sessionRecords">The session's records, used to resolve the Droid source choice.</param>
    /// <param name="candidates">The tool rows to count.</param>
    /// <param name="preferFile">Whether the file row wins a shared call; otherwise the OTLP row does.</param>
    /// <returns>The counted tool rows.</returns>
    public static IReadOnlyList<CollectedRecord> CountedToolCalls(
        IReadOnlyList<CollectedRecord> sessionRecords,
        IReadOnlyList<CollectedRecord> candidates,
        bool preferFile)
    {
        ArgumentNullException.ThrowIfNull(sessionRecords);
        ArgumentNullException.ThrowIfNull(candidates);
        DroidFilter filter = ResolveDroidFilter(sessionRecords);
        List<CollectedRecord> kept = [];
        foreach (CollectedRecord record in candidates)
        {
            if (record.Tool is not null
                && CountsAsDroidToolCall(filter, record.HarnessId, IsFileSourceName(record.SourceName)))
            {
                kept.Add(record);
            }
        }

        HashSet<string> sharedCallIds = PairedToolCall.SharedCallIds(
            kept.Select(static record => ((string?)record.Tool!.CallId, IsFileSourceName(record.SourceName))));
        if (sharedCallIds.Count == 0)
        {
            return kept;
        }

        return
        [
            .. kept.Where(record =>
                PairedToolCall.Counts(sharedCallIds, record.Tool!.CallId, IsFileSourceName(record.SourceName), preferFile)),
        ];
    }
}
