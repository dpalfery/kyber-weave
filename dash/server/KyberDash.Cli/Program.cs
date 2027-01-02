using System.Globalization;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.Json;
using KyberDash.Application;
using KyberDash.Contracts.Services;
using KyberDash.Core;
using KyberDash.Core.Exceptions;
using KyberDash.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace KyberDash.Cli;

/// <summary>
/// Entry point for <c>kyberdash</c>: a thin router that parses arguments and delegates every
/// command to a <c>KyberDash.Contracts.Services</c> interface.
/// </summary>
/// <remarks>
/// This assembly deliberately holds no engine behaviour. It resolves services from the container
/// (or an injected provider, in tests), prints what they return, and starts the sibling executables
/// for the modes that are separate processes.
/// </remarks>
public static partial class Program
{

    private static readonly JsonSerializerOptions IndentedJsonOptions = new() { WriteIndented = true };

    /// <summary>Runs the <c>kyberdash</c> command line.</summary>
    /// <param name="args">The process command line.</param>
    /// <returns>The process exit code the router decides on.</returns>
    public static async Task<int> Main(string[] args)
    {
        using CancellationTokenSource shutdown = new();
        ConsoleCancelEventHandler onCancel = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            shutdown.Cancel();
        };
        Console.CancelKeyPress += onCancel;
        using PosixSignalRegistration sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true;
            shutdown.Cancel();
        });

        try
        {
            return await RunAsync(args, Console.Out, Console.Error, shutdown.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
        {
            return 0;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }

    /// <summary>
    /// Runs one invocation against explicit streams, resolving services from the application container.
    /// </summary>
    /// <param name="args">The process command line.</param>
    /// <param name="output">Where command output is written.</param>
    /// <param name="error">Where diagnostics are written.</param>
    /// <param name="cancellationToken">Stops long-running commands.</param>
    /// <returns>The process exit code.</returns>
    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        DashOptions options;
        try
        {
            options = ResolveOptions(args);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException or SecurityException)
        {
            // --db and --state-dir come from the operator; a path the platform cannot resolve is a usage error.
            // Only the path resolution is inside this handler, so a failure while building the container is not misreported.
            await TryWriteErrorAsync(error, $"kyberdash: --db or --state-dir is not a usable path ({exception.Message})").ConfigureAwait(false);
            return 2;
        }

        await using ServiceProvider owned = BuildProvider(options);
        return await RunAsync(args, output, error, owned, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs one invocation against explicit streams and an explicit service provider.
    /// </summary>
    /// <param name="args">The process command line.</param>
    /// <param name="output">Where command output is written.</param>
    /// <param name="error">Where diagnostics are written.</param>
    /// <param name="provider">The container command services resolve from.</param>
    /// <param name="processMode">How to run the separate <c>web</c>, <c>mcp</c>, and <c>otel</c> processes; defaults to starting siblings.</param>
    /// <param name="cancellationToken">Stops long-running commands.</param>
    /// <returns>The process exit code.</returns>
    public static async Task<int> RunAsync(
        string[] args,
        TextWriter output,
        TextWriter error,
        IServiceProvider provider,
        IProcessMode? processMode,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(provider);

        if (args.Length == 0)
            return await ReportAsync(provider, output, []).ConfigureAwait(false);

        string first = args[0];
        if (first is "--version" or "-v" or "-V")
        {
            string version;
            try
            {
                version = ResolveVersion();
            }
            catch (InvalidOperationException exception)
            {
                await TryWriteErrorAsync(error, $"kyberdash --version: {exception.Message}").ConfigureAwait(false);
                return 1;
            }

            try
            {
                await output.WriteLineAsync(version).ConfigureAwait(false);
            }
            // slopwatch-ignore: SW003 closed pipe such as head closing output is reader choice, not version lookup failure
            catch (IOException)
            {
                // A closed pipe (for example `| head`) is the reader's choice, not a failure of the version lookup.
            }

            return 0;
        }

        if (first is "--help" or "-h")
        {
            await WriteHelpAsync(output).ConfigureAwait(false);
            return 0;
        }

        string[] rest = args[1..];
        return first switch
        {
            "report" => await ReportAsync(provider, output, rest).ConfigureAwait(false),
            "doctor" => await DoctorAsync(provider, output, rest).ConfigureAwait(false),
            "menubar" => await RunMenubarAsync(provider, output, error, rest, cancellationToken).ConfigureAwait(false),
            "engine" => await RunEngineAsync(provider, output, error, rest, cancellationToken).ConfigureAwait(false),
            "e2e-seed" => RunE2eSeed(provider, output, error, rest),
            "web" => await SpawnAsync(output, error, processMode ?? new SiblingProcessMode(), "web", rest, cancellationToken).ConfigureAwait(false),
            "mcp" => await SpawnAsync(output, error, processMode ?? new SiblingProcessMode(), "mcp", rest, cancellationToken).ConfigureAwait(false),
            "otel" => await SpawnAsync(output, error, processMode ?? new SiblingProcessMode(), "otel", rest, cancellationToken).ConfigureAwait(false),
            "kyber" => await RunKyberGroupAsync(provider, output, error, rest, processMode, cancellationToken).ConfigureAwait(false),
            _ => await FailUnknownCommandAsync(error, first).ConfigureAwait(false),
        };
    }

    /// <summary>Builds the container every command resolves its services from.</summary>
    /// <param name="args">The process command line, read for <c>--db</c> and <c>--state-dir</c>.</param>
    /// <returns>The service provider; the caller disposes it.</returns>
    public static ServiceProvider BuildProvider(string[]? args = null)
    {
        return BuildProvider(ResolveOptions(args));
    }

    private static ServiceProvider BuildProvider(DashOptions options)
    {
        ServiceCollection services = new();
        services.AddDashApplication(options);
        return services.BuildServiceProvider();
    }

    /// <summary>Resolves <c>--db</c> and <c>--state-dir</c> to full paths; throws the platform's path exceptions.</summary>
    private static DashOptions ResolveOptions(string[]? args)
    {
        DashOptions options = new();

        foreach (string[] pair in ReadGlobalOptions(args))
        {
            if (string.Equals(pair[0], "--db", StringComparison.Ordinal))
                options.DatabasePath = Path.GetFullPath(pair[1]);
            else
                options.StateDirectory = Path.GetFullPath(pair[1]);
        }

        return options;
    }

    /// <summary>Writes a diagnostic; a broken error stream must not change the exit code the caller returns.</summary>
    private static async Task TryWriteErrorAsync(TextWriter error, string message)
    {
        try
        {
            await error.WriteLineAsync(message).ConfigureAwait(false);
        }
        // slopwatch-ignore: SW003 a broken error stream is swallowed because the caller has already decided its exit code (2, 1 or 2) and returns it after awaiting this call; only IOException from WriteLineAsync is seen here
        catch (IOException)
        {
            // The diagnostic has nowhere to go; the caller still returns its predetermined exit code.
        }
    }

    /// <summary>Resolves the reported version from the assembly's informational version.</summary>
    public static string ResolveVersion()
    {
        return DashVersion.Current;
    }

    private static IEnumerable<string[]> ReadGlobalOptions(string[]? args)
    {
        if (args is null)
            yield break;

        for (int index = 0; index < args.Length; index++)
        {
            string arg = args[index];
            if (arg is ("--db" or "--state-dir") && index + 1 < args.Length)
            {
                yield return [arg, args[++index]];
            }
        }
    }

    private static async Task WriteHelpAsync(TextWriter output)
    {
        await output.WriteLineAsync(
            "kyberdash - KyberDash context health collector, dashboard server, and analytics MCP CLI\n\n"
            + "Commands:\n"
            + "  report                   Show context health report (default)\n"
            + "  doctor                   Inspect canonical store health (--json for machine output)\n"
            + "  web                      Start the local dashboard and engine (spawns kyberdash-api)\n"
            + "  mcp                      Serve read-only analytics over MCP stdio (spawns kyberdash-mcp)\n"
            + "  otel                     Start the standalone OTLP/HTTP receiver\n"
            + "  menubar                  Install, update, quit, launch, or count the desktop tray app (--quit, --launch, --running)\n"
            + "  engine ensure|stop|verify  Replace, stop, or check the running engine\n"
            + "  e2e-seed                 Seed an isolated store for Playwright E2E worlds\n"
            + "  kyber <subcommand>       Store, capture, and statusline utilities\n\n"
            + "Options:\n"
            + "  --version, -v            Print the version\n"
            + "  --help, -h               Print this help").ConfigureAwait(false);
    }

    private static async Task<int> FailUnknownCommandAsync(TextWriter error, string command)
    {
        await error.WriteLineAsync($"kyberdash: unknown command '{command}'. Run `kyberdash --help` for usage.").ConfigureAwait(false);
        return 1;
    }

    private static async Task<int> ReportAsync(IServiceProvider provider, TextWriter output, string[] args)
    {
        string format = "text";
        string? harness = null;
        string? session = null;
        string? run = null;
        int limit = 5;

        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--format" when index + 1 < args.Length:
                    format = args[++index];
                    break;
                case "--harness" when index + 1 < args.Length:
                    harness = args[++index];
                    break;
                case "--session" when index + 1 < args.Length:
                    session = args[++index];
                    break;
                case "--run" when index + 1 < args.Length:
                    run = args[++index];
                    break;
                case "--limit" when index + 1 < args.Length:
                    if (int.TryParse(args[++index], NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) && parsed > 0)
                        limit = parsed;
                    break;
            }
        }

        IReportService reports = provider.GetRequiredService<IReportService>();
        (int exitCode, string rendered) = reports.GenerateReport(format, harness, session, run, limit);
        await output.WriteLineAsync(rendered).ConfigureAwait(false);
        return exitCode;
    }

    private static async Task<int> DoctorAsync(IServiceProvider provider, TextWriter output, string[] args)
    {
        bool asJson = args.Contains("--json", StringComparer.Ordinal);
        IDoctorService doctor = provider.GetRequiredService<IDoctorService>();
        DoctorDiagnosticsReport report = doctor.RunDiagnostics();

        if (asJson)
        {
            await output.WriteLineAsync(JsonSerializer.Serialize(
                new
                {
                    databasePath = report.DatabasePath,
                    records = report.Records,
                    sessions = report.Sessions,
                    observedHarnesses = report.ObservedHarnesses,
                    circuitBreakerState = report.CircuitBreakerState,
                    lastRebuild = report.LastRebuild is { } rebuild
                        ? new
                        {
                            databasePath = rebuild.DatabasePath,
                            oldSchemaVersion = rebuild.OldSchemaVersion,
                            newSchemaVersion = rebuild.NewSchemaVersion,
                            settingsResetToDefaults = rebuild.SettingsResetToDefaults,
                            unrecoverableHistoryClasses = rebuild.UnrecoverableHistoryClasses,
                            reingestTriggered = rebuild.ReingestTriggered,
                        }
                        : null,
                },
                IndentedJsonOptions)).ConfigureAwait(false);
            return 0;
        }

        string harnesses = report.ObservedHarnesses.Count == 0 ? "none" : string.Join(", ", report.ObservedHarnesses);
        await output.WriteLineAsync($"KyberDash Doctor ({report.DatabasePath})").ConfigureAwait(false);
        await output.WriteLineAsync(string.Create(
            CultureInfo.InvariantCulture,
            $"Records: {report.Records}  Sessions: {report.Sessions}  Harnesses: {harnesses}  Circuit breaker: {report.CircuitBreakerState}")).ConfigureAwait(false);
        if (report.LastRebuild is { } lastRebuild)
        {
            string unrecoverable = string.Join(", ", lastRebuild.UnrecoverableHistoryClasses);
            string reingest = lastRebuild.ReingestTriggered ? "triggered" : "pending the next job-host start";
            await output.WriteLineAsync(string.Create(
                CultureInfo.InvariantCulture,
                $"Last rebuild: schema {lastRebuild.OldSchemaVersion} -> {lastRebuild.NewSchemaVersion} at '{lastRebuild.DatabasePath}'; settings reset to defaults; unrecoverable history: {unrecoverable}; re-ingest {reingest}")).ConfigureAwait(false);
        }

        return 0;
    }

    /// <summary>Usage line for <c>kyberdash menubar</c>; the tray verbs the update orchestrates are part of it.</summary>
    private const string MenubarUsage =
        "Usage: kyberdash menubar [--force] [--update] [--version <v>] | --quit | --launch | --running";

    private static async Task<int> RunMenubarAsync(
        IServiceProvider provider,
        TextWriter output,
        TextWriter error,
        string[] args,
        CancellationToken cancellationToken)
    {
        bool force = args.Contains("--force", StringComparer.Ordinal);
        bool update = args.Contains("--update", StringComparer.Ordinal);
        bool quit = args.Contains("--quit", StringComparer.Ordinal);
        bool launch = args.Contains("--launch", StringComparer.Ordinal);
        bool running = args.Contains("--running", StringComparer.Ordinal);
        string? requestedVersion = null;
        bool unknown = false;
        for (int index = 0; index < args.Length; index++)
        {
            string arg = args[index];
            if (arg == "--version" && index + 1 < args.Length)
            {
                requestedVersion = args[++index];
            }
            else if (arg is "--db" or "--state-dir" && index + 1 < args.Length)
            {
                // Global options are read by the container builder; they are skipped here with their value.
                index++;
            }
            else if (arg is not ("--force" or "--update" or "--quit" or "--launch" or "--running"))
            {
                unknown = true;
            }
        }

        int verbs = (quit ? 1 : 0) + (launch ? 1 : 0) + (running ? 1 : 0);
        bool mixed = verbs > 1 || (verbs == 1 && (force || update || requestedVersion is not null));
        if (unknown || mixed)
        {
            await error.WriteLineAsync(MenubarUsage).ConfigureAwait(false);
            return 2;
        }

        IMenubarService menubar = provider.GetRequiredService<IMenubarService>();
        MenubarInstallOutcome outcome = quit
            ? await menubar.QuitAsync(cancellationToken).ConfigureAwait(false)
            : launch
                ? await menubar.LaunchAsync(cancellationToken).ConfigureAwait(false)
                : running
                    ? await menubar.CountRunningAsync(cancellationToken).ConfigureAwait(false)
                    : await menubar
                        .InstallOrUpdateAsync(force, update, requestedVersion, ResolveVersion(), cancellationToken)
                        .ConfigureAwait(false);

        TextWriter destination = outcome.ExitCode == 0 ? output : error;
        await destination.WriteLineAsync(outcome.Message).ConfigureAwait(false);
        return outcome.ExitCode;
    }

    /// <summary>Usage line for <c>kyberdash engine</c>. Its wording is part of the contract: T3 reads it.</summary>
    private const string EngineUsage =
        "Usage: kyberdash engine ensure --if-running / stop / verify --version <v> [--wait <seconds>] [--state-dir <dir>]";

    /// <summary>
    /// Longest <c>--wait</c> accepted. An unbounded wait would clamp to <see cref="int.MaxValue"/> probes and
    /// hold the caller for years; the updater asks for 60 seconds, so ten minutes is generous.
    /// </summary>
    private const int MaxEngineWaitSeconds = 600;

    private sealed record EngineOptions(string? StateDir, string? Version, int WaitSeconds);

    private static async Task<int> RunEngineAsync(
        IServiceProvider provider,
        TextWriter output,
        TextWriter error,
        string[] args,
        CancellationToken cancellationToken)
    {
        string verb = args.Length > 0 ? args[0] : string.Empty;
        if (verb is not ("ensure" or "stop" or "verify"))
        {
            await error.WriteLineAsync(EngineUsage).ConfigureAwait(false);
            return 2;
        }

        IEngineLifecycleService lifecycle = provider.GetRequiredService<IEngineLifecycleService>();
        if (verb == "ensure")
        {
            return await RunEngineEnsureAsync(lifecycle, output, error, args, cancellationToken).ConfigureAwait(false);
        }

        if (!TryReadEngineOptions(verb, args, out EngineOptions options, out string problem))
        {
            await error.WriteLineAsync(problem).ConfigureAwait(false);
            return 2;
        }

        if (verb == "stop")
        {
            EngineEnsureReport stop = await lifecycle
                .StopRunningEngineAsync(options.StateDir, cancellationToken)
                .ConfigureAwait(false);
            return await WriteEngineReportAsync(stop, output, error, stop.Succeeded ? 0 : 1).ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(options.Version))
        {
            await error.WriteLineAsync("kyberdash engine verify: --version <v> is required.").ConfigureAwait(false);
            return 2;
        }

        // Probes are PollInterval apart, so the wait in seconds becomes whole probes; at least one probe always runs.
        double probes = Math.Ceiling(options.WaitSeconds / EngineLifecycleService.PollInterval.TotalSeconds);
        int attempts = (int)Math.Clamp(probes, 1, int.MaxValue);
        EngineEnsureReport verify = await lifecycle
            .VerifyRunningEngineVersionAsync(options.Version, attempts, options.StateDir, cancellationToken)
            .ConfigureAwait(false);
        int exitCode = verify.Outcome switch
        {
            EngineVerifyOutcome.Running => 0,
            EngineVerifyOutcome.OtherVersion => 3,
            EngineVerifyOutcome.Unresponsive => 4,
            _ => 1,
        };
        return await WriteEngineReportAsync(verify, output, error, exitCode).ConfigureAwait(false);
    }

    private static async Task<int> RunEngineEnsureAsync(
        IEngineLifecycleService lifecycle,
        TextWriter output,
        TextWriter error,
        string[] args,
        CancellationToken cancellationToken)
    {
        if (!args.Contains("--if-running", StringComparer.Ordinal))
        {
            await error.WriteLineAsync(
                "kyberdash engine ensure: only `--if-running` is supported (it never starts an engine on its own).").ConfigureAwait(false);
            return 2;
        }

        string? stateDir = null;
        for (int index = 1; index < args.Length; index++)
        {
            if (args[index] == "--state-dir" && index + 1 < args.Length)
            {
                if (!TryFullPath(args[++index], out stateDir, out string stateDirProblem))
                {
                    await TryWriteErrorAsync(error, $"kyberdash engine ensure: {stateDirProblem}").ConfigureAwait(false);
                    return 2;
                }
            }
        }

        EngineEnsureReport report = await lifecycle
            .EnsureRunningEngineMatchesVersionAsync(
                ResolveVersion(),
                stateDir,
                SiblingProcessMode.SiblingExecutable("kyberdash-api"),
                cancellationToken)
            .ConfigureAwait(false);

        return await WriteEngineReportAsync(report, output, error, report.Succeeded ? 0 : 1).ConfigureAwait(false);
    }

    /// <summary>Reads the options of <c>engine stop</c> and <c>engine verify</c>; any other token is a usage error.</summary>
    private static bool TryReadEngineOptions(string verb, string[] args, out EngineOptions options, out string problem)
    {
        string? stateDir = null;
        string? version = null;
        int waitSeconds = 20;
        for (int index = 1; index < args.Length; index++)
        {
            bool hasValue = index + 1 < args.Length;
            if (args[index] == "--state-dir" && hasValue)
            {
                if (!TryFullPath(args[++index], out stateDir, out string pathProblem))
                {
                    options = new EngineOptions(null, null, 0);
                    problem = $"kyberdash engine {verb}: {pathProblem}";
                    return false;
                }
            }
            else if (args[index] == "--version" && hasValue)
            {
                version = args[++index];
            }
            else if (args[index] == "--wait" && hasValue
                && int.TryParse(args[index + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int seconds)
                && seconds is >= 0 and <= MaxEngineWaitSeconds)
            {
                waitSeconds = seconds;
                index++;
            }
            else
            {
                options = new EngineOptions(null, null, 0);
                problem = $"kyberdash engine {verb}: unknown, incomplete or out-of-range option '{args[index]}' (--wait accepts 0 to {MaxEngineWaitSeconds}).{Environment.NewLine}{EngineUsage}";
                return false;
            }
        }

        options = new EngineOptions(stateDir, version, waitSeconds);
        problem = string.Empty;
        return true;
    }

    /// <summary>Resolves an operator-supplied <c>--state-dir</c>; a path the platform cannot resolve is a usage error, not a crash.</summary>
    private static bool TryFullPath(string raw, out string? fullPath, out string problem)
    {
        try
        {
            fullPath = Path.GetFullPath(raw);
            problem = string.Empty;
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException or SecurityException)
        {
            fullPath = null;
            problem = $"--state-dir is not a usable path ({exception.Message})";
            return false;
        }
    }

    private static async Task<int> WriteEngineReportAsync(
        EngineEnsureReport report,
        TextWriter output,
        TextWriter error,
        int exitCode)
    {
        TextWriter destination = report.Succeeded ? output : error;
        await destination.WriteLineAsync(report.Message).ConfigureAwait(false);
        return exitCode;
    }

    private static int RunE2eSeed(IServiceProvider provider, TextWriter output, TextWriter error, string[] args)
    {
        string? world = null;
        string? databasePath = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--world" && index + 1 < args.Length)
                world = args[++index];
            else if (args[index] == "--db" && index + 1 < args.Length)
                databasePath = args[++index];
        }

        if (string.IsNullOrWhiteSpace(world) || string.IsNullOrWhiteSpace(databasePath))
        {
            error.WriteLine("Usage: kyberdash e2e-seed --world <harness-collection|factory-replay> --db <path>");
            return 2;
        }

        IE2eSeederService seeder = provider.GetRequiredService<IE2eSeederService>();
        int exitCode = seeder.SeedWorld(world, Path.GetFullPath(databasePath), ResolveRepositoryRoot());
        if (exitCode != 0)
            error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"kyberdash e2e-seed: world '{world}' failed with exit code {exitCode}."));

        return exitCode;
    }

    private static async Task<int> RunKyberGroupAsync(
        IServiceProvider provider,
        TextWriter output,
        TextWriter error,
        string[] args,
        IProcessMode? processMode,
        CancellationToken cancellationToken)
    {
        if (args.Length == 0)
        {
            await error.WriteLineAsync(
                "Usage: kyberdash kyber <otel|refresh|import-history|build|clean|settings|capture|antigravity-statusline|vacuum>").ConfigureAwait(false);
            return 2;
        }

        string subcommand = args[0];
        string[] rest = args[1..];
        switch (subcommand)
        {
            case "otel":
                return await SpawnAsync(output, error, processMode ?? new SiblingProcessMode(), "otel", rest, cancellationToken).ConfigureAwait(false);
            case "refresh":
            case "build":
                return await ProjectAsync(provider, output, rest).ConfigureAwait(false);
            case "import-history":
                return await ImportHistoryAsync(provider, output, error, rest).ConfigureAwait(false);
            case "clean":
                return await CleanAsync(provider, output, error, rest).ConfigureAwait(false);
            case "settings":
                return await SettingsAsync(provider, output, rest).ConfigureAwait(false);
            case "capture":
                return await CaptureAsync(provider, output, error, rest, cancellationToken).ConfigureAwait(false);
            case "antigravity-statusline":
                return await AntigravityStatusLineAsync(provider, cancellationToken).ConfigureAwait(false);
            case "vacuum":
                return await VacuumAsync(provider, output, rest).ConfigureAwait(false);
            default:
                return await FailUnknownCommandAsync(error, $"kyber {subcommand}").ConfigureAwait(false);
        }
    }

    private static async Task<int> ProjectAsync(IServiceProvider provider, TextWriter output, string[] args)
    {
        _ = args;
        ICanonProjectionService projection = provider.GetRequiredService<ICanonProjectionService>();
        (ProjectionPassReport pass, IReadOnlyList<HarnessRollupRow> rollups) = projection.ProjectAll();
        await output.WriteLineAsync(string.Create(
            CultureInfo.InvariantCulture,
            $"Projected: built={pass.Built}, pruned={pass.Pruned}, findings={pass.Findings}, rollups={rollups.Count}")).ConfigureAwait(false);
        if (pass.FailedKeys is { Count: > 0 } failed)
        {
            await output.WriteLineAsync(string.Create(
                CultureInfo.InvariantCulture,
                $"{failed.Count} session(s) could not be updated. See Problems in the dashboard.")).ConfigureAwait(false);
        }

        return 0;
    }

    private static async Task<int> ImportHistoryAsync(IServiceProvider provider, TextWriter output, TextWriter error, string[] args)
    {
        const string Command = "kyberdash kyber import-history";
        int weeks = JobSchedulerService.DefaultImportWeeks;
        List<string> harnesses = [];
        for (int index = 0; index < args.Length; index += 2)
        {
            string? value = index + 1 < args.Length ? args[index + 1] : null;
            switch (args[index])
            {
                case "--weeks" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out weeks):
                case "--db" or "--state-dir" when IsOptionValue(value):
                    break;
                case "--harness" when value is not null:
                    harnesses.Add(value);
                    break;
                default:
                    await error.WriteLineAsync(
                        $"{Command}: cannot read '{args[index]}'. Usage: {Command} [--weeks <1-{JobSchedulerService.MaxImportWeeks}>] [--harness <id>]... [--db <path>] [--state-dir <path>]").ConfigureAwait(false);
                    return 2;
            }
        }

        JobOutcome outcome;
        try
        {
            outcome = provider.GetRequiredService<IJobSchedulerService>().TriggerImportHistory(weeks, harnesses.Count > 0 ? harnesses : null);
        }
        catch (DashValidationException exception)
        {
            await error.WriteLineAsync($"{Command}: {exception.Message}").ConfigureAwait(false);
            return 2;
        }

        switch (outcome.Outcome)
        {
            case "succeeded":
                await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"Imported local history for the last {weeks} week(s). Any session that was refused is listed under Problems in the dashboard.")).ConfigureAwait(false);
                return 0;
            case "partial":
                await error.WriteLineAsync(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{Command}: imported the last {weeks} week(s), but {outcome.FailedUnits} source(s) could not be read. See Problems in the dashboard.")).ConfigureAwait(false);
                return 1;
            case "busy" or "hosted-elsewhere":
                await error.WriteLineAsync(
                    $"{Command}: the running KyberDash engine owns imports, so nothing was imported. Use 'Import folder history' in the dashboard or the tray instead.").ConfigureAwait(false);
                return 3;
            default:
                await error.WriteLineAsync($"{Command}: import failed: {outcome.Reason ?? outcome.Outcome}").ConfigureAwait(false);
                return 1;
        }
    }

    private static async Task<int> CleanAsync(IServiceProvider provider, TextWriter output, TextWriter error, string[] args)
    {
        const string Command = "kyberdash kyber clean";
        string usage = $"Usage: {Command} (--all | --harness <id>...) [--reingest-weeks <1-{CleanService.MaxCleanReingestWeeks}> | --no-reingest] --yes [--db <path>] [--state-dir <path>]";
        if (!TryReadCleanOptions(args, out CleanScope scope, out bool confirmed, out string? unreadable))
        {
            await error.WriteLineAsync($"{Command}: cannot read '{unreadable}'. {usage}").ConfigureAwait(false);
            return 2;
        }

        if (!confirmed)
        {
            await error.WriteLineAsync($"{Command}: pass --yes to confirm irreversible wipe.").ConfigureAwait(false);
            return 2;
        }

        try
        {
            _ = CleanService.ValidateScope(scope);
        }
        catch (ArgumentException)
        {
            string problem = scope.All
                ? "pass --all or --harness, not both"
                : $"name what to clean: --all, or only harnesses KyberDash knows (given: {string.Join(", ", scope.Harnesses ?? ["none"])})";
            await error.WriteLineAsync($"{Command}: {problem}. {usage}").ConfigureAwait(false);
            return 2;
        }

        CleanReport? report = null;
        bool started = false;
        JobOutcome outcome;
        try
        {
            // Asking for the service opens the store, which can fail too.
            ICleanService clean = provider.GetRequiredService<ICleanService>();
            outcome = provider.GetRequiredService<IJobSchedulerService>().RunAlone(() =>
            {
                started = true;
                report = clean.CleanDatabase(scope);
            });
        }
        catch (Exception exception) when (exception is DashException or InvalidOperationException or IOException or InvalidDataException or JsonException or UnauthorizedAccessException or ArgumentException)
        {
            await error.WriteLineAsync($"{Command}: {(started ? "the clean failed, and may have wiped some of the data" : "nothing was cleaned")}: {exception.Message}").ConfigureAwait(false);
            return 1;
        }

        if (report is null)
        {
            await error.WriteLineAsync(
                $"{Command}: the running KyberDash engine owns this data, so nothing was cleaned ({outcome.Outcome}). Use 'Clean database' in the dashboard or the tray, or quit the tray and run 'kyberdash engine stop' first.").ConfigureAwait(false);
            return 3;
        }

        await output.WriteLineAsync(JsonSerializer.Serialize(report)).ConfigureAwait(false);
        if (report.FailedUnits > 0)
        {
            await error.WriteLineAsync(string.Create(
                CultureInfo.InvariantCulture,
                $"{Command}: the data was wiped, but {report.FailedUnits} source(s) could not be read, so their history did not come back. See Problems in the dashboard.")).ConfigureAwait(false);
            return 1;
        }

        return 0;
    }

    /// <summary>Whether an option was given a value, and not just followed by the next option.</summary>
    private static bool IsOptionValue(string? value) =>
        value is not null && !value.StartsWith("--", StringComparison.Ordinal);

    /// <summary>Reads the options of <c>kyber clean</c>; one it cannot read refuses the command, since a wipe cannot be undone.</summary>
    /// <param name="args">Arguments after the command.</param>
    /// <param name="scope">What to clean, and how many weeks to import again.</param>
    /// <param name="confirmed">Whether <c>--yes</c> was given.</param>
    /// <param name="unreadable">The argument that could not be read, or <see langword="null"/>.</param>
    /// <returns>Whether every argument was read.</returns>
    private static bool TryReadCleanOptions(string[] args, out CleanScope scope, out bool confirmed, out string? unreadable)
    {
        bool all = false;
        bool noReingest = false;
        int? weeks = null;
        List<string> harnesses = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        confirmed = false;
        unreadable = null;
        for (int index = 0; index < args.Length && unreadable is null; index++)
        {
            string option = args[index];
            string? value = index + 1 < args.Length ? args[index + 1] : null;
            if (option != "--harness" && !seen.Add(option))
            {
                // Two values for one option: neither is surely the one that was meant.
                unreadable = option;
                break;
            }

            switch (option)
            {
                case "--all":
                    all = true;
                    break;
                case "--yes":
                    confirmed = true;
                    break;
                case "--no-reingest" when weeks is null:
                    noReingest = true;
                    break;
                case "--reingest-weeks" when !noReingest
                    && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed)
                    && parsed is >= 1 and <= CleanService.MaxCleanReingestWeeks:
                    weeks = parsed;
                    index++;
                    break;
                case "--harness" when value is not null:
                    harnesses.Add(value);
                    index++;
                    break;
                case "--db" or "--state-dir" when IsOptionValue(value):
                    index++;
                    break;
                default:
                    unreadable = option;
                    break;
            }
        }

        scope = new CleanScope(All: all, Harnesses: harnesses.Count > 0 ? harnesses : null, ReingestWeeks: weeks);
        return unreadable is null;
    }

    private static async Task<int> SettingsAsync(IServiceProvider provider, TextWriter output, string[] args)
    {
        bool asJson = args.Contains("--json", StringComparer.Ordinal);
        ISettingsService settings = provider.GetRequiredService<ISettingsService>();
        SettingsView view = settings.GetSettings();

        if (asJson)
        {
            await output.WriteLineAsync(JsonSerializer.Serialize(view)).ConfigureAwait(false);
            return 0;
        }

        await output.WriteLineAsync(string.Create(
            CultureInfo.InvariantCulture,
            $"dashboardPort={view.DashboardPort} receiverHosted={view.ReceiverHosted} refreshCadenceMinutes={view.RefreshCadenceMinutes} jobsPaused={view.JobsPaused} folderImportScheduled={view.FolderImportScheduled} textDeletionEnabled={view.TextDeletionEnabled} textRetentionDays={view.TextRetentionDays}")).ConfigureAwait(false);
        return 0;
    }

    private static async Task<int> CaptureAsync(
        IServiceProvider provider,
        TextWriter output,
        TextWriter error,
        string[] args,
        CancellationToken cancellationToken)
    {
        ICaptureService capture = provider.GetRequiredService<ICaptureService>();

        if (args.Length >= 2 && args[0] == "plugin" && args[1] == "install")
        {
            string? harness = null;
            bool ifInstalled = false;
            bool preserve = false;
            string? configDir = null;
            string? stateDir = null;
            for (int index = 2; index < args.Length; index++)
            {
                switch (args[index])
                {
                    case "--harness" when index + 1 < args.Length:
                        harness = args[++index];
                        break;
                    case "--if-installed":
                        ifInstalled = true;
                        break;
                    case "--preserve":
                        preserve = true;
                        break;
                    case "--config-dir" when index + 1 < args.Length:
                        configDir = args[++index];
                        break;
                    case "--state-dir" when index + 1 < args.Length:
                        stateDir = args[++index];
                        break;
                }
            }

            if (harness is null)
            {
                await error.WriteLineAsync("kyberdash capture plugin install: --harness missing. Expected one of: opencode, factory.").ConfigureAwait(false);
                return 2;
            }

            (int exitCode, string message) = await capture.InstallPluginAsync(
                harness,
                ifInstalled,
                configDir,
                stateDir,
                preserve,
                cancellationToken).ConfigureAwait(false);
            TextWriter destination = exitCode == 0 ? output : error;
            await destination.WriteLineAsync(message).ConfigureAwait(false);
            return exitCode;
        }

        if (args.Length >= 2 && args[0] == "plugin" && args[1] == "consent")
        {
            bool on = args.Contains("--on", StringComparer.Ordinal);
            bool off = args.Contains("--off", StringComparer.Ordinal);
            string? harness = null;
            for (int index = 2; index < args.Length; index++)
            {
                if (args[index] == "--harness" && index + 1 < args.Length)
                    harness = args[++index];
            }

            if (harness is null || on == off)
            {
                await error.WriteLineAsync("Usage: kyberdash kyber capture plugin consent --harness factory --on|--off").ConfigureAwait(false);
                return 2;
            }

            (int exitCode, string message) = capture.SetFactoryConsent(on);
            TextWriter destination = exitCode == 0 ? output : error;
            await destination.WriteLineAsync(message).ConfigureAwait(false);
            return exitCode;
        }

        _ = cancellationToken;
        await output.WriteLineAsync(
            "kyberdash kyber capture: the OTLP capture receiver runs inside `kyberdash web` / `kyberdash otel`.").ConfigureAwait(false);
        return 0;
    }

    /// <summary>
    /// Records an Antigravity statusline payload. Always exits 0 and keeps stdout silent: the host
    /// disables a statusline hook that fails or prints.
    /// </summary>
    private static async Task<int> AntigravityStatusLineAsync(IServiceProvider provider, CancellationToken cancellationToken)
    {
        string raw = await Console.In.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(raw))
            return 0;

        ICaptureService capture = provider.GetRequiredService<ICaptureService>();
        try
        {
            await capture.RecordAntigravityStatusLineAsync(raw, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            await Console.Error.WriteLineAsync($"kyberdash: antigravity-statusline could not record the payload: {ex.Message}").ConfigureAwait(false);
        }

        return 0;
    }

    private static async Task<int> VacuumAsync(IServiceProvider provider, TextWriter output, string[] args)
    {
        IDoctorService doctor = provider.GetRequiredService<IDoctorService>();
        if (args.Contains("--json", StringComparer.Ordinal))
            return await DoctorAsync(provider, output, args).ConfigureAwait(false);

        if (!doctor.RunVacuum())
        {
            await output.WriteLineAsync("kyberdash kyber vacuum: the store is not a SQLite file; vacuum does not apply.").ConfigureAwait(false);
            return 0;
        }

        await output.WriteLineAsync("kyberdash kyber vacuum: checkpoint and compaction complete.").ConfigureAwait(false);
        return 0;
    }

    private static async Task<int> SpawnAsync(
        TextWriter output,
        TextWriter error,
        IProcessMode processMode,
        string mode,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(processMode);

        ProcessInvocation invocation = mode switch
        {
            "web" => new ProcessInvocation(SiblingProcessMode.SiblingExecutable("kyberdash-api"), ["web", .. args], forwardStandardInput: false),
            "mcp" => new ProcessInvocation(SiblingProcessMode.SiblingExecutable("kyberdash-mcp"), args, forwardStandardInput: true),
            _ => new ProcessInvocation(SiblingProcessMode.SiblingExecutable("kyberdash-api"), ["--otlp-only", .. args], forwardStandardInput: false),
        };

        int exitCode = await processMode
            .RunAsync(invocation, output, error, cancellationToken)
            .ConfigureAwait(false);
        return exitCode;
    }

    private static string ResolveRepositoryRoot()
    {
        string? current = AppContext.BaseDirectory;
        for (int depth = 0; depth < 8 && current is not null; depth++)
        {
            if (File.Exists(Path.Combine(current, "KyberWeave.sln")))
                return current;

            current = Path.GetDirectoryName(current);
        }

        return Directory.GetCurrentDirectory();
    }
}
