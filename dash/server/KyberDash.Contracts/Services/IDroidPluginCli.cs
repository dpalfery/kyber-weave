namespace KyberDash.Contracts.Services;

/// <summary>Outcome of one <c>droid plugin</c> command.</summary>
/// <param name="ExitCode">Process exit code. 127 means the executable was not found. 124 means the command timed out.</param>
/// <param name="StandardOutput">Captured stdout.</param>
/// <param name="StandardError">Captured stderr.</param>
public readonly record struct DroidCliResult(int ExitCode, string StandardOutput, string StandardError);

/// <summary>
/// Seam over Factory Droid's plugin and marketplace commands. KyberDash never edits
/// the owner's Factory settings files; it asks the harness to.
/// </summary>
public interface IDroidPluginCli
{
    /// <summary>Returns <see langword="true"/> when the <c>droid</c> executable can be started.</summary>
    /// <param name="cancellationToken">Cancels the probe.</param>
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default);

    /// <summary>Runs <c>droid plugin list --scope user</c>.</summary>
    /// <param name="cancellationToken">Cancels the command.</param>
    Task<DroidCliResult> ListPluginsAsync(CancellationToken cancellationToken = default);

    /// <summary>Runs <c>droid plugin marketplace list</c>.</summary>
    /// <param name="cancellationToken">Cancels the command.</param>
    Task<DroidCliResult> ListMarketplacesAsync(CancellationToken cancellationToken = default);

    /// <summary>Runs <c>droid plugin marketplace add</c> for <paramref name="marketplaceRoot"/>.</summary>
    /// <param name="marketplaceRoot">Absolute path of the Kyber-owned marketplace tree.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    Task<DroidCliResult> AddMarketplaceAsync(string marketplaceRoot, CancellationToken cancellationToken = default);

    /// <summary>Runs <c>droid plugin install kyberdash-factory@kyberdash --scope user</c>.</summary>
    /// <param name="cancellationToken">Cancels the command.</param>
    Task<DroidCliResult> InstallPluginAsync(CancellationToken cancellationToken = default);

    /// <summary>Runs <c>droid plugin update kyberdash-factory@kyberdash --scope user</c>.</summary>
    /// <param name="cancellationToken">Cancels the command.</param>
    Task<DroidCliResult> UpdatePluginAsync(CancellationToken cancellationToken = default);
}
