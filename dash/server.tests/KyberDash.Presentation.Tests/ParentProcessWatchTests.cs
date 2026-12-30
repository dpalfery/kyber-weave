using System.Diagnostics;
using KyberDash.Api;
using Xunit;

namespace KyberDash.Presentation.Tests;

/// <summary>
/// An engine a tray launched must not outlive that tray, including when the tray is hard-killed
/// and runs no cleanup of its own. These start the real host and a real stand-in tray.
/// </summary>
[Collection(StartsProcesses.Name)]
public sealed class ParentProcessWatchTests : IDisposable
{
    private const string ParentPidVariable = "KYBERDASH_PARENT_PID";

    // Cold .NET start on a loaded CI runner, not a performance expectation.
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan QuietWindow = TimeSpan.FromMilliseconds(500);

    private readonly string _state = Directory.CreateTempSubdirectory("kyber-parent-watch-").FullName;
    private readonly List<Process> _started = [];
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _errors = new();

    [Fact]
    public async Task EngineExitsWhenTheTrayThatLaunchedItIsKilled()
    {
        Process tray = StartStandInTray();
        Process launched = StartHost(EngineAssembly, tray.Id);
        int engine = await ReadEnginePidAsync(launched);
        Assert.False(launched.HasExited, "the engine must run while its tray does");

        tray.Kill();

        await AssertExitsAsync(engine);
    }

    [Fact]
    public async Task EngineLaunchedThroughTheCliExitsWhenTheTrayIsKilled()
    {
        // The tray may resolve `kyberdash`, which starts the engine as its own child: the tray's
        // process is then not the engine's parent, and killing the CLI alone leaves the engine up.
        Process tray = StartStandInTray();
        Process cli = StartHost(CliAssembly(), tray.Id);
        int engine = await ReadEnginePidAsync(cli);
        Assert.NotEqual(cli.Id, engine);
        Assert.False(_started.Single(process => process.Id == engine).HasExited, "the engine must run while its tray does");

        cli.Kill();
        tray.Kill();

        await AssertExitsAsync(engine);
    }

    [Fact]
    public async Task EngineExitsWhenTheTrayDiedBeforeItStarted()
    {
        Process tray = StartStandInTray();
        tray.Kill();
        using CancellationTokenSource trayGone = new(ExitTimeout);
        await tray.WaitForExitAsync(trayGone.Token);

        Process engine = StartHost(EngineAssembly, tray.Id);

        using CancellationTokenSource timeout = new(StartTimeout);
        await engine.WaitForExitAsync(timeout.Token);
        // A crash or a usage error also ends the process: only a clean exit shows the watch did it.
        Assert.True(engine.ExitCode == 0, $"the engine exited {engine.ExitCode}: {Errors()}");
    }

    [Fact]
    public async Task ShutdownIsAskedForWhenTheWatchedProcessIsKilledAndNotBefore()
    {
        TaskCompletionSource shutdown = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Process tray = StartStandInTray();
        using CancellationTokenSource timeout = new(ExitTimeout);

        // Never completes in this test: the grace outlasts it, so nothing is forced.
        _ = ParentProcessWatch.WatchAsync(tray.Id, shutdown.SetResult, static () => { }, ExitTimeout);
        // The tray is still running, so nothing must arrive: this also catches a watch that asks late.
        await Assert.ThrowsAsync<TimeoutException>(() => shutdown.Task.WaitAsync(QuietWindow, timeout.Token));

        tray.Kill();

        await shutdown.Task.WaitAsync(timeout.Token);
    }

    [Fact]
    public async Task AShutdownThatDoesNotFinishIsForced()
    {
        List<string> calls = [];
        Process tray = StartStandInTray();
        tray.Kill();
        using CancellationTokenSource timeout = new(ExitTimeout);
        await tray.WaitForExitAsync(timeout.Token);

        await ParentProcessWatch
            .WatchAsync(tray.Id, () => calls.Add("shutdown"), () => calls.Add("force"), TimeSpan.FromMilliseconds(1))
            .WaitAsync(timeout.Token);

        Assert.Equal(["shutdown", "force"], calls);
    }

    [Fact]
    public async Task AShutdownThatThrowsIsStillForced()
    {
        bool forced = false;
        Process tray = StartStandInTray();
        tray.Kill();
        using CancellationTokenSource timeout = new(ExitTimeout);
        await tray.WaitForExitAsync(timeout.Token);

        await Assert.ThrowsAsync<InvalidOperationException>(() => ParentProcessWatch
            .WatchAsync(tray.Id, () => throw new InvalidOperationException(), () => forced = true, TimeSpan.FromMilliseconds(1))
            .WaitAsync(timeout.Token));

        Assert.True(forced);
    }

    [Fact]
    public void TheTraysProcessIdIsRead()
    {
        Assert.Equal(123, ParentProcessWatch.ParsePid("123"));
    }

