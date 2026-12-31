using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.Json;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.FileSystem;
using KyberWeave.Core.Processes;
using KyberWeave.Domain.Arbiter;
using KyberWeave.Domain.Files;
using KyberWeave.Domain.Update;

namespace KyberWeave.Application.Update;

/// <summary>
/// Resolves a GitHub Release and replaces the running CLI (and sibling MCP) in place.
/// </summary>
/// <remarks>
/// This does not shell out to <c>install.sh</c>: replacing a running image, Windows
/// <c>.zip</c> assets, and unit tests all need a C# path. The script remains the
/// documented first-install channel and reads the same Release assets.
/// </remarks>
internal sealed class SelfUpdater : IDisposable
{
    private const string CliBaseName = "kyber-weave";
    private const string McpBaseName = "kyber-weave-mcp";
    private const string KyberDashBaseName = "kyberdash";
    private static readonly string[] KyberDashSiblingBaseNames = ["kyberdash-api", "kyberdash-mcp"];
    private const string ArbiterBaseName = "kyber-weave-arbiter";

    /// <summary>
    /// First release whose <c>build-kyberdash</c> job succeeded and published
    /// <c>kyberdash-&lt;rid&gt;</c> assets; every earlier tag has none. An update that
    /// resolves an older release must not ask for the archive, because a missing asset
    /// fails the whole update — including the CLI replacement that would have worked.
    /// <c>KYBERDASH_MIN_VERSION</c> in <c>scripts/install.sh</c> is the same floor.
    /// </summary>
    private const string KyberDashMinVersion = "0.1.7-rc.9";

    /// <summary>
    /// First release whose build published <c>kyber-weave-arbiter-&lt;rid&gt;</c>
    /// assets; every earlier tag has none. An update that resolves an older release
    /// must not ask for the archive, because a missing asset fails the whole update —
    /// including the CLI replacement that would have worked.
    /// <c>ARBITER_MIN_VERSION</c> in <c>scripts/install.sh</c> is the same floor.
    /// </summary>
    private const string ArbiterMinVersion = "0.1.7-rc.17";

    /// <summary>
    /// First release whose <c>build-tray</c> job publishes the tray installers.
    /// </summary>
    /// <remarks>
    /// Confirmed against release v0.1.7-rc.13 where the <c>build-tray</c> job
    /// first published the macOS and Windows tray installers. The floor exists
    /// so an update resolving an older release does not delegate to a tray that
    /// release never carried.
    /// </remarks>
    private const string TrayMinVersion = "0.1.7-rc.13";

    /// <summary>Where <c>kyberdash menubar</c> records what it installed.</summary>
    private const string TrayRecordFile = "tray.json";

    private readonly GitHubReleaseClient _releases;
    private readonly SelfUpdateHost _host;
    private readonly IWritableFileSystem _files;
    private readonly IPathResolver _paths;
    private readonly IProcessEnvironment _environment;
    private readonly Action<string> _log;
    private readonly Func<string, IReadOnlyList<string>, int> _runProcess;
    private readonly Func<string, bool> _canWriteDirectory;
    private readonly Func<string, IReadOnlyList<string>, CancellationToken, Task<ProcessResult>> _captureProcess;
    private readonly ISelfUpdateSystem _system;
    private readonly CopilotPromptRefresher? _copilotPrompt;
    private readonly IArbiterRefreshTargets? _arbiterTargets;
    private readonly IArbiterHookRefresher? _arbiterHookRefresher;
    private readonly Func<string, IReadOnlyList<string>, bool, int>? _finishingProcess;

    /// <param name="handler">The transport the release client sends through.</param>
    /// <param name="host">The running binary's snapshot.</param>
    /// <param name="files">The staging, backup and probe file operations.</param>
    /// <param name="paths">Resolves the two paths the update compares.</param>
    /// <param name="environment">Reads the home directory and the environment variables the update consults.</param>
    /// <param name="system">The processes, archives and binary replacements the update touches.</param>
    /// <param name="log">Receives one line per step.</param>
    /// <param name="runProcess">Runs the tray verb; defaults to the system adapter's.</param>
    /// <param name="canWriteDirectory">Probes the install directory; defaults to the system adapter's.</param>
    /// <param name="finishingProcess">Starts the hand-off child and the rehearsal; defaults to the system adapter's.</param>
    /// <param name="arbiterTargets">What the arbiter hook refresh covers; required when a refresher is given.</param>
    /// <param name="copilotPrompt">Refreshes the installed Copilot prompt file; null leaves it untouched. The update service always supplies it.</param>
    /// <param name="captureProcess">
    /// Runs a KyberDash verb whose output decides the next step (the engine verdict, the plugin verdict).
    /// Separate from <paramref name="runProcess"/> because that seam returns only an exit code, and the guidance
    /// lines depend on what the verb printed. Tests pass a fake so no reconciliation starts a real process.
    /// </param>
    /// <param name="arbiterHookRefresher">
    /// Refreshes rendered arbiter hooks after the binaries move, for registered projects with
    /// <c>arbiter.enabled</c>. Injected, never shelled out: tests pass a recording fake.
    /// </param>
    internal SelfUpdater(
        HttpMessageHandler handler,
        SelfUpdateHost host,
        IWritableFileSystem files,
        IPathResolver paths,
        IProcessEnvironment environment,
        ISelfUpdateSystem system,
        Action<string>? log = null,
        Func<string, IReadOnlyList<string>, int>? runProcess = null,
        Func<string, bool>? canWriteDirectory = null,
        Func<string, IReadOnlyList<string>, CancellationToken, Task<ProcessResult>>? captureProcess = null,
        IArbiterHookRefresher? arbiterHookRefresher = null,
        Func<string, IReadOnlyList<string>, bool, int>? finishingProcess = null,
        IArbiterRefreshTargets? arbiterTargets = null,
        CopilotPromptRefresher? copilotPrompt = null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(system);
        if (arbiterHookRefresher is not null)
            ArgumentNullException.ThrowIfNull(arbiterTargets);
        _host = host;
        _files = files;
        _paths = paths;
        _environment = environment;
        _log = log ?? (_ => { });
        _system = system;
        _arbiterTargets = arbiterTargets;
        _copilotPrompt = copilotPrompt;
        _runProcess = runProcess ?? _system.RunProcess;
        _captureProcess = captureProcess ?? _system.RunCaptureAsync;
        _arbiterHookRefresher = arbiterHookRefresher;
        _finishingProcess = finishingProcess;
        // A seam because the refusal cannot be provoked through mode bits everywhere:
        // root and Windows both write through a read-only POSIX mode.
        _canWriteDirectory = canWriteDirectory ?? _system.CanWriteDirectory;
        _releases = new GitHubReleaseClient(
            handler,
            host.CurrentVersion,
            _environment.GetVariable);
    }

