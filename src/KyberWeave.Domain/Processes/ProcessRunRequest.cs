namespace KyberWeave.Domain.Processes;

/// <summary>Everything the process seam needs to start one program and collect its result.</summary>
public sealed record ProcessRunRequest
{
    /// <summary>The largest amount of output a run may produce when the caller names no limit.</summary>
    /// <remarks>Matches the bound the hooks runner has always applied, so moving onto this seam keeps that behaviour.</remarks>
    public const long DefaultMaxOutputBytes = 4 * 1024 * 1024;

    /// <summary>The program to start, resolved on the path exactly as the operating system does.</summary>
    public required string Program { get; init; }

    /// <summary>One element per argument; never a command line that a shell would re-parse.</summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>The directory to start in; null keeps the host's current directory.</summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// The complete environment for the child; null inherits the host's. A key whose value is null is removed.
    /// </summary>
    public IReadOnlyDictionary<string, string?>? Environment { get; init; }

    /// <summary>Variables set on top of the environment the child gets, whether inherited or given in <see cref="Environment"/>.</summary>
    public IReadOnlyDictionary<string, string>? AddedEnvironment { get; init; }

    /// <summary>Longest the program may run before its process tree is killed; null for no limit.</summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>The complete text written to standard input before it is closed; null writes nothing.</summary>
    public string? StandardInput { get; init; }

    /// <summary>The most bytes each output stream may produce; null for no limit.</summary>
    public long? MaxOutputBytes { get; init; }
}
