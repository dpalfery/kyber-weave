using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.RunStart;

namespace KyberWeave.Contracts.Services;

/// <summary>Everything one run start needs from the command line and the loaded configuration.</summary>
/// <param name="RepositoryRoot">The repository the run starts in.</param>
/// <param name="Branch">The branch name the work gets.</param>
/// <param name="Resume">The branch name or GitHub pull request number to resume, or null for a new run.</param>
/// <param name="Config">The loaded repository configuration.</param>
/// <param name="ConfigPath">The configuration file that was read, or null when the repository has none.</param>
/// <param name="Autonomy">The autonomy the run resolved, recorded with the run; null when none was set.</param>
public sealed record RunStartRequest(
    string RepositoryRoot,
    string Branch,
    string? Resume,
    KyberWeaveConfig Config,
    string? ConfigPath,
    string? Autonomy = null);

/// <summary>Fetches, resolves the base and creates the branch a run works on, before anyone investigates or plans.</summary>
public interface IRunStartService
{
    /// <summary>Runs the step in the repository the request names, without blocking a thread while its children run.</summary>
    /// <param name="request">The branch, the resume target and the configuration.</param>
    /// <param name="indexExecutor">Runs the CodeGraph child that prepares the index; null for the bounded production executor.</param>
    /// <param name="cancellationToken">Cancels the git and CodeGraph children.</param>
    /// <returns>The outcome of the step.</returns>
    Task<RunStartOutcome> StartAsync(
        RunStartRequest request,
        IProcessRunner? indexExecutor = null,
        CancellationToken cancellationToken = default);
}
