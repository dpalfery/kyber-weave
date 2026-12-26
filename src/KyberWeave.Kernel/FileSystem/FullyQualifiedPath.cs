namespace KyberWeave.Core.FileSystem;

/// <summary>Refuses a root path that would resolve against the process working directory.</summary>
public static class FullyQualifiedPath
{
    /// <summary>Returns <paramref name="path"/> unchanged when it is fully qualified.</summary>
    /// <param name="path">The root path to check.</param>
    /// <param name="subject">What the path is, to start the message with, such as "A Squad global root".</param>
    /// <param name="paramName">The argument or setting the path came from.</param>
    /// <returns>The path as given.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is relative.</exception>
    public static string Require(string path, string subject, string paramName)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException(
                $"{subject} must be fully qualified so it cannot resolve against the process working directory.",
                paramName);
        }

        return path;
    }
}
