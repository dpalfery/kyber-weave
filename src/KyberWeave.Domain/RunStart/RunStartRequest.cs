using KyberWeave.Core.Configuration;

namespace KyberWeave.Domain.RunStart;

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
