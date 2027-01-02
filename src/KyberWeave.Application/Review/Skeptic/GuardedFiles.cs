using System.ComponentModel;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.FileSystem;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Work that can fail because of the computer a review runs on, which is no reason to lose the review.</summary>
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

    /// <summary>Why a file or a program could not be used, or null for any other failure. A refused path is such a failure, because it is a mistake of the caller.</summary>
    /// <param name="exception">The failure.</param>
    internal static string? ReasonOf(Exception exception) => exception switch
    {
        ArgumentException => null,
        Win32Exception => $"a program could not be started ({exception.Message})",
        FileNotFoundException => $"a file or a program was not there ({exception.Message})",
        _ => FileFailure.Is(exception) ? $"a file could not be read or written ({exception.Message})" : null
    };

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
