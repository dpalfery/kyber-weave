using KyberWeave.Contracts.Repositories;
using KyberWeave.Domain.RunStart;

namespace KyberWeave.Contracts.Services;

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
