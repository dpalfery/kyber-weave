using KyberWeave.Core.Processes;
using KyberWeave.Domain.Processes;

namespace KyberWeave.Contracts.Repositories;

/// <summary>The one process seam: start a program, ask about a running process, and find a program on the path.</summary>
/// <remarks>
/// <para>
/// A scripted fake implements this interface and is proven against the real adapter by one shared contract suite.
/// </para>
/// </remarks>
public interface IProcessRunner
{
    /// <summary>Runs a program to completion and captures its output.</summary>
    /// <param name="request">The program, its arguments, and the conditions of the run.</param>
    /// <param name="cancellationToken">Cancels the run and kills the process tree.</param>
    /// <returns>The exit code, both output streams and whether the run timed out.</returns>
    /// <exception cref="FileNotFoundException">The program was not found.</exception>
    /// <exception cref="DirectoryNotFoundException">The working directory was not found.</exception>
    /// <exception cref="OutputLimitExceededException">The program wrote more than <see cref="ProcessRunRequest.MaxOutputBytes"/>.</exception>
    /// <exception cref="OperationCanceledException">The run was cancelled.</exception>
    Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken = default);

    /// <summary>Whether a process with this id is still running.</summary>
    /// <param name="processId">The process id, as the operating system reports it.</param>
    /// <returns>True when the process is running; false when it has ended, never existed or the id is not valid.</returns>
    bool IsAlive(int processId);

    /// <summary>Finds a program the way the operating system does.</summary>
    /// <param name="program">A program name to look up on the path, or a path to check.</param>
    /// <returns>The full path of the program, or null when it is not there.</returns>
    string? FindOnPath(string program);
}
