using KyberDash.Data.Collector;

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
}
