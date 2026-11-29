namespace KyberWeave.Contracts.Docs;

/// <summary>What one <c>codegraph</c> command line run returned.</summary>
/// <param name="ExitCode">The process exit code; 0 when the command succeeded.</param>
/// <param name="StandardOutput">What the command wrote to standard output.</param>
/// <param name="StandardError">What the command wrote to standard error.</param>
/// <param name="TimedOut">True when the run was killed for exceeding its time limit.</param>
public sealed record CodeGraphCliResult(int ExitCode, string StandardOutput, string StandardError, bool TimedOut);

/// <summary>
/// Runs one narrow <c>codegraph</c> query against a checkout's index: the command line is the
/// alternative to the whole-explore MCP tool that answers a location question in a few thousand
/// characters rather than tens of thousands.
/// </summary>
public interface ICodeGraphCli
{
    /// <summary>Runs <c>codegraph</c> with <paramref name="arguments"/> against <paramref name="projectRoot"/>.</summary>
    /// <param name="projectRoot">The checkout whose <c>.codegraph</c> index answers; also the working directory.</param>
    /// <param name="arguments">One element per argument, after the program name; never a shell string.</param>
    /// <param name="cancellationToken">Cancels the run and kills the process tree.</param>
    /// <returns>The exit code, both output streams and whether the run timed out.</returns>
    Task<CodeGraphCliResult> RunAsync(
        string projectRoot,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default);
}
