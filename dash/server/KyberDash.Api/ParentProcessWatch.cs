using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace KyberDash.Api;

/// <summary>
/// Stops the engine when the process that launched it goes away. A tray that is hard-killed or
/// crashes runs no cleanup, so only the engine can notice.
/// </summary>
/// <remarks>
/// Opt-in: the tray names itself in <see cref="EnvironmentVariable"/>. An engine a person starts
/// from a terminal, launchd or <c>nohup</c> carries no value and is not tied to anything. The
/// variable names the tray rather than the direct parent because the tray may launch the engine
/// through the <c>kyberdash</c> wrapper, and an engine that predates it ignores it.
/// </remarks>
public static class ParentProcessWatch
{
    /// <summary>Process id of the launcher to outlive no longer than.</summary>
    public const string EnvironmentVariable = "KYBERDASH_PARENT_PID";

    /// <summary>How long an orderly shutdown may take before the engine is ended anyway.</summary>
    public static readonly TimeSpan ShutdownGrace = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The launcher's process id, or <see langword="null"/> when the value names none. This
    /// process's own id names none: waiting on it would never end.
    /// </summary>
    /// <param name="value">The raw environment value.</param>
    public static int? ParsePid(string? value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int pid) && pid > 0 && pid != Environment.ProcessId
            ? pid
            : null;

    /// <summary>
    /// Waits for <paramref name="parentPid"/> to exit, asks for a shutdown, and calls
    /// <paramref name="forceExit"/> if this process is still here after <paramref name="grace"/>.
    /// </summary>
    /// <param name="parentPid">The process to wait on.</param>
    /// <param name="shutdown">Begins the orderly shutdown.</param>
    /// <param name="forceExit">Ends this process when the orderly shutdown did not.</param>
    /// <param name="grace">Time allowed for the orderly shutdown.</param>
    public static async Task WatchAsync(int parentPid, Action shutdown, Action forceExit, TimeSpan grace)
    {
        ArgumentNullException.ThrowIfNull(shutdown);
        ArgumentNullException.ThrowIfNull(forceExit);

        try
        {
            using Process parent = Process.GetProcessById(parentPid);
            await parent.WaitForExitAsync().ConfigureAwait(false);
        }
        // slopwatch-ignore: SW003 no process has that id, so the launcher is already gone and shutdown follows
        catch (ArgumentException)
        {
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            await TryReportAsync(
                $"cannot watch launcher process {parentPid.ToString(CultureInfo.InvariantCulture)}: {exception.Message}").ConfigureAwait(false);
            return;
        }

        try
        {
            shutdown();
        }
        finally
        {
            // A shutdown callback that throws must not cost the backstop.
            await Task.Delay(grace).ConfigureAwait(false);
            await TryReportAsync(
                "shutdown did not finish after the launcher exited; ending the process").ConfigureAwait(false);
            forceExit();
        }
    }

    private static async Task TryReportAsync(string message)
    {
        try
        {
            await Console.Error.WriteLineAsync($"kyberdash-api: {message}").ConfigureAwait(false);
        }
        // slopwatch-ignore: SW003 the launcher held the other end of stderr, so a broken stream is expected and must not stop the exit
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }
}
