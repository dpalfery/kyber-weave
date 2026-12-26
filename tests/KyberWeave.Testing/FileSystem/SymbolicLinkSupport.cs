namespace KyberWeave.Tests.FileSystem;

/// <summary>Asks whether this host lets the test process link, so a case that needs a real link can skip.</summary>
internal static class SymbolicLinkSupport
{
    /// <summary>Probes by creating and removing one link.</summary>
    /// <param name="directory">An existing directory of the test's own to probe in.</param>
    /// <returns>True when the link could be created.</returns>
    internal static bool IsAvailable(string directory)
    {
        string probe = Path.Combine(directory, "symlink-probe");
        try
        {
            File.CreateSymbolicLink(probe, Path.Combine(directory, "symlink-target"));
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }
}
