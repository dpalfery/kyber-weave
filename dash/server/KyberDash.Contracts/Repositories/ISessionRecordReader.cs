using KyberDash.Data.Collector;
using KyberDash.Domain;

namespace KyberDash.Contracts.Repositories;

/// <summary>Loads sessions and their records.</summary>
public interface ISessionRecordReader
{
    /// <summary>
    /// Gets one record's metadata with no content-text column, the shape the span inspector reads.
    /// </summary>
    /// <param name="spanId">Record span identifier.</param>
    /// <returns>The record's content-free metadata, or <see langword="null"/> when absent.</returns>
    /// <remarks>
    /// The inspector prices attributes, tokens, cost, and signals, none of which is content. A
    /// captured prompt the inspector shows comes from <see cref="IRecordDetailReader.SpanPromptText"/>, so the
    /// attribute read itself never materializes a conversation. The read is scoped to the span:
    /// an adapter filters the record tables by that span, not by its session's records.
    /// </remarks>
    CollectedRecord? RecordContentFree(string spanId);

    /// <summary>
    /// Queries the full records (<c>record</c> and child tables) linked to
    /// <paramref name="sessionKey"/>, the read a projection pass uses to rebuild that one
    /// session.
    /// </summary>
    /// <param name="sessionKey">Canonical session key to rebuild.</param>
    IReadOnlyList<CollectedRecord> SessionRecordsForRebuild(string sessionKey);

    /// <summary>
    /// Reads every stored record and child row in one whole-store query.
    /// </summary>
    /// <remarks>
    /// Reserved for maintenance paths only — the <c>kyber build</c> command, a wildcard
    /// projection rebuild, and doctor — and must never be called from a request path: on a
    /// large store this read is the very stall the purpose-named reads exist to remove.
    /// </remarks>
    IReadOnlyList<CollectedRecord> AllSessionRecordsForMaintenance();

    /// <summary>Gets one normalized session by <paramref name="sessionKey"/>.</summary>
    /// <param name="sessionKey">Canonical session identifier.</param>
    CollectedSession? GetSession(string sessionKey);

    /// <summary>Queries normalized sessions (<c>session</c> and child tables).</summary>
    /// <param name="harnessId">Optional harness identifier filter.</param>
    IReadOnlyList<CollectedSession> Sessions(string? harnessId = null);

    /// <summary>Queries per-model session usage snapshots (<c>session_model_usage</c>).</summary>
    /// <param name="sessionKey">Optional session identifier filter.</param>
    IReadOnlyList<StoredSessionModelUsage> SessionModelUsages(string? sessionKey = null);

    /// <summary>
    /// Reads one session's record metadata with no content column, the shape the detail
    /// timeline hydrates from.
    /// </summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <returns>
    /// Linked records carrying token counts, models, timestamps, signals, tool-call metadata, and
    /// tool definitions, with no content part, tool input text, or tool result text.
    /// </returns>
    IReadOnlyList<CollectedRecord> SessionRecordsContentFree(string sessionKey);

    /// <summary>
    /// Reads one session's record metadata with no content column, shaped to the timeline tree
    /// <see cref="CanonContextAnalysis.BuildTimeline"/> builds: the span, parent, harness,
    /// timestamp, duration, kind, name, status, cost, model and declared-window columns the
    /// tree's nodes read, and no other child row.
    /// </summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <returns>
    /// Linked records carrying the columns the timeline tree's nodes read, with no token count,
    /// tool metadata, trace, end time, reported total, or content part.
    /// </returns>
    /// <remarks>
    /// The timeline section route builds the session's metadata tree once per page, so a page's
    /// cost is that tree, never the session's content (decision D17). The statement scopes to
    /// the session's spans and touches the record header tables alone.
    /// </remarks>
    IReadOnlyList<CollectedRecord> SessionTimelineRecords(string sessionKey);
}
