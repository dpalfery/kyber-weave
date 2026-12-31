using KyberDash.Contracts.Repositories;
using KyberDash.Domain;

namespace KyberDash.Application;

/// <summary>Where a projection pass left the store, so a later look can tell whether another pass has finished.</summary>
/// <param name="Watermark">Watermark the pass stored.</param>
/// <param name="DirtyKeys">
/// Sessions still waiting for a pass. A pass that rebuilds one of them can leave the watermark where it was.
/// </param>
internal sealed record ProjectionPoint(ProjectionWatermark Watermark, IReadOnlyCollection<string> DirtyKeys)
{
    /// <summary>Reads where the last pass left <paramref name="store"/>.</summary>
    /// <param name="store">Store holding the projection state.</param>
    /// <returns>The stored point.</returns>
    public static ProjectionPoint Read(IOperationalStore store)
    {
        IReadOnlyCollection<string> dirtyKeys = store.GetProjectionDirtyState() is { IsWildcard: false, Keys: { } keys } ? [.. keys] : [];
        return new ProjectionPoint(ReadWatermark(store), dirtyKeys);
    }

    /// <summary>Reads the watermark stored in <paramref name="store"/>.</summary>
    /// <param name="store">Store holding the projection state.</param>
    /// <returns>The stored watermark.</returns>
    public static ProjectionWatermark ReadWatermark(IOperationalStore store) => new(
        store.GetProjectionState()?.RecordsMarker ?? 0,
        store.GetStoreState()?.DetectorVersion);

    /// <summary>Whether no other pass has finished since. New records alone do not count: they only add dirty sessions.</summary>
    /// <param name="store">Store holding the projection state.</param>
    /// <returns><see langword="true"/> when the store is still where this pass left it.</returns>
    public bool IsStoredIn(IOperationalStore store)
    {
        if (ReadWatermark(store) != Watermark)
        {
            return false;
        }

        if (DirtyKeys.Count == 0)
        {
            return true;
        }

        DirtyProjectionState? dirty = store.GetProjectionDirtyState();
        return dirty is not null
            && (dirty.IsWildcard || dirty.Keys is null || !DirtyKeys.Except(dirty.Keys, StringComparer.Ordinal).Any());
    }
}