    internal async Task<SelfUpdateOutcome> RunAsync(
        SelfUpdateOptions options,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await RunCoreAsync(options, cancellationToken).ConfigureAwait(false);
        }
        catch (SelfUpdateException ex)
        {
            return new SelfUpdateOutcome(1, ex.Message);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Only an HttpClient timeout lands here; a cancel the user asked for propagates as itself.
            return new SelfUpdateOutcome(
                1,
                "the GitHub request timed out. Check the network connection and retry.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException
                                       or InvalidDataException)
        {
            return new SelfUpdateOutcome(1, ex.Message);
        }
    }

    public void Dispose()
    {
        _releases.Dispose();
    }

    private async Task<SelfUpdateOutcome> RunCoreAsync(
        SelfUpdateOptions options,
        CancellationToken cancellationToken)
    {
        if (options.FinishUpdate)
            return await FinishUpdateAsync(options, cancellationToken).ConfigureAwait(false);

        if (options.ReleaseCandidate && !string.IsNullOrWhiteSpace(options.Version))
        {
            throw new SelfUpdateException(
                "--release-candidate cannot be combined with a version. Pin with 'kyber-weave update 0.2.0-rc.1' or omit the version.");
        }

        EnsureReleaseInstallChannel();

        string version;
        if (!string.IsNullOrWhiteSpace(options.Version))
        {
            version = ReleaseVersion.Normalize(options.Version);
        }
        else if (options.ReleaseCandidate)
        {
            _log("resolving latest release (including candidates)…");
            version = await _releases.ResolveNewestListedAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            _log("resolving latest release…");
            version = await _releases.ResolveLatestStableAsync(cancellationToken).ConfigureAwait(false);
        }

        bool windows = _host.IsWindows || PlatformRid.IsWindowsRid(_host.Rid);
        string current = ReleaseVersion.Normalize(_host.CurrentVersion);
        if (string.Equals(current, version, StringComparison.Ordinal))
        {
            // Nothing to download, but a new kyberdash can still be running an old engine, a tray, or an
            // OpenCode plugin file. Reconciling here is what clears a stale engine with one command (C3).
            return await RunPostUpdateAsync(options, version, windows, releaseChanged: false, cancellationToken).ConfigureAwait(false);
        }

        string tag = ReleaseVersion.Tag(version);
        string work = _files.CreateTemporaryDirectory("kyber-weave-update-");
        try
        {
            _log($"installing {tag} ({_host.Rid}) → {_host.InstallDirectory}");
            string sums = await _releases.DownloadChecksumsAsync(tag, cancellationToken).ConfigureAwait(false);
            List<(string BaseName, string ExtractedPath, string Destination)> staged =
            [
                await StageBinaryAsync(CliBaseName, _host.Rid, tag, windows, sums, work, cancellationToken).ConfigureAwait(false)
            ];
            if (!options.NoMcp)
            {
                staged.Add(await StageBinaryAsync(
                    McpBaseName,
                    _host.Rid,
                    tag,
                    windows,
                    sums,
                    work,
                    cancellationToken).ConfigureAwait(false));
            }

            // KyberDash carries its own RID (darwin-* on macOS, matching linux-*/win-x64 elsewhere).
            if (ShouldUpdateKyberDash(options, version, windows))
            {
                staged.AddRange(await StageKyberDashBinariesAsync(
                    PlatformRid.KyberDashRid(_host.Rid),
                    tag,
                    windows,
                    sums,
                    work,
                    cancellationToken).ConfigureAwait(false));
            }

            // The arbiter ships like kyber-weave-mcp, under this host's .NET RID.
            if (ShouldUpdateArbiter(options, version, windows, sums))
            {
                staged.Add(await StageBinaryAsync(
                    ArbiterBaseName,
                    _host.Rid,
                    tag,
                    windows,
                    sums,
                    work,
                    cancellationToken).ConfigureAwait(false));
            }

            // This process's own image is committed last. Overwriting it costs the runtime the ability
            // to load any assembly it has not already touched, because a single-file host reads bundled
            // assemblies back out of the executable by path. So the swap belongs after the work that can
            // still fail, and after it this process does only what the hand-off needs: start the new
            // kyber-weave. The rehearsal below runs that start path once while the image is still valid.
            staged =
            [
                .. staged.Where(item => !IsRunningImage(item.Destination)),
                .. staged.Where(item => IsRunningImage(item.Destination))
            ];

            RehearseHandOff(_host.ProcessPath);

            string backupDir = _files.CreateTemporaryDirectory("kyber-weave-backup-");
            try
            {
                List<(string BackupPath, string Destination, bool Existed)> backups = [];
                foreach ((string BaseName, string ExtractedPath, string Destination) item in staged)
                {
                    string backupFile = Path.Combine(backupDir, item.BaseName + ".bak");
                    bool existed = _files.FileExists(item.Destination);
                    if (existed)
                    {
                        _system.CopyFile(item.Destination, backupFile, overwrite: true);
                    }

                    backups.Add((backupFile, item.Destination, existed));
                }

                try
                {
                    foreach ((string BaseName, string ExtractedPath, string Destination) item in staged)
                        await CommitBinaryAsync(item.BaseName, tag, windows, item.ExtractedPath, item.Destination, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    foreach ((string BackupPath, string Destination, bool Existed) backup in backups)
                    {
                        try
                        {
                            if (backup.Existed && _files.FileExists(backup.BackupPath))
                            {
                                _system.CopyFile(backup.BackupPath, backup.Destination, overwrite: true);
                            }
                            else if (!backup.Existed && _files.FileExists(backup.Destination))
                            {
                                _files.DeleteFile(backup.Destination);
                            }
                        }
                        // slopwatch-ignore: SW003 rollback failure is best effort before the original failure is rethrown
                        catch (Exception ex) when (FileFailure.Is(ex))
                        {
                            // Best-effort rollback
                        }
                    }

                    throw;
                }
            }
            finally
            {
                try
                {
                    _files.DeleteTreeNoFollow(backupDir);
                }
                // slopwatch-ignore: SW003 finally runs after commit or after rollback rethrow; only IOException or UnauthorizedAccessException from DeleteTreeNoFollow(backupDir) is swallowed, other cleanup failures propagate and can replace an in-flight commit or rollback exception
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        finally
        {
            try
            {
                _files.DeleteTreeNoFollow(work);
            }
            // slopwatch-ignore: SW003 outer finally always runs; only IOException or UnauthorizedAccessException from DeleteTreeNoFollow(work) is swallowed, other cleanup failures propagate and can replace an in-flight exception
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Temp leftovers are harmless; the binaries are already in place.
            }
        }

        // The binaries are committed, so the post-update steps run in the new kyber-weave: the KyberDash steps, the
        // arbiter hook refresh and their messages. A failed hand-off is reported with its retry and is not rolled back.
        int handOffExit = HandOff(options, version, windows);
        if (handOffExit != 0)
            return new SelfUpdateOutcome(
                handOffExit,
                UnfinishedHandOffMessage(version, handOffExit, RetryFlags(options)));

        string installed = Path.Combine(
            _host.InstallDirectory,
            BinaryInstaller.InstalledFileName(CliBaseName, windows));
        return new SelfUpdateOutcome(0, $"updated kyber-weave {version} → {installed}");
    }

    /// <summary>
    /// Finish mode, run by the installed kyber-weave that the old process started after the swap. It runs the
    /// post-update steps for the version this binary is: the KyberDash steps, then the arbiter hook refresh, in-process.
    /// It downloads, resolves and commits nothing, and prints no outcome line, because the process that started it does.
    /// </summary>
    private async Task<SelfUpdateOutcome> FinishUpdateAsync(
        SelfUpdateOptions options,
        CancellationToken cancellationToken)
    {
        if (options.ReleaseCandidate)
        {
            throw new SelfUpdateException(
                "--finish-update cannot be combined with --release-candidate. It finishes one named version.");
        }

        // Finish mode is reachable from `dotnet run` or a `dotnet tool` install when the hidden flag
        // is passed explicitly, so it runs the same releases-channel check every other path enforces.
        // It runs before the version guards to match RunCore (line 186 runs before the version work):
        // a refused channel on a mismatched version reports the channel refusal, not the mismatch.
        EnsureReleaseInstallChannel();

        if (string.IsNullOrWhiteSpace(options.Version))
        {
            throw new SelfUpdateException(
                "usage: kyber-weave update <version> --finish-update. Name the version the update installed.");
        }

        string version = ReleaseVersion.Normalize(options.Version);
        string current = ReleaseVersion.Normalize(_host.CurrentVersion);
        if (!string.Equals(current, version, StringComparison.Ordinal))
        {
            throw new SelfUpdateException(
                $"--finish-update finishes the update to the version that runs it. This kyber-weave is {current}, but {version} was asked for.");
        }

        bool windows = _host.IsWindows || PlatformRid.IsWindowsRid(_host.Rid);
        return await RunPostUpdateAsync(options, version, windows, releaseChanged: true, cancellationToken).ConfigureAwait(false);
    }

    private async Task<SelfUpdateOutcome> RunPostUpdateAsync(
        SelfUpdateOptions options,
        string version,
        bool windows,
        bool releaseChanged,
        CancellationToken cancellationToken)
    {
        SelfUpdateException? kyberDashFailure = null;
        try
        {
            await ReconcileKyberDashAsync(options, version, windows, releaseChanged, cancellationToken).ConfigureAwait(false);
        }
        catch (SelfUpdateException ex)
        {
            kyberDashFailure = ex;
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await RefreshArbiterHooksAsync(options, version, windows, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (kyberDashFailure is not null && ex is not OperationCanceledException)
        {
            _log($"warning: {kyberDashFailure.Message}");
            throw;
        }

        RefreshCopilotPrompt();
        if (kyberDashFailure is not null)
            return new SelfUpdateOutcome(1, kyberDashFailure.Message);

        return new SelfUpdateOutcome(0, releaseChanged ? string.Empty : $"already on {version}");
    }

    /// <summary>
    /// Starts the installed kyber-weave to finish the update, after every binary is committed. The old process cannot
    /// load the assemblies the post-update steps need, so it does nothing else after the swap. The child's output is
    /// inherited, so its own lines reach the owner.
    /// </summary>
    /// <returns>The child's exit code.</returns>
    private int HandOff(SelfUpdateOptions options, string version, bool windows)
    {
        string installed = Path.Combine(
            _host.InstallDirectory,
            BinaryInstaller.InstalledFileName(CliBaseName, windows));
        List<string> arguments = ["update", version, "--finish-update"];
        if (options.NoKyberDash)
            arguments.Add("--no-kyberdash");
        if (options.NoMenubar)
            arguments.Add("--no-menubar");
        if (options.NoArbiter)
            arguments.Add("--no-arbiter");
        if (options.NoRestart)
            arguments.Add("--no-restart");

        _log("finishing the update in the new kyber-weave…");
        try
        {
            return StartChild(installed, arguments, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception
                                       or InvalidOperationException or TimeoutException
                                       or AggregateException)
        {
            // The binaries are already committed, so this names the state and the one command that finishes it.
            throw new SelfUpdateException(
                $"kyber-weave {version} is installed, but the last steps did not finish: {EndSentence(DescribeFailure(ex))} " +
                $"Run kyber-weave update {version}{RetryFlags(options)} to finish them.");
        }
    }

    /// <summary>
    /// Runs the hand-off's start path once with <c>--version</c>, before anything installed changes. Its purpose is to
    /// load, while the old image is still whole, what the start path needs. The result is ignored, because the real
    /// hand-off reports its own failure.
    /// </summary>
    private void RehearseHandOff(string processPath)
    {
        try
        {
            StartChild(processPath, ["--version"], true);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException
                                       or UnauthorizedAccessException or TimeoutException)
        {
            _log($"the hand-off rehearsal did not complete ({ex.Message}); the hand-off will report any failure");
        }
    }

    /// <summary>
    /// Starts a child through the injected seam, or through the production start when none is injected. The rehearsal
    /// and the hand-off both come here, so they differ only in whether output is discarded and in their bound.
    /// </summary>
    private int StartChild(string fileName, IReadOnlyList<string> arguments, bool discardOutput)
    {
        if (_finishingProcess is not null)
            return _finishingProcess(fileName, arguments, discardOutput);

        return _system.StartFinishingProcess(fileName, arguments, discardOutput);
    }

    /// <summary>The forwarded opt-outs as a single leading-space token, empty when none were forwarded.</summary>
    /// <remarks>
    /// The hand-off passes the owner's <c>--no-*</c> flags to the finishing child. A retry, whether this CLI prints it
    /// or the user types it, has to carry the same flags, or the retry re-runs the steps the owner explicitly opted
    /// out of.
    /// </remarks>
    internal static string RetryFlags(SelfUpdateOptions options)
    {
        List<string> flags = new(capacity: 4);
        if (options.NoKyberDash) flags.Add("--no-kyberdash");
        if (options.NoMenubar) flags.Add("--no-menubar");
        if (options.NoArbiter) flags.Add("--no-arbiter");
        if (options.NoRestart) flags.Add("--no-restart");
        return flags.Count == 0 ? string.Empty : " " + string.Join(' ', flags);
    }

    private static string UnfinishedHandOffMessage(string version, int exitCode, string retryFlags)
    {
        return $"kyber-weave {version} is installed, but the post-update steps did not finish: the new kyber-weave exited " +
               $"{exitCode}, and its output above says why. The binaries are already updated. " +
               $"Run kyber-weave update {version}{retryFlags} to finish them.";
    }

    /// <summary>Whether to delegate to <c>kyberdash menubar --update</c>.</summary>
    /// <remarks>
    /// Mirrors <see cref="ShouldUpdateKyberDash"/>, and for the same reason:
    /// update replaces what is installed, it does not add a surface the user
    /// left out. Every skip is logged, because a silent one reads as the update
    /// having covered the tray when it did not.
    /// </remarks>
    private bool ShouldUpdateTray(SelfUpdateOptions options, string version, bool windows, bool releaseChanged)
    {
        if (options.NoMenubar)
        {
            _log("--no-menubar given; leaving the KyberDash tray unchanged");
            return false;
        }

        if (ReleaseVersion.Compare(version, TrayMinVersion) < 0)
        {
            _log(
                $"release {version} predates the KyberDash tray (first published in {TrayMinVersion}); leaving the tray unchanged");
            return false;
        }

        string record = Path.Combine(TrayConfigDirectory(), TrayRecordFile);
        if (!_files.FileExists(record))
        {
            _log($"no tray install recorded in {record}; install it with `kyberdash menubar`");
            return false;
        }

        // With no release change the binaries did not move, so the tray is relaunched only when the
        // tray that is running was recorded older than the kyberdash just reconciled.
        if (!releaseChanged)
        {
            string? recorded = ReadRecordedTrayVersion(record);
            if (recorded is null)
            {
                _log($"the tray record {record} has no readable version; leaving the KyberDash tray unchanged");
                return false;
            }

            if (ReleaseVersion.Compare(recorded, version) >= 0)
            {
                _log($"the KyberDash tray is already on {recorded}; leaving it unchanged");
                return false;
            }

            _log($"the KyberDash tray is on {recorded}, older than kyberdash {version}; relaunching it");
        }

        string kyberdash = Path.Combine(
            _host.InstallDirectory,
            BinaryInstaller.InstalledFileName(KyberDashBaseName, windows));
        if (!_files.FileExists(kyberdash))
        {
            _log($"kyberdash is not installed in {_host.InstallDirectory}; leaving the KyberDash tray unchanged");
            return false;
        }

        return true;
    }

    /// <summary>
    /// Whether a tray owns the engine: not <c>--no-menubar</c>, a release that ships the tray, a recorded tray install
    /// and an installed kyberdash. The checks mirror <see cref="ShouldUpdateTray"/> but are silent, because a false
    /// answer hands over to the path that logs the reason.
    /// </summary>
    private bool IsTrayManaged(SelfUpdateOptions options, string version, bool windows)
    {
        return !options.NoMenubar
               && ReleaseVersion.Compare(version, TrayMinVersion) >= 0
               && _files.FileExists(Path.Combine(TrayConfigDirectory(), TrayRecordFile))
               && _files.FileExists(InstalledKyberDash(windows));
    }

    /// <summary>
    /// Whether the recorded tray is older than the kyberdash just reconciled. Only asked when the release did not
    /// change: a changed release restarts the tray whatever the record says.
    /// </summary>
    private bool IsTrayOlder(string version, bool releaseChanged)
    {
        if (releaseChanged)
            return false;

        string record = Path.Combine(TrayConfigDirectory(), TrayRecordFile);
        string? recorded = ReadRecordedTrayVersion(record);
        if (recorded is null)
        {
            _log($"the tray record {record} has no readable version; treating the KyberDash tray as current");
            return false;
        }

        if (ReleaseVersion.Compare(recorded, version) >= 0)
        {
            _log($"the KyberDash tray is already on {recorded}");
            return false;
        }

        _log($"the KyberDash tray is on {recorded}, older than kyberdash {version}; relaunching it");
        return true;
    }

    /// <summary>
    /// Restarts the tray so it, and not a detached process, owns the engine, but only when the engine needs it: a
    /// changed release, an older tray, an engine on another version, or a tray running without an engine.
    /// A release change or a tray older than the installed kyberdash always restarts the tray, with an update.
    /// Otherwise a stopped tray or engine is never started; a running tray restarts only when its engine is missing
    /// or on another version.
    /// </summary>
    /// <remarks>
    /// A kyberdash that predates these verbs falls back to today's path (engine ensure, then the tray update when due).
    /// With no release change and an up-to-date tray, a probe that finds no engine and no tray ends the step. Every
    /// failure is named and says the binaries are already updated; one after the tray was quit also says the tray and
    /// engine are stopped and names the command that starts them.
    /// </remarks>
    private async Task RestartTrayWithOwnedEngineAsync(
        bool windows,
        string version,
        bool releaseChanged,
        bool trayOlder,
        CancellationToken cancellationToken)
    {
        string kyberdash = InstalledKyberDash(windows);
        bool restartForRelease = releaseChanged || trayOlder;
        string[] verify = ["engine", "verify", "--version", version, "--wait", "0"];

        _log("checking the KyberDash engine…");
        ProcessResult probe = await CaptureVerbAsync(kyberdash, verify, version, false, cancellationToken).ConfigureAwait(false);
        if (PredatesTheVerbs(probe))
        {
            _log("this KyberDash predates the tray restart; checking the engine the earlier way");
            await EnsureEngineAsync(windows, cancellationToken).ConfigureAwait(false);
            if (restartForRelease)
                UpdateTray(windows, version);
            return;
        }

        if (!restartForRelease)
        {
            switch (probe.ExitCode)
            {
                case 0:
                    _log($"{FirstLine(probe.StandardOutput, "the KyberDash engine is running")}; nothing to restart");
                    return;
                case 1:
                    ProcessResult running = await CaptureVerbAsync(
                        kyberdash,
                        ["menubar", "--running"],
                        version,
                        false,
                        cancellationToken).ConfigureAwait(false);
                    if (running.ExitCode == 0)
                    {
                        _log("the KyberDash tray is running without an engine; restarting it");
                    }
                    else if (running.ExitCode == 1)
                    {
                        _log("the KyberDash engine and tray are not running; leaving them stopped");
                        return;
                    }
                    else
                    {
                        throw StepFailed(kyberdash, ["menubar", "--running"], version, false,
                            $"exited {running.ExitCode}{Reason(running)}");
                    }

                    break;
                case 3:
                    _log($"{FirstLine(probe.StandardOutput, "the KyberDash engine runs another version")}; restarting the tray");
                    break;
                default:
                    throw StepFailed(kyberdash, verify, version, false, $"exited {probe.ExitCode}{Reason(probe)}");
            }
        }

        await RunVerbAsync(kyberdash, ["menubar", "--quit"], version, false, "quitting the KyberDash tray", cancellationToken).ConfigureAwait(false);
        await RunVerbAsync(kyberdash, ["engine", "stop"], version, true, "stopping the KyberDash engine", cancellationToken).ConfigureAwait(false);
        if (restartForRelease)
            await RunTrayUpdateAsync(kyberdash, version, cancellationToken).ConfigureAwait(false);
        else
            await RunVerbAsync(kyberdash, ["menubar", "--launch"], version, true, "launching the KyberDash tray", cancellationToken).ConfigureAwait(false);
        await RunVerbAsync(
            kyberdash,
            ["engine", "verify", "--version", version, "--wait", "60"],
            version,
            true,
            "verifying the KyberDash engine",
            cancellationToken).ConfigureAwait(false);
        await RunVerbAsync(kyberdash, ["menubar", "--running"], version, true, "checking the KyberDash tray", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The line an older kyberdash prints for <c>engine verify</c>, which it does not have.</summary>
    private const string PreVerbUsageLine = "Usage: kyberdash engine ensure --if-running [--state-dir <dir>]";

    /// <summary>
    /// True when a verb's answer shows a kyberdash that predates the restart verbs: its usage line with exit 2, or the
    /// words "unknown command" at any exit code, which is how <c>EnsureEngine</c> recognises an old binary too.
    /// </summary>
    private static bool PredatesTheVerbs(ProcessResult result)
    {
        if (MentionsUnknownCommand(result))
            return true;

        return result.ExitCode == 2 && (result.StandardOutput + "\n" + result.StandardError).Contains(
            PreVerbUsageLine, StringComparison.Ordinal);
    }

    /// <summary>Runs one KyberDash verb through the capture seam, and turns a start failure or a timeout into a named failure.</summary>
    private async Task<ProcessResult> CaptureVerbAsync(
        string kyberdash,
        IReadOnlyList<string> args,
        string version,
        bool quitDone,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _captureProcess(kyberdash, args, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            throw StepFailed(kyberdash, args, version, quitDone, $"did not finish and was stopped. {ex.Message}");
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException
                                       or UnauthorizedAccessException)
        {
            throw StepFailed(kyberdash, args, version, quitDone, $"could not start: {ex.Message}");
        }
    }

    /// <summary>Runs one restart verb, requires exit 0 and logs the step with the verb's first output line.</summary>
    private async Task RunVerbAsync(
        string kyberdash,
        IReadOnlyList<string> args,
        string version,
        bool quitDone,
        string step,
        CancellationToken cancellationToken)
    {
        _log($"{step}…");
        ProcessResult result = await CaptureVerbAsync(kyberdash, args, version, quitDone, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw StepFailed(kyberdash, args, version, quitDone, $"exited {result.ExitCode}{Reason(result)}");

        string line = FirstLine(result.StandardOutput, string.Empty);
        _log(line.Length == 0 ? $"{step}: done" : $"{step}: {line}");
    }

    /// <summary>
    /// Runs <c>menubar --update</c> after the tray was quit, through the capture seam so a failure names the verb's
    /// first output line like every other restart step.
    /// </summary>
    private async Task RunTrayUpdateAsync(string kyberdash, string version, CancellationToken cancellationToken)
    {
        string[] args = ["menubar", "--update", "--version", version];
        _log("updating the KyberDash tray…");
        ProcessResult result = await CaptureVerbAsync(kyberdash, args, version, true, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw StepFailed(kyberdash, args, version, true, $"exited {result.ExitCode}{Reason(result)}");

        _log("updated the KyberDash tray");
    }

    /// <summary>
    /// The named failure of one restart step. Nothing is rolled back, so it says the binaries are already updated; after
    /// the tray was quit it also says what is stopped and which command starts it again.
    /// </summary>
    private static SelfUpdateException StepFailed(
        string kyberdash,
        IReadOnlyList<string> args,
        string version,
        bool quitDone,
        string detail)
    {
        string prefix = args.Count > 0 && args[0] == "engine"
            ? "the KyberDash engine step failed:"
            : "the KyberDash tray step failed:";
        string message = $"{prefix} `{kyberdash} {string.Join(' ', args)}` {EndSentence(detail)} The binaries are already updated.";
        if (quitDone)
        {
            bool updateFailed = args.Count > 1 && args[0] == "menubar" && args[1] == "--update";
            string recovery = updateFailed
                ? $"kyberdash menubar --update --version {version}"
                : "kyberdash menubar --launch";
            message += $" The KyberDash tray and engine are stopped; run `{recovery}` to start them.";
        }

        return new SelfUpdateException(message);
    }

    /// <summary>
    /// Brings the running KyberDash processes in line with the installed kyberdash: the engine (D12, C2, C3), the
    /// tray (D12), then the capture plugins (D13). Runs after the binaries commit on both the release-changed
    /// path and the "already on" path, so one command clears a stale engine.
    /// </summary>
    /// <remarks>
    /// A failed engine step throws a named failure, which the caller reports as exit 1. Nothing is rolled back: the
    /// binaries are already committed and are the new release. A failed plugin step is only a warning, because the
    /// plugin is an optional surface and the owner can rerun it with the printed command.
    /// </remarks>
    private async Task ReconcileKyberDashAsync(
        SelfUpdateOptions options,
        string version,
        bool windows,
        bool releaseChanged,
        CancellationToken cancellationToken)
    {
        if (options.NoKyberDash)
        {
            // Every step here is kyberdash itself. Running any of them would run whichever kyberdash is installed.
            _log("--no-kyberdash given; leaving the KyberDash engine, tray and capture plugin unchanged");
            return;
        }

        if (options.NoRestart)
        {
            _log("--no-restart given; leaving the KyberDash engine and tray running as they are");
        }
        else
        {
            if (IsTrayManaged(options, version, windows))
            {
                await RestartTrayWithOwnedEngineAsync(
                    windows,
                    version,
                    releaseChanged,
                    IsTrayOlder(version, releaseChanged),
                    cancellationToken).ConfigureAwait(false);
            }
            else
            {
                // No tray to own the engine: the engine alone is checked, and ShouldUpdateTray logs why the tray is left.
                await EnsureEngineAsync(windows, cancellationToken).ConfigureAwait(false);
                if (ShouldUpdateTray(options, version, windows, releaseChanged))
                    UpdateTray(windows, version);
            }
        }

        await UpdateCapturePluginAsync(windows, cancellationToken).ConfigureAwait(false);
        await UpdateFactoryCapturePluginAsync(windows, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Rewrites the installed Copilot system-prompt file to the text this binary ships, when the person installed it.
    /// </summary>
    /// <remarks>
    /// An absent file is left absent. Any failure is a warning: the binaries are already committed, and the update's exit
    /// code never depends on the prompt file.
    /// </remarks>
    private void RefreshCopilotPrompt()
    {
        string? home = ResolveHome();
        if (string.IsNullOrWhiteSpace(home))
            return;

        try
        {
            bool rewritten = _copilotPrompt?.Refresh(home, message => _log($"warning: {message}")) ?? false;
            if (rewritten)
                _log("refreshed the installed Copilot system prompt");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _log($"warning: the Copilot system prompt was not refreshed: {ex.Message}");
        }
    }

    /// <summary>
    /// Re-renders arbiter hooks for registered projects with <c>arbiter.enabled</c>, and for the global targets, once the
    /// binaries are new. Runs in-process inside the new kyber-weave, so it renders from that binary's own templates. Runs
    /// only when an arbiter is installed: update replaces what is installed, it does not add a surface the owner left out.
    /// Every failure after that check is a warning with exit 0, because the binaries are already committed.
    /// </summary>
    private async Task RefreshArbiterHooksAsync(
        SelfUpdateOptions options,
        string version,
        bool windows,
        CancellationToken cancellationToken)
    {
        if (options.NoArbiter || _arbiterHookRefresher is null || _arbiterTargets is null)
            return;

        string arbiter = Path.Combine(
            _host.InstallDirectory,
            BinaryInstaller.InstalledFileName(ArbiterBaseName, windows));
        if (!_files.FileExists(arbiter))
            return;

        try
        {
            // An unreadable registry leaves no project to refresh, but the global targets do not depend on it, so they are
            // still read and refreshed. The warning names the project part as not refreshed.
            IReadOnlyList<string> roots = [];
            bool registryRead = true;
            try
            {
                roots = _arbiterTargets.CollectEnabledProjectRoots();
            }
            catch (Exception ex) when (IsRegistryReadFailure(ex))
            {
                registryRead = false;
                WarnArbiterHooksNotRefreshed(
                    $"the project registry could not be read: {ex.Message}",
                    version,
                    options);
            }

            string? home = ResolveHome();
            bool hasConfiguredGlobalTargets = !string.IsNullOrWhiteSpace(home)
                && (_arbiterTargets.ReadGlobalTargets(home).Count > 0 || _arbiterTargets.OwnsGlobalPromptHook(home));

            if (!registryRead && !hasConfiguredGlobalTargets)
                return;

            ArbiterHookRefreshResult outcome = await _arbiterHookRefresher
                .RefreshAsync(roots, cancellationToken)
                .ConfigureAwait(false);

            if (roots.Count == 0 && !hasConfiguredGlobalTargets)
                _log("arbiter hooks are checked");
            else if (outcome.Failed > 0)
                _log($"warning: refreshed arbiter hooks for {outcome.Refreshed} project(s); " +
                     $"{outcome.Failed} failed");
            else
                _log($"refreshed arbiter hooks for {outcome.Refreshed} project(s)");
        }
        catch (Exception ex) when (ex is InvalidOperationException
            or IOException
            or UnauthorizedAccessException
            or InvalidDataException
            or BadImageFormatException
            or HttpRequestException
            or TimeoutException
            // A request timeout is a failed refresh; a cancel the user asked for propagates and stops the update.
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            WarnArbiterHooksNotRefreshed(DescribeFailure(ex), version, options);
        }
    }

    /// <summary>
    /// Whether a failure while reading the project registry is a registry failure. A program component that cannot load
    /// is an <see cref="IOException"/> too, so it is excluded by type and reported as a component instead.
    /// </summary>
    private static bool IsRegistryReadFailure(Exception ex)
    {
        return (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
               && !IsComponentLoadFailure(ex, out _);
    }

    private void WarnArbiterHooksNotRefreshed(string cause, string version, SelfUpdateOptions options)
    {
        _log($"warning: arbiter hooks were not refreshed: {EndSentence(cause)} " +
             $"The binaries are already updated; run kyber-weave update {version}{RetryFlags(options)} to retry.");
    }

    /// <summary>The cause a user reads: a component that could not load is named by its assembly, anything else is its own message.</summary>
    private static string DescribeFailure(Exception ex)
    {
        if (!IsComponentLoadFailure(ex, out string? assembly))
            return ex.Message;

        return $"a program component could not be loaded ({assembly}): {ex.Message}";
    }

    /// <summary>
    /// Classifies by type, never by message text. A file that exists but cannot load, and a binary built for another
    /// runtime, are component failures. A missing file is one only when its name is an assembly identity (name, version,
    /// culture, key) rather than a path, so a missing config file keeps its own message.
    /// </summary>
    private static bool IsComponentLoadFailure(Exception ex, [NotNullWhen(true)] out string? assembly)
    {
        switch (ex)
        {
            case FileLoadException fileLoad:
                assembly = AssemblyNameOf(fileLoad.FileName);
                return true;
            case BadImageFormatException badImage:
                assembly = AssemblyNameOf(badImage.FileName);
                return true;
            case FileNotFoundException notFound when IsAssemblyIdentity(notFound.FileName):
                assembly = AssemblyNameOf(notFound.FileName);
                return true;
            default:
                assembly = null;
                return false;
        }
    }

    private static bool IsAssemblyIdentity(string? fileName)
    {
        return fileName is not null
               && fileName.Contains(", Version=", StringComparison.Ordinal)
               && !fileName.Contains('/', StringComparison.Ordinal)
               && !fileName.Contains('\\', StringComparison.Ordinal);
    }

    private static string AssemblyNameOf(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return "unknown assembly";

        return fileName.Split(',')[0].Trim();
    }

    /// <summary>Ends a cause with one full stop, so a message that already ends with one does not print two.</summary>
    private static string EndSentence(string text)
    {
        return text.EndsWith('.') ? text : text + ".";
    }

    /// <summary>Asks the installed kyberdash to replace a running engine of another version. Starts nothing when none runs.</summary>
    private async Task EnsureEngineAsync(bool windows, CancellationToken cancellationToken)
    {
        string kyberdash = InstalledKyberDash(windows);
        if (!_files.FileExists(kyberdash))
        {
            _log($"kyberdash is not installed in {_host.InstallDirectory}; leaving the KyberDash engine unchanged");
            return;
        }

        _log("checking the KyberDash engine…");
        ProcessResult result;
        try
        {
            result = await _captureProcess(kyberdash, ["engine", "ensure", "--if-running"], cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            throw new SelfUpdateException(
                $"the KyberDash engine step did not finish and was stopped: `{kyberdash} engine ensure --if-running`. " +
                $"{ex.Message} The binaries are already updated; run `kyberdash engine ensure --if-running` to retry.");
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException
                                       or UnauthorizedAccessException)
        {
            throw new SelfUpdateException(
                $"the KyberDash engine step could not start `{kyberdash} engine ensure --if-running`: {ex.Message}. " +
                "The binaries are already updated; run `kyberdash engine ensure --if-running` to retry.");
        }

        if (result.ExitCode == 0)
        {
            _log(FirstLine(result.StandardOutput, "the KyberDash engine is checked"));
            return;
        }

        if (MentionsUnknownCommand(result))
        {
            _log("this KyberDash predates `engine ensure`; the running engine was not restarted");
            return;
        }

        throw new SelfUpdateException(
            $"the KyberDash engine step failed: `{kyberdash} engine ensure --if-running` exited {result.ExitCode}" +
            $"{Reason(result)}. The binaries are already updated; run `kyberdash engine ensure --if-running` to retry.");
    }

    /// <summary>
    ///     Installs or upgrades the OpenCode capture plugin, but only when it is already installed (D13), so an update
    ///     never adds a surface the owner did not choose. Relays the verb's OpenCode guidance lines, which KyberDash words.
    /// </summary>
    private async Task UpdateCapturePluginAsync(bool windows, CancellationToken cancellationToken)
    {
        await UpdateCapturePluginAsync(HarnessRegistry.OpenCodeToken, "OpenCode", windows, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Installs or upgrades the Factory capture plugin beside the OpenCode one: the same verb, the same "only if
    ///     already installed" flag, and no root, because the plugin is installed where the harness already has it.
    /// </summary>
    /// <remarks>
    ///     The Factory plugin is optional, so a refused install is a warning and the update keeps its exit code: the
    ///     owner can rerun the printed command.
    /// </remarks>
    private async Task UpdateFactoryCapturePluginAsync(bool windows, CancellationToken cancellationToken)
    {
        await UpdateCapturePluginAsync(HarnessRegistry.FactoryToken, "Factory", windows, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Runs the capture-plugin verb for one harness. The verb names the harness it installs the plugin for, and
    ///     KyberDash words every line it prints, so the verdict and the guidance are relayed unchanged.
    /// </summary>
    private async Task UpdateCapturePluginAsync(
        string harness,
        string name,
        bool windows,
        CancellationToken cancellationToken)
    {
        string kyberdash = InstalledKyberDash(windows);
        if (!_files.FileExists(kyberdash))
        {
            _log(
                $"kyberdash is not installed in {_host.InstallDirectory}; leaving the {name} capture plugin unchanged");
            return;
        }

        ProcessResult result;
        try
        {
            result = await _captureProcess(
                kyberdash,
                ["kyber", "capture", "plugin", "install", "--harness", harness, "--preserve", "--if-installed"],
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException
                                       or UnauthorizedAccessException or TimeoutException)
        {
            _log($"warning: the {name} capture plugin step could not run KyberDash: {ex.Message}");
            return;
        }

        if (result.ExitCode != 0)
        {
            if (MentionsUnknownCommand(result))
                _log($"this KyberDash predates the capture plugin command; the {name} capture plugin was not updated");
            else
                _log(
                    $"warning: the {name} capture plugin step failed (exit {result.ExitCode}){Reason(result)}. " +
                    "The update is otherwise complete. Retry with " +
                    $"`kyberdash kyber capture plugin install --harness {harness} --preserve --if-installed`.");
            return;
        }

        string verdict = FirstLine(result.StandardOutput, string.Empty);
        _log(verdict.Length == 0 ? $"the {name} capture plugin is checked" : verdict);
        foreach (string guidance in KyberDashGuidance.CapturePluginGuidanceLines(harness, result.StandardOutput, verdict))
            _log(guidance);
    }

    /// <summary>The installed kyberdash, beside kyber-weave. Reconciliation never looks on PATH, so it only touches the binary this update installed.</summary>
    private string InstalledKyberDash(bool windows)
    {
        return Path.Combine(_host.InstallDirectory, BinaryInstaller.InstalledFileName(KyberDashBaseName, windows));
    }

    /// <summary>The version the tray record names, or null when the record cannot be read or names no valid version.</summary>
    private string? ReadRecordedTrayVersion(string record)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(_files.ReadAllText(record));
            if (document.RootElement.TryGetProperty("version", out JsonElement version)
                && version.ValueKind == JsonValueKind.String)
                return ReleaseVersion.Normalize(version.GetString() ?? string.Empty);
            return null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException
                                       or SelfUpdateException)
        {
            return null;
        }
    }

    private static bool MentionsUnknownCommand(ProcessResult result)
    {
        return (result.StandardOutput + "\n" + result.StandardError).Contains("unknown command",
            StringComparison.OrdinalIgnoreCase);
    }

    private static string FirstLine(string text, string fallback)
    {
        foreach (string line in text.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.Length > 0)
                return trimmed;
        }

        return fallback;
    }

    /// <summary>Names the first line of stderr (or stdout) as the reason, when the process printed one.</summary>
    private static string Reason(ProcessResult result)
    {
        string text = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError;
        string first = FirstLine(text, string.Empty);
        return first.Length == 0 ? string.Empty : $": {first}";
    }

    /// <remarks>
    /// Synchronous on purpose: the tray child runs interactively through the system's process seam, which streams its
    /// output and returns its exit code; it has no async or cancellable form.
    /// </remarks>
    private void UpdateTray(bool windows, string version)
    {
        string kyberdash = Path.Combine(
            _host.InstallDirectory,
            BinaryInstaller.InstalledFileName(KyberDashBaseName, windows));

        _log("updating the KyberDash tray…");
        int exitCode;
        try
        {
            exitCode = _runProcess(kyberdash, ["menubar", "--update", "--version", version]);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException
                                       or UnauthorizedAccessException)
        {
            // Same named failure as a non-zero exit: the binaries are committed and nothing is rolled back.
            throw new SelfUpdateException(
                $"the KyberDash tray step could not start `{kyberdash} menubar --update --version {version}`: {ex.Message}.");
        }
        catch (TimeoutException ex)
        {
            throw new SelfUpdateException(
                $"the KyberDash tray step did not finish and was stopped: `{kyberdash} menubar --update --version {version}`. " +
                $"{ex.Message} The binaries are already committed and were not rolled back.");
        }

        if (exitCode != 0)
        {
            // Named, so the user can tell a tray failure from a CLI one. The
            // binaries are already committed, so this does not roll anything
            // back — it reports that one step of the update did not finish.
            throw new SelfUpdateException(
                $"the KyberDash tray step failed: `{kyberdash} menubar --update --version {version}` exited {exitCode}.");
        }

        _log("updated the KyberDash tray");
    }

    /// <summary>
    /// <c>~/.kyberdash</c>, where the CLI writes its own state (R3.5).
    /// </summary>
    /// <remarks>
    /// Read through the injected environment reader rather than
    /// <c>SpecialFolder.UserProfile</c>, so a test asserting the "no tray.json"
    /// skip does not depend on whether the developer running it happens to have
    /// a tray installed.
    /// </remarks>
    private string TrayConfigDirectory() => Path.Combine(ResolveHome(), ".kyberdash");

    /// <summary>
    /// The operator's home: the variable the shell sets, then the platform's answer. Read through the environment
    /// seam so a unit test states the home instead of inheriting the developer's.
    /// </summary>
    private string ResolveHome()
    {
        string? home = _environment.GetVariable("HOME");
        if (string.IsNullOrWhiteSpace(home))
            home = _environment.GetVariable("USERPROFILE");
        if (string.IsNullOrWhiteSpace(home))
            home = _environment.HomeDirectory;
        return home;
    }

    private async Task<(string BaseName, string ExtractedPath, string Destination)> StageBinaryAsync(
        string baseName,
        string rid,
        string tag,
        bool windows,
        string sums,
        string workDirectory,
        CancellationToken cancellationToken)
    {
        string extractDir = await DownloadAndExtractArchiveAsync(
            baseName,
            rid,
            tag,
            windows,
            sums,
            workDirectory,
            cancellationToken).ConfigureAwait(false);
        string extractedName = BinaryInstaller.InstalledFileName(baseName, windows);
        string extractedPath = FindExtractedBinary(extractDir, extractedName);
        string destination = Path.Combine(_host.InstallDirectory, extractedName);
        return (baseName, extractedPath, destination);
    }

    private async Task<List<(string BaseName, string ExtractedPath, string Destination)>> StageKyberDashBinariesAsync(
        string rid,
        string tag,
        bool windows,
        string sums,
        string workDirectory,
        CancellationToken cancellationToken)
    {
        string extractDir = await DownloadAndExtractArchiveAsync(
            KyberDashBaseName,
            rid,
            tag,
            windows,
            sums,
            workDirectory,
            cancellationToken).ConfigureAwait(false);
        string cliName = BinaryInstaller.InstalledFileName(KyberDashBaseName, windows);
        List<(string BaseName, string ExtractedPath, string Destination)> staged =
        [
            (KyberDashBaseName, FindExtractedBinary(extractDir, cliName), Path.Combine(_host.InstallDirectory, cliName))
        ];

        // Split Clean-Architecture KyberDash archives ship sibling api and mcp hosts alongside kyberdash.
        foreach (string siblingBaseName in KyberDashSiblingBaseNames)
        {
            string siblingName = BinaryInstaller.InstalledFileName(siblingBaseName, windows);
            string? siblingPath = TryFindExtractedBinary(_files, _environment, extractDir, siblingName);
            if (siblingPath is not null)
                staged.Add((siblingBaseName, siblingPath, Path.Combine(_host.InstallDirectory, siblingName)));
        }

        return staged;
    }

    private async Task<string> DownloadAndExtractArchiveAsync(
        string baseName,
        string rid,
        string tag,
        bool windows,
        string sums,
        string workDirectory,
        CancellationToken cancellationToken)
    {
        string archiveName = BinaryInstaller.ArchiveName(baseName, rid);
        string archivePath = Path.Combine(workDirectory, archiveName);
        _log($"downloading {archiveName}…");
        using (Stream destination = _files.OpenWriteNew(archivePath))
        {
            await _releases
                .DownloadAssetAsync(tag, archiveName, destination, cancellationToken)
                .ConfigureAwait(false);
        }

        string expected = ChecksumVerifier.ExpectedHex(sums, archiveName);
        byte[] hash;
        using (Stream archive = _files.OpenRead(archivePath))
            hash = await SHA256.HashDataAsync(archive, cancellationToken).ConfigureAwait(false);
        ChecksumVerifier.Verify(expected, hash, archiveName);

        string extractDir = Path.Combine(workDirectory, baseName + "-extract");
        _system.ExtractArchive(archivePath, extractDir, windows);
        return extractDir;
    }

    private async Task CommitBinaryAsync(
        string baseName,
        string tag,
        bool windows,
        string extractedPath,
        string destination,
        CancellationToken cancellationToken)
    {
        await _system.ReplaceBinaryAsync(extractedPath, destination, windows, _host.IsMacOs, cancellationToken)
            .ConfigureAwait(false);
        _log($"installed {baseName} {ReleaseVersion.Normalize(tag)} → {destination}");
    }

    /// <summary>Decides whether this update should replace an installed KyberDash.</summary>
    /// <remarks>
    /// Update replaces what is installed; it does not add a binary the user left out.
    /// <c>install.sh --no-kyberdash</c> is an explicit opt-out, and a machine that installed
    /// before KyberDash existed never chose to run it either — so an absent binary is reported
    /// rather than silently created. Both skips are logged, because a silent one reads as the
    /// update having covered KyberDash when it did not.
    /// </remarks>
    private bool ShouldUpdateKyberDash(SelfUpdateOptions options, string version, bool windows)
    {
        if (options.NoKyberDash)
            return false;

        if (ReleaseVersion.Compare(version, KyberDashMinVersion) < 0)
        {
            _log(
                $"release {version} predates KyberDash (first published in {KyberDashMinVersion}); leaving kyberdash unchanged");
            return false;
        }

        string installed = Path.Combine(
            _host.InstallDirectory,
            BinaryInstaller.InstalledFileName(KyberDashBaseName, windows));
        if (!_files.FileExists(installed))
        {
            _log($"kyberdash is not installed in {_host.InstallDirectory}; add it with scripts/install.sh");
            return false;
        }

        return true;
    }

    /// <summary>Decides whether this release ships the Arbiter binary this update should install.</summary>
    /// <remarks>
    /// The update installs the released Arbiter asset even when it was never previously present,
    /// so the follow-up refresh can rebind any already-deployed global hooks to the current binary.
    /// </remarks>
    private bool ShouldUpdateArbiter(SelfUpdateOptions options, string version, bool windows, string sums)
    {
        if (options.NoArbiter)
            return false;

        if (ReleaseVersion.Compare(version, ArbiterMinVersion) < 0)
        {
            _log($"release {version} predates the arbiter (first published in {ArbiterMinVersion}); leaving kyber-weave-arbiter unchanged");
            return false;
        }

        string archiveName = BinaryInstaller.ArchiveName(ArbiterBaseName, _host.Rid);
        return sums.Contains(archiveName, StringComparison.Ordinal);
    }

    private bool IsRunningImage(string destination)
    {
        if (string.IsNullOrWhiteSpace(_host.ProcessPath))
            return false;

        return string.Equals(
            _paths.GetFullPath(destination, _environment.CurrentDirectory),
            _paths.GetFullPath(_host.ProcessPath, _environment.CurrentDirectory),
            _host.IsWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private void EnsureReleaseInstallChannel()
    {
        if (string.IsNullOrWhiteSpace(_host.ProcessPath))
            throw new SelfUpdateException("could not determine the running executable path.");

        string fileName = Path.GetFileName(_host.ProcessPath);
        if (fileName.Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            throw new SelfUpdateException(
                "this looks like `dotnet run`, not a published Release binary. Install with scripts/install.sh, then run kyber-weave update.");
        }

        if (IsDotnetToolInstall(_host.ProcessPath))
        {
            throw new SelfUpdateException(
                "this looks like a `dotnet tool` install. Update that channel with `dotnet tool update`, or install the Release binary with scripts/install.sh.");
        }

        string directory = _host.InstallDirectory;
        if (!_files.DirectoryExists(directory) || !_canWriteDirectory(directory))
        {
            throw new SelfUpdateException(
                $"no write permission for {directory}. Re-run from a writable Release install, or reinstall with scripts/install.sh --install-dir <dir>.");
        }
    }

    internal static bool IsDotnetToolInstall(string processPath)
    {
        string normalized = processPath.Replace('\\', '/');
        return normalized.Contains("/.dotnet/tools/", StringComparison.OrdinalIgnoreCase)
               || normalized.EndsWith("/.dotnet/tools", StringComparison.OrdinalIgnoreCase);
    }

    private string FindExtractedBinary(string extractDir, string fileName) =>
        TryFindExtractedBinary(_files, _environment, extractDir, fileName)
        ?? throw new SelfUpdateException($"archive did not contain {fileName}");

    /// <summary>
    ///     Finds <paramref name="fileName" /> in the extracted archive without following links: a directory link
    ///     in a tarball could otherwise lead the search to a binary outside <paramref name="extractDir" />.
    /// </summary>
    internal static string? TryFindExtractedBinary(
        IFileSystem files,
        IProcessEnvironment environment,
        string extractDir,
        string fileName)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(environment);
        string direct = Path.Combine(extractDir, fileName);
        if (files.FileExists(direct) && files.GetLinkTarget(direct) is null)
            return direct;

        StringComparison comparison = environment.IsFileSystemCaseInsensitive
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        List<string> matches = [];
        Stack<string> pending = new();
        pending.Push(extractDir);
        while (pending.Count > 0)
        {
            foreach (FileSystemEntry entry in files.EnumerateEntries(pending.Pop()))
            {
                if (entry.IsLink)
                    continue;

                if (entry.IsDirectory)
                    pending.Push(entry.Path);
                else if (string.Equals(Path.GetFileName(entry.Path), fileName, comparison))
                    matches.Add(entry.Path);
            }
        }

        return matches.Count == 1 ? matches[0] : null;
    }
}