    [Fact]
    public void TheEnginesOwnProcessIdTiesItToNothing()
    {
        Assert.Null(ParentProcessWatch.ParsePid(
            Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-4")]
    [InlineData("tray")]
    [InlineData(" 123")]
    [InlineData("123 ")]
    [InlineData("+123")]
    [InlineData("99999999999999999999")]
    public void AValueThatNamesNoProcessTiesTheEngineToNothing(string? value)
    {
        Assert.Null(ParentProcessWatch.ParsePid(value));
    }

    public void Dispose()
    {
        foreach (Process process in _started)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
                process.WaitForExit(ExitTimeout);
            }
            // slopwatch-ignore: SW003 a process that exited while being killed is already cleaned up, and the rest still must be
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
            {
            }

            process.Dispose();
        }

        try
        {
            Directory.Delete(_state, recursive: true);
        }
        // slopwatch-ignore: SW003 leftover temp files are not a test failure
        catch (IOException)
        {
        }
    }

    private static string EngineAssembly => Path.Combine(AppContext.BaseDirectory, "kyberdash-api.dll");

    /// <summary>
    /// The CLI from its own build output: the test directory lacks the framework assemblies it
    /// loads, and only the CLI's own directory resolves the sibling engine as an install does.
    /// </summary>
    private static string CliAssembly()
    {
        DirectoryInfo framework = new(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
        string configuration = framework.Parent!.Name;
        string dash = framework.Parent!.Parent!.Parent!.Parent!.Parent!.FullName;
        return Path.Combine(dash, "server", "KyberDash.Cli", "bin", configuration, framework.Name, "kyberdash.dll");
    }

    /// <summary>
    /// The engine loads a library named <c>sqlite3</c>, which no Windows release ships and Windows
    /// does not provide: without this it takes whatever is on the machine's path, and on a CI
    /// runner that one crashes. Windows' own SQLite, under that name, is what these tests run on.
    /// </summary>
    private string WindowsSqliteDirectory()
    {
        string directory = Directory.CreateDirectory(Path.Combine(_state, "native")).FullName;
        string library = Path.Combine(directory, "sqlite3.dll");
        if (!File.Exists(library))
            File.Copy(Path.Combine(Environment.SystemDirectory, "winsqlite3.dll"), library);
        return directory;
    }

    /// <summary>A process that only waits, standing in for the tray.</summary>
    private Process StartStandInTray()
    {
        ProcessStartInfo startInfo = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("ping", ["-n", "120", "127.0.0.1"])
            : new ProcessStartInfo("sleep", ["120"]);
        startInfo.RedirectStandardOutput = true;
        return Start(startInfo);
    }

    private Process StartHost(string assembly, int trayPid)
    {
        ProcessStartInfo startInfo = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in (string[])
        [
            assembly, "web", "--no-open", "--no-otlp", "--port", "0",
            "--state-dir", _state, "--db", Path.Combine(_state, "canon.db"),
        ])
        {
            startInfo.ArgumentList.Add(argument);
        }

        // The engine imports harness history from the home directory: give it an empty one.
        startInfo.Environment["HOME"] = _state;
        startInfo.Environment["USERPROFILE"] = _state;
        foreach (string variable in (string[])["APPDATA", "LOCALAPPDATA", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_CACHE_HOME"])
            startInfo.Environment[variable] = Directory.CreateDirectory(Path.Combine(_state, variable)).FullName;
        if (OperatingSystem.IsWindows())
            startInfo.Environment["PATH"] = WindowsSqliteDirectory() + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        startInfo.Environment[ParentPidVariable] = trayPid.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Process process = Start(startInfo);
        process.ErrorDataReceived += (_, line) =>
        {
            if (line.Data is not null)
                _errors.Enqueue(line.Data);
        };
        process.BeginErrorReadLine();
        return process;
    }

    private Process Start(ProcessStartInfo startInfo)
    {
        Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"could not start {startInfo.FileName}");
        _started.Add(process);
        return process;
    }

    private async Task<int> ReadEnginePidAsync(Process host)
    {
        using CancellationTokenSource timeout = new(StartTimeout);
        while (await host.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
        {
            if (!line.Contains("kyberdash.web.listening", StringComparison.Ordinal))
                continue;

            using System.Text.Json.JsonDocument announcement = System.Text.Json.JsonDocument.Parse(line);
            int pid = announcement.RootElement.GetProperty("pid").GetInt32();
            if (pid != host.Id)
                _started.Add(Process.GetProcessById(pid));
            return pid;
        }

        await host.WaitForExitAsync(timeout.Token);
        throw new InvalidOperationException(
            $"the host exited {host.ExitCode} without announcing that it was listening: {Errors()}");
    }

    private string Errors() => string.Join(Environment.NewLine, _errors);

    private async Task AssertExitsAsync(int pid)
    {
        Process engine = _started.Single(process => process.Id == pid);
        using CancellationTokenSource timeout = new(ExitTimeout);
        try
        {
            await engine.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            Assert.Fail($"the engine (pid {pid}) is still running {ExitTimeout.TotalSeconds}s after its tray was killed");
        }
    }
}

/// <summary>
/// Runs apart from every other test: macOS cannot create a socket already closed to child
/// processes, so a process started mid-bind can inherit another test's port and keep it taken.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class StartsProcesses
{
    public const string Name = "Starts processes";
}
