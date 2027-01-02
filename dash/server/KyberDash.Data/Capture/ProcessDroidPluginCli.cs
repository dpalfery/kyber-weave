using System.ComponentModel;
using System.Diagnostics;
using KyberDash.Contracts.Services;
using KyberDash.Core.Processes;

namespace KyberDash.Data.Capture;

/// <summary>
/// Starts the <c>droid</c> executable for plugin and marketplace commands through
/// <see cref="ProcessRunner"/>.
/// </summary>
public class ProcessDroidPluginCli : IDroidPluginCli
{
    /// <summary>Exit code reported when a <c>droid</c> command exceeds its bound.</summary>
    public const int TimeoutExitCode = 124;

    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Shared production instance.</summary>
    public static ProcessDroidPluginCli Instance { get; } = new();

    /// <inheritdoc />
    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        DroidCliResult result = await RunAsync(["--version"], cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }

    /// <inheritdoc />
    public Task<DroidCliResult> ListPluginsAsync(CancellationToken cancellationToken = default) =>
        RunAsync(["plugin", "list", "--scope", "user"], cancellationToken);

    /// <inheritdoc />
    public Task<DroidCliResult> ListMarketplacesAsync(CancellationToken cancellationToken = default) =>
        RunAsync(["plugin", "marketplace", "list"], cancellationToken);

    /// <inheritdoc />
    public Task<DroidCliResult> AddMarketplaceAsync(string marketplaceRoot, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(marketplaceRoot);
        return RunAsync(["plugin", "marketplace", "add", marketplaceRoot], cancellationToken);
    }

    /// <inheritdoc />
    public Task<DroidCliResult> InstallPluginAsync(CancellationToken cancellationToken = default) =>
        RunAsync(["plugin", "install", "kyberdash-factory@kyberdash", "--scope", "user"], cancellationToken);

    /// <inheritdoc />
    public Task<DroidCliResult> UpdatePluginAsync(CancellationToken cancellationToken = default) =>
        RunAsync(["plugin", "update", "kyberdash-factory@kyberdash", "--scope", "user"], cancellationToken);

    private static async Task<DroidCliResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        try
        {
            ProcessStartInfo startInfo = new("droid")
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (string argument in arguments)
                startInfo.ArgumentList.Add(argument);

            ProcessResult result = await ProcessRunner.RunAsync(
                    startInfo,
                    standardInput: string.Empty,
                    timeout: CommandTimeout,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            return new DroidCliResult(result.ExitCode, result.StandardOutput, result.StandardError);
        }
        catch (Win32Exception ex)
        {
            return new DroidCliResult(127, string.Empty, ex.Message);
        }
        catch (TimeoutException ex)
        {
            return new DroidCliResult(TimeoutExitCode, string.Empty, ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return new DroidCliResult(127, string.Empty, ex.Message);
        }
    }
}
