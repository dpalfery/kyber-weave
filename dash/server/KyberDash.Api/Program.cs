using System.Globalization;
using System.Text.Json;
using KyberDash.Api.Endpoints;
using KyberDash.Application;
using KyberDash.Contracts.Services;
using KyberDash.Core;
using KyberDash.Core.Exceptions;
using KyberDash.Domain;

namespace KyberDash.Api;

/// <summary>
/// Entry point for <c>kyberdash-api</c>: the loopback REST/SSE dashboard server and OTLP/HTTP
/// collector.
/// </summary>
/// <remarks>
/// This host owns transport lifetime only. It binds sockets, takes the single-engine lease so two
/// dashboards cannot share a store, announces readiness on stdout, and tears those down again.
/// Everything it answers comes from the dependencies <see cref="ServiceCollectionExtensions.AddDashApplication"/>
/// registers.
/// </remarks>
public static partial class Program
{

    /// <summary>Marker written to stdout once the web listener answers, so launchers can wait for it.</summary>
    public const string ListeningEvent = "kyberdash.web.listening";

    /// <summary>API contract version reported in the listening line and by <c>/api/kyber/version</c>.</summary>
    public const int ApiContractVersion = 1;

    /// <summary>Port used when neither the command line, the environment, nor the settings name one.</summary>
    public const int DefaultWebPort = 4747;

    /// <summary>Port the OTLP collector prefers before falling back to an ephemeral one.</summary>
    public const int DefaultOtlpPort = OtlpCollector.DefaultOtlpPort;

    private static readonly JsonSerializerOptions ListeningJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Runs the collector and dashboard host.</summary>
    /// <param name="args">The process command line.</param>
    /// <returns>Process exit code: <c>0</c> on a clean shutdown, <c>1</c> on a startup failure, <c>2</c> on bad arguments.</returns>
    public static async Task<int> Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (args.Contains("--version", StringComparer.Ordinal))
        {
            string version;
            try
            {
                version = ResolveVersion();
            }
            catch (InvalidOperationException exception)
            {
                await Console.Error.WriteLineAsync($"--version: {exception.Message}").ConfigureAwait(false);
                return 1;
            }

            try
            {
                await Console.Out.WriteLineAsync(version).ConfigureAwait(false);
            }
            // slopwatch-ignore: SW003 closed pipe such as head closing output is reader choice, not version failure
            catch (IOException)
            {
                // A closed pipe (for example `| head`) is the reader's choice, not a failure.
            }

            return 0;
        }

        if (args.Contains("--help", StringComparer.Ordinal) || args.Contains("-h", StringComparer.Ordinal))
        {
            DashCommandLine.WriteHelp(Console.Out);
            return 0;
        }

        DashRuntimeSettings runtime;
        try
        {
            runtime = DashCommandLine.Parse(args);
        }
        catch (DashValidationException ex)
        {
            await Console.Error.WriteLineAsync($"kyberdash-api: {ex.Message}").ConfigureAwait(false);
            return 2;
        }

