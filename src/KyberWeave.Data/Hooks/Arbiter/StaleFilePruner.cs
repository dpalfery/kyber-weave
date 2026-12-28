using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.FileSystem;

namespace KyberWeave.Data.Hooks.Arbiter;

/// <summary>
/// Deletes a store folder's old files, at most once an hour, so the folder does not grow for ever and no save pays for a
/// scan of it.
/// </summary>
internal static class StaleFilePruner
{
    private const string PruneMarker = ".last-prune";

    private static readonly TimeSpan PruneInterval = TimeSpan.FromHours(1);

    /// <summary>
    /// Deletes the files of <paramref name="directory"/> last written longer than <paramref name="staleAge"/> ago.
    /// Pruning is housekeeping: a folder that cannot be listed or a file that cannot be deleted now is retried on a later
    /// call, and neither may stop the save it runs beside.
    /// </summary>
    /// <param name="files">The file system.</param>
    /// <param name="time">The clock.</param>
    /// <param name="directory">The store's folder.</param>
    /// <param name="staleAge">How long a file is kept.</param>
    internal static void Prune(IWritableFileSystem files, TimeProvider time, string directory, TimeSpan staleAge)
    {
        string marker = Path.Combine(directory, PruneMarker);
        List<string> stored;
        try
        {
            if (files.FileExists(marker) && time.GetUtcNow().UtcDateTime - files.GetLastWriteTimeUtc(marker) < PruneInterval)
            {
                return;
            }

            // Listed before the marker is written, so a folder that cannot be listed now is tried again on the next save.
            stored = [.. files.EnumerateFiles(directory, "*", recursive: false)];
            files.WriteAllText(marker, string.Empty);
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            return;
        }

        DateTime cutoff = time.GetUtcNow().UtcDateTime - staleAge;
        foreach (string file in stored)
        {
            try
            {
                if (files.GetLastWriteTimeUtc(file) < cutoff)
                {
                    files.DeleteFile(file);
                }
            }
            // slopwatch-ignore: SW003 Pruning is retried on a later call; an unpruned stale file is harmless
            catch (Exception ex) when (FileFailure.Is(ex))
            {
                // Retried on a later call; a stale file that cannot be pruned is harmless.
            }
        }
    }
}
