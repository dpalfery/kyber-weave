using KyberDash.Contracts.Repositories;
using KyberDash.Domain;

namespace KyberDash.Application;

/// <summary>Where a projection pass left the store, so a later look can tell whether another pass has finished.</summary>
/// <remarks>
/// A pass that rebuilds a session an earlier one deferred can leave the watermark where it was. The point
/// therefore also holds the stored rows of the sessions still waiting. Their dirty marks would not do: a new
/// record marks a rebuilt session dirty again.
/// </remarks>
internal sealed class ProjectionPoint
{
    private readonly IReadOnlyCollection<string> waitingKeys;
    private readonly HashSet<object> waitingRows;

    /// <summary>Records the store as it stands, under the watermark of the pass that left it there.</summary>
    /// <param name="watermark">Watermark of the pass.</param>
    /// <param name="waitingKeys">Sessions the pass left for a later one.</param>
    /// <param name="projections">Store holding the projected rows.</param>
    public ProjectionPoint(ProjectionWatermark watermark, IReadOnlyCollection<string> waitingKeys, IProjectionStore projections)
    {
        Watermark = watermark;
        this.waitingKeys = waitingKeys;
        waitingRows = ReadRows(waitingKeys, projections);
    }

    /// <summary>Watermark of the pass.</summary>
    public ProjectionWatermark Watermark { get; }

    /// <summary>Reads where the last pass left the store.</summary>
    /// <param name="store">Store holding the projection state.</param>
    /// <param name="projections">Store holding the projected rows.</param>
    /// <returns>The stored point.</returns>
    public static ProjectionPoint Read(IOperationalStore store, IProjectionStore projections)
    {
        IReadOnlyCollection<string> dirtyKeys = store.GetProjectionDirtyState() is { IsWildcard: false, Keys: { } keys } ? keys : [];
        return new ProjectionPoint(ReadWatermark(store), dirtyKeys, projections);
    }

    /// <summary>Reads the watermark stored in <paramref name="store"/>.</summary>
    /// <param name="store">Store holding the projection state.</param>
    /// <returns>The stored watermark.</returns>
    public static ProjectionWatermark ReadWatermark(IOperationalStore store) => new(
        store.GetProjectionState()?.RecordsMarker ?? 0,
        store.GetStoreState()?.DetectorVersion);

    /// <summary>Whether no other pass has changed the projection since. New records alone do not count.</summary>
    /// <param name="store">Store holding the projection state.</param>
    /// <param name="projections">Store holding the projected rows.</param>
    /// <returns><see langword="true"/> when the store is still where this pass left it.</returns>
    public bool IsStoredIn(IOperationalStore store, IProjectionStore projections) =>
        ReadWatermark(store) == Watermark && waitingRows.SetEquals(ReadRows(waitingKeys, projections));

    /// <summary>The projected rows of <paramref name="keys"/> that harness rollups are computed from.</summary>
    private static HashSet<object> ReadRows(IReadOnlyCollection<string> keys, IProjectionStore projections)
    {
        if (keys.Count == 0)
        {
            return [];
        }

        HashSet<string> wanted = new(keys, StringComparer.Ordinal);
        return
        [
            .. projections.SessionHeadersByKeys(wanted),
            .. projections.SessionContextPeaks(wanted),
            .. projections.ListExecutions().Where(execution => execution.SessionId is string session && wanted.Contains(session)),
        ];
    }
}
