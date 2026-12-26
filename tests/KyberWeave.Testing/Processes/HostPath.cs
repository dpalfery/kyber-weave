namespace KyberWeave.Tests.Processes;

/// <summary>Finds a program the way a shell would, so a test can skip when the host does not have it.</summary>
internal static class HostPath
{
    /// <summary>Finds a program on this process's own PATH.</summary>
    /// <param name="program">The program's file name.</param>
    /// <returns>Its full path, or null.</returns>
    internal static string? Find(string program) =>
        Find(program, Environment.GetEnvironmentVariable("PATH") ?? string.Empty);

    /// <summary>Finds a program on a given PATH value.</summary>
    /// <param name="program">The program's file name.</param>
    /// <param name="path">The PATH value to search.</param>
    /// <returns>Its full path, or null.</returns>
    internal static string? Find(string program, string path)
    {
        foreach (string directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(directory, program);
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }
}
