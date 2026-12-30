using JetBrains.Annotations;

namespace KyberWeave.Arbiter.Hooks;

/// <summary>
/// A project's <c>kyber-weave.yml</c> is there but does not load. It is kept apart from a missing project config and a
/// bad user config, which the hook host still answers with an allow.
/// </summary>
public sealed class ProjectConfigLoadException : InvalidOperationException
{
    /// <summary>Required by CA1032; the hook host does not use it.</summary>
    [UsedImplicitly]
    public ProjectConfigLoadException()
    {
    }

    /// <summary>Required by CA1032; the hook host does not use it.</summary>
    /// <param name="message">The message.</param>
    [UsedImplicitly]
    public ProjectConfigLoadException(string message)
        : base(message)
    {
    }

    /// <summary>Required by CA1032; the hook host does not use it.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    [UsedImplicitly]
    public ProjectConfigLoadException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates the failure for one repository's config file.</summary>
    /// <param name="message">The full message, carrying the hook error code.</param>
    /// <param name="repositoryRoot">The repository whose config did not load.</param>
    /// <param name="configPath">The file that did not load.</param>
    /// <param name="error">Why it did not load, on one line.</param>
    public ProjectConfigLoadException(string message, string repositoryRoot, string configPath, string error)
        : base(message)
    {
        RepositoryRoot = repositoryRoot;
        ConfigPath = configPath;
        Error = error;
    }

    /// <summary>The repository whose config did not load.</summary>
    public string RepositoryRoot { get; } = string.Empty;

    /// <summary>The file that did not load.</summary>
    public string ConfigPath { get; } = string.Empty;

    /// <summary>Why it did not load, on one line.</summary>
    public string Error { get; } = string.Empty;
}
