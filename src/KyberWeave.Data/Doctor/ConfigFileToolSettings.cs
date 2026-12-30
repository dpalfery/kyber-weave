using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Doctor;

namespace KyberWeave.Core.Doctor;

/// <summary>Reads the doctor's repository settings through the combined configuration repository.</summary>
/// <remarks>
/// The settings are the whole configuration's answer, not a read of single keys: a file that fails to load anywhere,
/// the Arbiter section included, leaves every one at its default.
/// </remarks>
/// <param name="config">Reads the repository's combined configuration.</param>
public sealed class ConfigFileToolSettings(IKyberWeaveConfigRepository config) : IRepositoryToolSettings
{
    /// <inheritdoc />
    public RepositoryToolSettings Read(string repositoryRoot)
    {
        KyberWeaveConfigLoadResult result = config.TryLoad(repositoryRoot);
        return result.Config is { } loaded
            ? new RepositoryToolSettings(loaded.StopsOnToolFailure, loaded.WorktreeIndexHook) { GateCommands = Commands(loaded.Review) }
            : new RepositoryToolSettings();
    }

    private static IReadOnlyList<GateCommand> Commands(ReviewConfig review) =>
    [
        .. review.Gates.Select(gate => new GateCommand(gate.Id, gate.Os, gate.Run, gate.WorkingDirectory)),
        .. review.TechnologyGates.Values.Concat(review.TaskGates.Values)
            .SelectMany(gates => gates)
            .Select(gate => new GateCommand(gate.Id, gate.Os, gate.Run, gate.WorkingDirectory)),
    ];
}
