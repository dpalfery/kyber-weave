using KyberWeave.Domain.RunStart;

namespace KyberWeave.Contracts.Services;

/// <summary>Brings a developer task's commit from its own worktree into the run's branch, then removes the task worktree.</summary>
public interface IRunIntegrateService
{
    /// <summary>Integrates one task, or refuses and changes nothing.</summary>
    /// <param name="request">The two worktrees, the task id and the operator's home.</param>
    /// <param name="cancellationToken">Cancels the wait for a lock and the git children the integration runs.</param>
    /// <returns>The outcome, which fixes the exit code.</returns>
    Task<RunIntegrateOutcome> IntegrateAsync(RunIntegrateRequest request, CancellationToken cancellationToken = default);
}
