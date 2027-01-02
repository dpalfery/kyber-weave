using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.FileSystem;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>File work that can fail because another program holds the file, which is no reason to lose a review.</summary>
internal static class GuardedFiles
{
    /// <summary>The text of a file, or null when it cannot be read.</summary>
    /// <param name="files">Reads the file.</param>
    /// <param name="path">The absolute path.</param>
    internal static string? TextOf(IFileSystem files, string path)
    {
        try
        {
            return files.ReadAllText(path);
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            return null;
        }
    }

    /// <summary>Removes a temporary folder, or says that it is still there.</summary>
    /// <param name="disk">Removes the folder.</param>
    /// <param name="folder">The folder, or null when it was never made.</param>
    /// <param name="owner">What the folder was for, as a sentence names it.</param>
    /// <param name="notes">Receives the folder that stays.</param>
    internal static void RemoveTemporary(IWritableFileSystem disk, string? folder, string owner, List<string> notes)
    {
        if (folder is null)
            return;

        try
        {
            disk.DeleteTreeNoFollow(folder);
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            notes.Add($"The temporary folder `{folder}` of {owner} could not be deleted ({ex.Message}).");
        }
    }
}
