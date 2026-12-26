using KyberWeave.Contracts.Repositories;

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
    /// Pruning is housekeeping: a folder that cannot be listed or a file that cannot be deleted
    /// now is retried on a later call, and it must not stop the
    /// save it runs beside.
    /// </summary>
    /// <param name="files">The file system.</param>
    /// <param name="time">The clock.</param>
    /// <param name="directory">The store's folder.</param>
    /// <param name="staleAge">How long a file is kept.</param>
    internal static void Prune(IWritableFileSystem files, TimeProvider time, string directory, TimeSpan staleAge)
    {
        string marker = Path.Combine(directory, PruneMarker);
        try
        {
            if (files.FileExists(marker) && time.GetUtcNow().UtcDateTime - files.GetLastWriteTimeUtc(marker) < PruneInterval)
            {
                return;
            }

            files.WriteAllText(marker, string.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        DateTime cutoff = time.GetUtcNow().UtcDateTime - staleAge;
        List<string> stored;
        try
        {
            stored = [.. files.EnumerateFiles(directory, "*", recursive: false)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (string file in stored)
        {
            try
            {
                if (files.GetLastWriteTimeUtc(file) < cutoff)
                {
                    files.DeleteFile(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Retried on a later call; a stale file that cannot be pruned is harmless.
            }
        }
    }
}
