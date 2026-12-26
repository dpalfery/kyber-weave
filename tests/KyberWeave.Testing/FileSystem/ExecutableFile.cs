namespace KyberWeave.Tests.FileSystem;

/// <summary>Marks the scripts a test writes as executable, so the host can start them.</summary>
internal static class ExecutableFile
{
    /// <summary>Gives a file mode 0755. Windows has no such bits, so the file is left alone there.</summary>
    /// <param name="path">The file.</param>
    internal static void Mark(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.SetUnixFileMode(
            path,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
            UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
            UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
    }
}
