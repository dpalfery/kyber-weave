namespace KyberWeave.Domain.Docs;

/// <summary>What one <c>codegraph</c> command line run returned.</summary>
/// <param name="ExitCode">The process exit code; 0 when the command succeeded.</param>
/// <param name="StandardOutput">What the command wrote to standard output.</param>
/// <param name="StandardError">What the command wrote to standard error.</param>
/// <param name="TimedOut">True when the run was killed for exceeding its time limit.</param>
public sealed record CodeGraphCliResult(int ExitCode, string StandardOutput, string StandardError, bool TimedOut)
{
    /// <summary>True when the run was killed for writing more than its output limit.</summary>
    public bool OutputLimitExceeded { get; init; }
}