        using CancellationTokenSource shutdown = new();
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = true;
            shutdown.Cancel();
        };
        Console.CancelKeyPress += onCancel;
        if (ParentProcessWatch.ParsePid(Environment.GetEnvironmentVariable(ParentProcessWatch.EnvironmentVariable)) is int parentPid)
        {
            // Not awaited: it lives as long as the process does, and ends it if the launcher dies.
            _ = ParentProcessWatch.WatchAsync(
                parentPid,
                () => Cancel(shutdown),
                static () => Environment.Exit(0),
                ParentProcessWatch.ShutdownGrace);
        }

        try
        {
            return await RunAsync(runtime, shutdown).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
        {
            // Stopped while still starting.
            return 0;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }

    private static void Cancel(CancellationTokenSource shutdown)
    {
        try
        {
            shutdown.Cancel();
        }
        // slopwatch-ignore: SW003 the host already returned and disposed the source, so there is nothing left to stop
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// Builds the host without starting it. Tests and embedding hosts call this to drive the real
    /// endpoint map against substituted services.
    /// </summary>
    /// <param name="settings">Transport settings; when omitted they are parsed from <paramref name="args"/>.</param>
    /// <param name="args">The process command line, used only when <paramref name="settings"/> is omitted.</param>
    /// <returns>The configured web application.</returns>
    public static WebApplication BuildApplication(DashRuntimeSettings? settings = null, string[]? args = null)
    {
        DashRuntimeSettings runtime = settings ?? DashCommandLine.Parse(args ?? []);
        WebApplicationOptions options = new()
        {
            Args = [],
            // The dashboard serves its own SPA; host-level appsettings loading is not wanted here.
            EnvironmentName = Environments.Production,
        };

        WebApplicationBuilder builder = WebApplication.CreateBuilder(options);
        builder.Logging.AddConsole();
        ConfigureServices(builder.Services, runtime);
        WebApplication app = builder.Build();
        app.Use(async (context, next) =>
        {
            DashRuntimeSettings bound = context.RequestServices.GetRequiredService<DashRuntimeSettings>();
            if (!LoopbackBinding.RequestAllowed(context.Request.Path.Value ?? "/", context.Connection.LocalPort, bound))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await next(context).ConfigureAwait(false);
        });
        app.MapDashApiEndpoints();
        app.MapOtlpEndpoints();
        return app;
    }

    /// <summary>Registers the application container and the transport settings a host binds.</summary>
    /// <param name="services">The service collection to populate.</param>
    /// <param name="settings">The transport settings to bind.</param>
    public static void ConfigureServices(IServiceCollection services, DashRuntimeSettings settings)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);

        services.AddDashApplication(settings.ToDashOptions());
        services.AddSingleton(settings);
    }

    /// <summary>Resolves the reported version from the assembly's informational version.</summary>
    public static string ResolveVersion()
    {
        return DashVersion.Current;
    }

    /// <summary>The host's start stamp, read from the clock the composition root wires.</summary>
    private static string StartedAtStamp(TimeProvider time) =>
        time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static async Task<int> RunAsync(
        DashRuntimeSettings runtime,
        CancellationTokenSource shutdown)
    {
        Directory.CreateDirectory(runtime.StateDirectory);

        WebApplication app = BuildApplication(runtime);
        IEngineLifecycleService lifecycle = app.Services.GetRequiredService<IEngineLifecycleService>();
        runtime.ApplyDashOptions(ResolveOptions(app.Services));

        runtime.WebPort = ResolveWebPort(app.Services, runtime);
        runtime.Version = string.IsNullOrWhiteSpace(runtime.Version) ? ResolveVersion() : runtime.Version;

        await using OwnedEngineLease lease = await AcquireLeaseAsync(lifecycle, runtime, shutdown).ConfigureAwait(false);
        if (lease.Lease is null)
            return lease.ExitCode;

        if (LoopbackBinding.ShouldUseEphemeralOtlpPort(
                runtime.OtlpEnabled,
                runtime.OtlpPortExplicit,
                LoopbackBinding.LoopbackPortIsFree(runtime.OtlpPort)))
        {
            runtime.OtlpPort = 0;
        }

        IJobSchedulerService jobs;
        IOtlpCollectorService collector;
        bool retriedEphemeral = false;
        while (true)
        {
            BindEndpoints(app, runtime);
            jobs = app.Services.GetRequiredService<IJobSchedulerService>();
            collector = app.Services.GetRequiredService<IOtlpCollectorService>();

            try
            {
                await app.StartAsync(shutdown.Token).ConfigureAwait(false);
                break;
            }
            catch (IOException ex) when (LoopbackBinding.IsBindFailure(ex))
            {
                // The pre-bind probe can lose a race. A non-explicit collector port gets one
                // more start on an ephemeral port; a web-port failure does not move.
                if (!retriedEphemeral && LoopbackBinding.ShouldRetryOtlpBindOnEphemeral(ex, runtime))
                {
                    retriedEphemeral = true;
                    await app.DisposeAsync().ConfigureAwait(false);
                    runtime.OtlpPort = 0;
                    app = BuildApplication(runtime);
                    lifecycle = app.Services.GetRequiredService<IEngineLifecycleService>();
                    continue;
                }

                await Console.Error.WriteLineAsync(LoopbackBinding.DescribeBindFailure(ex, runtime)).ConfigureAwait(false);
                return 1;
            }
        }

        jobs.Start();

        // Admission only queues: without this loop accepted telemetry stays in memory until the
        // process exits, so nothing a harness posts ever reaches the store readers query.
        if (collector is OtlpCollectorService otlpLifecycle)
            otlpLifecycle.Start();

        IReadOnlyList<string> boundAddresses = ReadBoundAddresses(app);
        // Equal ports share one socket. Remember that before the web port is replaced
        // with the address Kestrel actually bound.
        bool sharedCollectorSocket = runtime.OtlpEnabled && runtime.OtlpPort == runtime.WebPort;
        if (!runtime.OtlpOnly)
        {
            Uri webUri = LoopbackBinding.SelectWebUrl(boundAddresses, runtime.WebPort, runtime.OtlpPort);
            if (webUri.Port > 0)
                runtime.WebPort = webUri.Port;

            string webUrl = webUri.GetLeftPart(UriPartial.Authority);
            lease.Lease.UpdateUrl(webUri);
            lifecycle.PublishServerInfo(
                runtime.StateDirectory,
                new ServerInfo(
                    webUri.Port,
                    Environment.ProcessId,
                    StartedAtStamp(TimeProvider.System),
                    webUri,
                    ApiContractVersion));

            await AnnounceListeningAsync(runtime, webUrl).ConfigureAwait(false);

            if (runtime.OpenBrowser)
                BrowserLauncher.TryOpen(JoinViewUrl(webUrl, runtime.View));
        }

        if (runtime.OtlpEnabled)
        {
            int otlpPort = LoopbackBinding.SelectOtlpPort(boundAddresses, runtime.OtlpPort, runtime.WebPort);
            if (otlpPort <= 0 && sharedCollectorSocket && runtime.WebPort > 0)
                otlpPort = runtime.WebPort;

            if (otlpPort > 0)
            {
                runtime.OtlpPort = otlpPort;
                app.Services.GetRequiredService<IOtlpListenerState>().NoteListening(otlpPort);
            }
        }

        try
        {
            await app.WaitForShutdownAsync(shutdown.Token).ConfigureAwait(false);
        }
        // slopwatch-ignore: SW003 WaitForShutdownAsync cancellation is expected shutdown; cleanup runs after catch
        catch (OperationCanceledException)
        {
        }

        if (runtime.OtlpEnabled)
        {
            try
            {
                collector.FlushPending();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException)
            {
                await Console.Error.WriteLineAsync($"kyberdash-api: final OTLP flush failed: {ex.Message}").ConfigureAwait(false);
            }
        }

        // Stops the flush loop and writes the last batch, so a restart sees everything accepted.
        if (collector is OtlpCollectorService otlpAtShutdown)
            await otlpAtShutdown.StopAsync().ConfigureAwait(false);

        await jobs.StopAsync().ConfigureAwait(false);
        // Capture both failures separately: disposing the app must not mask a
        // delete failure, and a delete failure must not skip disposing the app.
        // Jobs and the collector have already stopped, so either failure is
        // reported and the shutdown exits 1 instead of crashing unhandled.
        Exception? clearFailure = null;
        try
        {
            lifecycle.ClearServerInfo(runtime.StateDirectory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            clearFailure = exception;
        }

        Exception? disposeFailure = null;
        try
        {
            await app.DisposeAsync().ConfigureAwait(false);
        }
        // OperationCanceledException is included by design: a dispose that
        // times out must be recorded and exit 1, not escape as an unhandled crash.
        catch (Exception exception) when (exception is OperationCanceledException or IOException or UnauthorizedAccessException or InvalidOperationException or ObjectDisposedException or TimeoutException or AggregateException)
        {
            disposeFailure = exception;
        }

        if (clearFailure is not null)
            await TryWriteErrorAsync($"kyberdash-api: failed to delete server info in {runtime.StateDirectory}: {clearFailure.Message}").ConfigureAwait(false);

        if (disposeFailure is not null)
            await TryWriteErrorAsync($"kyberdash-api: failed to dispose the host: {disposeFailure.Message}").ConfigureAwait(false);

        return clearFailure is null && disposeFailure is null ? 0 : 1;
    }

    /// <summary>Writes a diagnostic; a broken error stream must not change the exit code the caller returns.</summary>
    private static async Task TryWriteErrorAsync(string message)
    {
        try
        {
            await Console.Error.WriteLineAsync(message).ConfigureAwait(false);
        }
        // slopwatch-ignore: SW003 a broken error stream is expected, not a shutdown failure: a closed stderr fd surfaces as UnauthorizedAccessException on Unix, a broken pipe as IOException, and a disposed writer as ObjectDisposedException or InvalidOperationException; the caller has already decided its exit code and returns it after awaiting this call
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ObjectDisposedException or InvalidOperationException)
        {
            // The diagnostic has nowhere to go; the caller still returns its predetermined exit code.
        }
    }

    private static void BindEndpoints(WebApplication app, DashRuntimeSettings runtime)
    {
        app.Urls.Clear();
        if (runtime.OtlpOnly)
        {
            app.Urls.Add(DashRuntimeSettings.LoopbackUrl(runtime.OtlpPort).GetLeftPart(UriPartial.Authority));
            return;
        }

        app.Urls.Add(DashRuntimeSettings.LoopbackUrl(runtime.WebPort).GetLeftPart(UriPartial.Authority));
        if (runtime.OtlpEnabled && runtime.OtlpPort != runtime.WebPort)
        {
            app.Urls.Add(DashRuntimeSettings.LoopbackUrl(runtime.OtlpPort).GetLeftPart(UriPartial.Authority));
        }
    }

    private static int ResolveWebPort(IServiceProvider services, DashRuntimeSettings runtime)
    {
        if (runtime.WebPortExplicit)
            return runtime.WebPort;

        try
        {
            ISettingsService settings = services.GetRequiredService<ISettingsService>();
            int configured = settings.GetSettings().DashboardPort;
            return configured > 0 ? configured : DefaultWebPort;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or DashException)
        {
            return DefaultWebPort;
        }
    }

    private static DashOptions ResolveOptions(IServiceProvider services)
    {
        try
        {
            return services.GetRequiredService<DashOptions>();
        }
        catch (InvalidOperationException)
        {
            return new DashOptions();
        }
    }

    private static async Task<OwnedEngineLease> AcquireLeaseAsync(
        IEngineLifecycleService lifecycle,
        DashRuntimeSettings runtime,
        CancellationTokenSource shutdown)
    {
        string exePath = Environment.ProcessPath ?? "kyberdash-api";
        (IEngineOwnerLease? held, EngineDescriptor? existing) = await lifecycle
            .TryAcquireEngineAsync(runtime.StateDirectory, runtime.Version, exePath, shutdown.Cancel, shutdown.Token)
            .ConfigureAwait(false);

        if (held is not null)
            return new OwnedEngineLease(held);

        if (existing is not null)
        {
            await Console.Out.WriteLineAsync(JsonSerializer.Serialize(
                new
                {
                    @event = "kyberdash.web.attached",
                    pid = existing.Pid,
                    exe = existing.Exe,
                    version = existing.Version,
                    startedAt = existing.StartedAt,
                    url = existing.Url,
                },
                ListeningJsonOptions)).ConfigureAwait(false);
            await Console.Out.WriteLineAsync(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"\n  kyberdash-api: engine already running (pid {existing.Pid}, version {existing.Version}){(existing.Url is null ? string.Empty : $", at {existing.Url}")}.")).ConfigureAwait(false);
            return new OwnedEngineLease(null, exitCode: 0);
        }

        await Console.Error.WriteLineAsync(
            $"kyberdash-api: could not acquire single-instance engine lock under {runtime.StateDirectory}; another engine holds it but did not answer.").ConfigureAwait(false);
        return new OwnedEngineLease(null, exitCode: 1);
    }

    private static IReadOnlyList<string> ReadBoundAddresses(WebApplication app)
    {
        Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature? addresses = app.Services
            .GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
            .Features
            .Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>();

        return addresses is null ? [] : [.. addresses.Addresses];
    }

    private static async Task AnnounceListeningAsync(DashRuntimeSettings runtime, string webUrl)
    {
        string line = JsonSerializer.Serialize(
            new
            {
                @event = ListeningEvent,
                url = webUrl,
                pid = Environment.ProcessId,
                version = runtime.Version,
                apiVersion = ApiContractVersion,
            },
            ListeningJsonOptions);

        await Console.Out.WriteLineAsync(line).ConfigureAwait(false);
        await Console.Out.FlushAsync().ConfigureAwait(false);
    }

    private static string JoinViewUrl(string baseUrl, string? view)
    {
        if (string.IsNullOrWhiteSpace(view) || string.Equals(view.Trim(), "/", StringComparison.Ordinal))
            return baseUrl;

        string clean = view.Trim();
        return clean.StartsWith('/') ? baseUrl + clean : $"{baseUrl}/{clean}";
    }

    /// <summary>Holds an engine lease (when one was acquired) and reports the exit code to use otherwise.</summary>
    private class OwnedEngineLease(IEngineOwnerLease? lease, int exitCode = 0) : IAsyncDisposable
    {
        public IEngineOwnerLease? Lease { get; } = lease;

        public int ExitCode { get; } = exitCode;

        public async ValueTask DisposeAsync()
        {
            if (Lease is not null)
                await Lease.DisposeAsync().ConfigureAwait(false);
        }
    }

}

/// <summary>Opens the operator's browser once, ignoring a desktop session that cannot accept one.</summary>
internal static class BrowserLauncher
{
    /// <summary>Best-effort open of <paramref name="url"/>; never throws.</summary>
    public static void TryOpen(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;

        try
        {
            if (OperatingSystem.IsMacOS())
                Spawn("open", [url]);
            else if (OperatingSystem.IsLinux())
                Spawn("xdg-open", [url]);
            else if (OperatingSystem.IsWindows())
                Spawn("cmd", ["/c", "start", string.Empty, url]);
        }
        // slopwatch-ignore: SW003 browser open is best effort and never throws; missing opener leaves dashboard running
        catch (System.ComponentModel.Win32Exception)
        {
        }
        // slopwatch-ignore: SW003 invalid browser spawn is ignored because TryOpen is best-effort and never throws
        catch (InvalidOperationException)
        {
        }
    }

    private static void Spawn(string fileName, string[] arguments)
    {
        System.Diagnostics.ProcessStartInfo startInfo = new(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
            startInfo.ArgumentList.Add(argument);

        // The command hands the URL to the desktop and exits; the dashboard does not wait for it.
        using System.Diagnostics.Process? process = System.Diagnostics.Process.Start(startInfo);
    }
}
