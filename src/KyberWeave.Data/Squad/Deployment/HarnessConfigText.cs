using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.FileSystem;

namespace KyberWeave.Core.Squad.Deployment;

/// <summary>Reads a harness's own configuration files, which another program writes.</summary>
internal static class HarnessConfigText
{
    /// <summary>Reads a file's text, or null when it is absent or unreadable: an unreadable file declares nothing.</summary>
    /// <param name="files">The file system.</param>
    /// <param name="path">The file's path.</param>
    internal static string? ReadOrNull(IFileSystem files, string path)
    {
        try
        {
            return files.FileExists(path) ? files.ReadAllText(path) : null;
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            return null;
        }
    }
}
