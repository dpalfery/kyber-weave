using KyberWeave.Contracts.Docs;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Processes;
using KyberWeave.Domain.Docs;
using KyberWeave.Domain.Processes;

namespace KyberWeave.Data.CodeGraph;

/// <summary>
/// Default <see cref="ICodeGraphCli"/>: runs the installed <c>codegraph</c> command over the
/// checkout's index and returns what it printed.
/// </summary>
/// <remarks>
/// The command line is started directly, with one argv element per argument and a working
/// directory of the project root, so no shell re-parses a symbol name. The run is bounded so a
/// hung daemon cannot hold a tool call, and the output is capped before a runaway answer reaches
/// a model.
/// </remarks>
public sealed class CodeGraphCliAdapter : ICodeGraphCli
{
    /// <summary>The program the port runs.</summary>
    public const string Program = "codegraph";

    /// <summary>How long one narrow query may run.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>The most output one query may produce before it is cut off.</summary>
    public const long MaxOutputBytes = 16 * 1024 * 1024;

    private readonly IProcessRunner _processes;

    /// <summary>Runs <c>codegraph</c> through <paramref name="processes"/>.</summary>
    /// <param name="processes">The process seam every child goes through.</param>
    public CodeGraphCliAdapter(IProcessRunner processes)
    {
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
    }

    /// <summary>
    ///     Adds <c>--path</c> before an end-of-options <c>--</c>, or at the end when there is none: after <c>--</c>,
    ///     CodeGraph reads it and the root as more symbol names and refuses the call.
    /// </summary>
    private static string[] WithProjectPath(IReadOnlyList<string> arguments, string projectRoot)
    {
        int end = -1;
        for (int i = 0; i < arguments.Count; i++)
        {
            if (string.Equals(arguments[i], "--", StringComparison.Ordinal))
            {
                end = i;
                break;
            }
        }

        return end < 0
            ? [.. arguments, "--path", projectRoot]
            : [.. arguments.Take(end), "--path", projectRoot, .. arguments.Skip(end)];
    }

    /// <inheritdoc />
    public async Task<CodeGraphCliResult> RunAsync(
        string projectRoot,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);
        ArgumentNullException.ThrowIfNull(arguments);

        ProcessRunRequest request = new()
        {
            Program = Program,
            Arguments = WithProjectPath(arguments, projectRoot),
            WorkingDirectory = projectRoot,
            Timeout = Timeout,
            MaxOutputBytes = MaxOutputBytes
        };

        try
        {
            ProcessRunResult result = await _processes.RunAsync(request, cancellationToken).ConfigureAwait(false);
            return new CodeGraphCliResult(
                result.ExitCode,
                result.StandardOutput,
                result.StandardError,
                result.TimedOut);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            // The port reports a start failure as a result, so the service decides the tool's answer
            // and a caller never has to tell "not installed" apart from a failed query by exception type.
            return new CodeGraphCliResult(127, string.Empty, exception.Message, TimedOut: false);
        }
        catch (OutputLimitExceededException exception)
        {
            return new CodeGraphCliResult(-1, string.Empty, exception.Message, TimedOut: false) { OutputLimitExceeded = true };
        }
    }
}
