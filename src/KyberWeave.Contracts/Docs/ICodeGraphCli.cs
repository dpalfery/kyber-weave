using KyberWeave.Domain.Docs;

namespace KyberWeave.Contracts.Docs;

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
    /// <returns>The exit code, both output streams, and whether the run timed out or wrote too much.</returns>
    Task<CodeGraphCliResult> RunAsync(
        string projectRoot,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default);
}
