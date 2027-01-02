using KyberDash.Core.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories.Statements;

namespace KyberDash.Data.Repositories;

/// <summary>The rule for which sessions a write makes stale, recorded beside the store's write marker.</summary>
internal static class StoreWriteMarker
{
    /// <summary>
    /// Returns the session keys a batch marks dirty: every session key and every record session
    /// key, or <see langword="null"/> (wildcard) when any record carries no session key.
    /// </summary>
    internal static SortedSet<string>? DirtySessionKeysOf(CollectedBatch batch)
    {
        SortedSet<string> keys = new(StringComparer.Ordinal);
        foreach (CollectedSession session in batch.Sessions)
        {
            keys.Add(session.SessionKey);
        }

        foreach (CollectedRecord record in batch.Records)
        {
            if (record.SessionKey is null)
            {
                return null;
            }

            keys.Add(record.SessionKey);
        }

        return keys;
    }

    /// <summary>
    /// Appends the statement that also marks dirty the session a span belongs to before a write takes the
    /// span over. A resumed transcript copies its parent's lines, so the span leaves the parent's session.
    /// </summary>
    /// <param name="batch">Batch the statement is appended to, after the marker advance and before the span's delete.</param>
    /// <param name="spanId">Span the write replaces.</param>
    /// <remarks>A wildcard range has no session rows and already covers every session, so it stays as it is.</remarks>
    internal static void AppendPreviousOwnerDirty(List<IStoreStatement> batch, string spanId) =>
        batch.Add(new MarkPreviousOwnerDirty { SpanId = spanId });

    /// <summary>
    /// Appends the statements that advance <c>store_write_marker</c> by one and merge this write
    /// into the dirty projection range, so they commit or roll back with the write itself.
    /// </summary>
    /// <param name="batch">Batch the statements are appended to, after the write's own statements.</param>
    /// <param name="dirtyKeys">Session keys the write changed; <see langword="null"/> marks the range wildcard.</param>
    /// <remarks>
    /// <para>
    /// Every value is computed in SQL from the rows the transaction sees, never from a read made
    /// in C# before it, so two writers cannot interleave a stale marker or range. With
    /// <c>prev</c> the stored marker (0 when absent), the write is <em>continuing</em> when a range
    /// row exists whose <c>to_seq</c> equals <c>prev</c>:
    /// </para>
    /// <list type="bullet">
    /// <item>Continuing: <c>from_seq</c> is kept and <c>to_seq</c> becomes <c>prev + 1</c>; a stored
    /// wildcard stays wildcard, otherwise the keys are merged.</item>
    /// <item>Not continuing (no range, or a stale one): the range restarts at
    /// (<c>prev</c>, <c>prev + 1</c>) with only this write's keys.</item>
    /// <item>A wildcard write leaves no session rows under the range in either case.</item>
    /// </list>
    /// <para>
    /// A wildcard is a range row with no <c>projection_dirty_session</c> rows, so the statements
    /// read the old range and marker before replacing either, and the marker moves last.
    /// </para>
    /// </remarks>
    internal static void AppendWriteMarkerAdvance(List<IStoreStatement> batch, SortedSet<string>? dirtyKeys)
    {
        if (dirtyKeys is null)
        {
            batch.Add(new ClearDirtySessions());
        }
        else
        {
            batch.Add(new ClearEndedDirtySessions());
            batch.AddRange(dirtyKeys.Select(static key => new MarkSessionDirty { SessionId = key }));
        }

        batch.Add(new AdvanceDirtyRange());
        batch.Add(new AdvanceWriteMarker());
    }

    /// <summary>
    /// Appends the statements that advance <c>store_write_marker</c> and merge both the sessions
    /// <paramref name="sourceId"/> held before the replace and <paramref name="dirtyKeys"/> into
    /// the dirty projection range before <paramref name="sourceId"/> is deleted.
    /// </summary>
    /// <param name="batch">Batch the statements are appended to, before deleting <paramref name="sourceId"/>.</param>
    /// <param name="sourceId">Source being replaced.</param>
    /// <param name="dirtyKeys">Session keys the replacement batch changed; <see langword="null"/> marks the range wildcard.</param>
    internal static void AppendReplaceSourceWriteMarkerAdvance(
        List<IStoreStatement> batch,
        string sourceId,
        SortedSet<string>? dirtyKeys)
    {
        if (dirtyKeys is null)
        {
            AppendWriteMarkerAdvance(batch, dirtyKeys: null);
            return;
        }

        if (dirtyKeys.Count > 0)
        {
            batch.Add(new ClearEndedDirtySessions());
            batch.Add(new MarkSourceSessionsDirty { SourceId = sourceId });
            batch.AddRange(dirtyKeys.Select(static key => new MarkSessionDirty { SessionId = key }));
            batch.Add(new ClearDirtySessionsIfSourceUnlinked { SourceId = sourceId });
            batch.Add(new AdvanceDirtyRange());
            batch.Add(new AdvanceWriteMarker());
            return;
        }

        batch.Add(new ClearEndedDirtySessionsIfSourceHasRecords { SourceId = sourceId });
        batch.Add(new MarkSourceSessionsDirty { SourceId = sourceId });
        batch.Add(new ClearDirtySessionsIfSourceUnlinked { SourceId = sourceId });
        batch.Add(new AdvanceDirtyRangeIfSourceHasRecords { SourceId = sourceId });
        batch.Add(new AdvanceWriteMarkerIfSourceHasRecords { SourceId = sourceId });
    }
}
