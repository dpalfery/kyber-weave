using KyberDash.Core.Exceptions;
using KyberDash.Core.Processes;
using KyberDash.Domain;
using Xunit;

namespace KyberDash.Application.Tests;

/// <summary>
/// Proves the quit, launch and running decisions of <see cref="MenubarService"/> in memory: which binary is
/// signalled, when nothing is, and when a force-kill is allowed.
/// </summary>
public sealed class MenubarServiceTrayTests : IDisposable
{
    private readonly TempDirectory state = new();
    private readonly List<(string File, string[] Args)> calls = [];
    private bool trayRunning;
    private bool killStopsTray = true;
    private bool onlySigkillStopsTray;
    private bool quitThrowsTimeout;
    private Exception? quitThrows;
    private int? probeExitCode;
    private int killTakesPolls;
    private bool probeFailsAfterKill;
    private Exception? openThrows;
    private Action<string> startDetached = _ => { };
    private readonly List<string> started = [];
    private int pendingPolls;
    private int delayCalls;
    private int pkillExitCode;
    private bool onlySigkillFails;
    private Exception? pkillThrows;
    private bool quitStopsTray = true;
    private string? runningBinary;
    private readonly HashSet<string> installedBinaries = new(StringComparer.Ordinal);

    /// <summary>Deletes the scratch state directory.</summary>
    public void Dispose()
    {
        state.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task QuitRefusesAPlatformTheTrayDoesNotShipFor()
    {
        MenubarService service = Create(TrayPlatform.Other);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(1, outcome.ExitCode);
        Assert.Contains("platform", outcome.Message, StringComparison.Ordinal);
        Assert.Empty(calls);
    }

    [Fact]
    public async Task QuitWithNoRecordedInstallExitsOneAndRunsNothing()
    {
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(1, outcome.ExitCode);
        Assert.Contains("no tray install recorded", outcome.Message, StringComparison.Ordinal);
        Assert.Empty(calls);
    }

    [Fact]
    public async Task QuitWithAMissingBundleExitsZeroAndRunsNothing()
    {
        RecordInstall(TrayPlatform.MacOS, createBinary: false);
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(0, outcome.ExitCode);
        Assert.Contains("not running", outcome.Message, StringComparison.Ordinal);
        Assert.Empty(calls);
    }

    [Fact]
    public async Task QuitWhenTheRecordedTrayIsNotRunningExitsZeroWithoutSignallingIt()
    {
        string binary = RecordInstall(TrayPlatform.MacOS);
        trayRunning = false;
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(0, outcome.ExitCode);
        Assert.DoesNotContain(calls, call => call.File == binary);
        Assert.DoesNotContain(calls, call => call.File == "/usr/bin/pkill");
    }

    [Fact]
    public async Task QuitAsksOnlyTheRecordedBinaryToQuitAndNeverKillsATrayThatExited()
    {
        string binary = RecordInstall(TrayPlatform.MacOS);
        trayRunning = true;
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(0, outcome.ExitCode);
        Assert.True(Called(binary, "--quit"));
        Assert.DoesNotContain(calls, call => call.File == "/usr/bin/pkill");
        // Every lookup names the recorded binary, never the generic tray pattern a developer's own tray also matches.
        Assert.All(
            calls.Where(call => call.File == "/usr/bin/pgrep"),
            call => Assert.Equal(["-f", ExpectedPattern(@"KyberDash\.app")], call.Args));
    }

    [Fact]
    public async Task QuitForceKillsOnlyTheRecordedBinaryOnMacosWhenItIgnoresTheQuit()
    {
        _ = RecordInstall(TrayPlatform.MacOS);
        trayRunning = true;
        quitThrowsTimeout = true;
        quitStopsTray = false;
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(0, outcome.ExitCode);
        Assert.True(Called("/usr/bin/pkill", "-f", ExpectedPattern(@"KyberDash\.app")));
    }

    [Fact]
    public async Task QuitReportsAFailureOutcomeWhenTheQuitToolCannotBeStarted()
    {
        _ = RecordInstall(TrayPlatform.MacOS);
        trayRunning = true;
        quitThrows = new System.ComponentModel.Win32Exception("exec format error");
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(1, outcome.ExitCode);
        Assert.StartsWith("kyberdash menubar: quit:", outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(calls, call => call.File == "/usr/bin/pkill");
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task QuitReportsAFailureOutcomeForAnIoOrAccessFailure(Type exceptionType)
    {
        _ = RecordInstall(TrayPlatform.MacOS);
        trayRunning = true;
        quitThrows = (Exception)Activator.CreateInstance(exceptionType, "denied")!;
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(1, outcome.ExitCode);
        Assert.StartsWith("kyberdash menubar: quit: denied", outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task QuitSignalsWithAPatternAnchoredToTheStartOfTheCommandLine()
    {
        string binary = RecordInstall(TrayPlatform.MacOS);
        trayRunning = true;
        quitStopsTray = false;
        MenubarService service = Create(TrayPlatform.MacOS);

        _ = await service.QuitAsync();

        string pattern = Assert.Single(PkillArguments())[1];
        System.Text.RegularExpressions.Regex matcher = new(pattern);
        Assert.Matches(matcher, binary);
        Assert.Matches(matcher, binary + " --flag");
        Assert.DoesNotMatch(matcher, "/usr/bin/vim " + binary);
        Assert.DoesNotMatch(matcher, binary + "-other");
        Assert.DoesNotMatch(matcher, binary.Replace('.', 'x'));
    }

    [Fact]
    public async Task QuitGivesAForceKilledTrayAFewPollsToDisappearBeforeReportingFailure()
    {
        _ = RecordInstall(TrayPlatform.MacOS);
        trayRunning = true;
        quitStopsTray = false;
        killTakesPolls = 3;
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(0, outcome.ExitCode);
        // The tray only disappears on the third poll after the kill, so a grace wait must have polled again.
        Assert.True(PgrepCallsAfterKill() >= 3, "the kill must be followed by a grace wait that polls until the tray is gone");
        Assert.True(delayCalls > 0);
        Assert.Equal([["-f", ExpectedPattern(@"KyberDash\.app")]], PkillArguments());
    }

    [Fact]
    public async Task QuitSendsSigkillWhenTheTrayIgnoresSigterm()
    {
        _ = RecordInstall(TrayPlatform.MacOS);
        trayRunning = true;
        quitStopsTray = false;
        onlySigkillStopsTray = true;
        killTakesPolls = 2;
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(0, outcome.ExitCode);
        string pattern = ExpectedPattern(@"KyberDash\.app");
        Assert.Equal([["-f", pattern], ["-9", "-f", pattern]], PkillArguments());
    }

    [Fact]
    public async Task QuitDoesNotSendSigkillWhenTheProbeFailsAfterSigterm()
    {
        _ = RecordInstall(TrayPlatform.MacOS);
        trayRunning = true;
        quitStopsTray = false;
        killStopsTray = false;
        probeFailsAfterKill = true;
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(1, outcome.ExitCode);
        Assert.StartsWith("kyberdash menubar: could not probe for the tray:", outcome.Message, StringComparison.Ordinal);
        _ = Assert.Single(PkillArguments());
    }

    [Fact]
    public async Task InstallWaitsForATrayThatExitsShortlyAfterSigterm()
    {
        trayRunning = true;
        quitStopsTray = false;
        killTakesPolls = 3;
        MenubarService service = Create(TrayPlatform.MacOS);

        await QuitForInstallAsync(service);

        Assert.False(trayRunning);
        Assert.Equal([["-f", InstallPattern]], PkillArguments());
    }

    [Fact]
    public async Task InstallSendsSigkillWhenTheTrayIgnoresSigterm()
    {
        trayRunning = true;
        quitStopsTray = false;
        onlySigkillStopsTray = true;
        killTakesPolls = 2;
        MenubarService service = Create(TrayPlatform.MacOS);

        await QuitForInstallAsync(service);

        Assert.False(trayRunning);
        Assert.Equal(["-f", InstallPattern], PkillArguments()[0]);
        Assert.Contains(PkillArguments(), args => args.SequenceEqual(["-9", "-f", ExpectedPattern(@"KyberDash\.app")]));
    }

    [Fact]
    public async Task InstallAsksOnlyTheAppCopiesThatExistToQuit()
    {
        string binary = Path.Combine(state.Path, "KyberDash.app", "Contents", "MacOS", "kyberdash-tray");
        _ = installedBinaries.Add(binary);
        trayRunning = true;
        MenubarService service = Create(TrayPlatform.MacOS);

        await QuitForInstallAsync(service);

        (string File, string[] Args) quit = Assert.Single(calls, call => call.Args.SequenceEqual(["--quit"]));
        Assert.Equal(binary, quit.File);
        Assert.Empty(PkillArguments());
    }

    [Fact]
    public async Task InstallNeverSendsSigkillToATrayOutsideTheInstalledAppCopies()
    {
        trayRunning = true;
        quitStopsTray = false;
        onlySigkillStopsTray = true;
        runningBinary = "/src/kyber-weave/target/KyberDash.app/Contents/MacOS/kyberdash-tray";
        MenubarService service = Create(TrayPlatform.MacOS);

        TrayInstallException failure = await Assert.ThrowsAsync<TrayInstallException>(() => QuitForInstallAsync(service));

        Assert.Equal("quit", failure.Step);
        Assert.True(trayRunning);
        string[][] forced = [.. PkillArguments().Where(args => args[0] == "-9")];
        Assert.NotEmpty(forced);
        Assert.All(forced, args => Assert.DoesNotMatch(new System.Text.RegularExpressions.Regex(args[^1]), runningBinary));
    }

    [Fact]
    public async Task InstallFailsOnlyAfterTheTraySurvivesBothSignals()
    {
        trayRunning = true;
        quitStopsTray = false;
        killStopsTray = false;
        MenubarService service = Create(TrayPlatform.MacOS);

        TrayInstallException failure = await Assert.ThrowsAsync<TrayInstallException>(() => QuitForInstallAsync(service));

        Assert.Equal("quit", failure.Step);
        Assert.Contains("would not stop", failure.Message, StringComparison.Ordinal);
        Assert.Contains(PkillArguments(), args => args[0] == "-9");
        Assert.True(PgrepCallsAfterKill() > 2, "each signal must be followed by a grace wait");
    }

    [Fact]
    public async Task InstallStopsWhenItCannotProbeForTheTray()
    {
        trayRunning = true;
        probeExitCode = 2;
        MenubarService service = Create(TrayPlatform.MacOS);

        TrayInstallException failure = await Assert.ThrowsAsync<TrayInstallException>(() => QuitForInstallAsync(service));

        Assert.Equal("quit", failure.Step);
        Assert.Contains("could not probe", failure.Message, StringComparison.Ordinal);
        Assert.Empty(PkillArguments());
    }

    [Fact]
    public async Task InstallDoesNotReadAProbeThatFailsAfterSigtermAsAnExitedTray()
    {
        trayRunning = true;
        quitStopsTray = false;
        killStopsTray = false;
        probeFailsAfterKill = true;
        MenubarService service = Create(TrayPlatform.MacOS);

        TrayInstallException failure = await Assert.ThrowsAsync<TrayInstallException>(() => QuitForInstallAsync(service));

        Assert.Contains("could not probe", failure.Message, StringComparison.Ordinal);
        _ = Assert.Single(PkillArguments());
    }

    [Fact]
    public async Task InstallReportsWhyPkillFailed()
    {
        trayRunning = true;
        quitStopsTray = false;
        killStopsTray = false;
        pkillExitCode = 2;
        MenubarService service = Create(TrayPlatform.MacOS);

        TrayInstallException failure = await Assert.ThrowsAsync<TrayInstallException>(() => QuitForInstallAsync(service));

        Assert.Equal("quit", failure.Step);
        Assert.Contains("pkill broke", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task QuitReportsWhySigkillFailed()
    {
        _ = RecordInstall(TrayPlatform.MacOS);
        trayRunning = true;
        quitStopsTray = false;
        killStopsTray = false;
        onlySigkillFails = true;
        pkillExitCode = 2;
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(1, outcome.ExitCode);
        Assert.Equal("pkill broke", outcome.Message);
        Assert.Equal(2, PkillArguments().Length);
    }

    [Fact]
    public async Task InstallReportsWhySigkillFailed()
    {
        trayRunning = true;
        quitStopsTray = false;
        killStopsTray = false;
        onlySigkillFails = true;
        pkillExitCode = 2;
        MenubarService service = Create(TrayPlatform.MacOS);

        TrayInstallException failure = await Assert.ThrowsAsync<TrayInstallException>(() => QuitForInstallAsync(service));

        Assert.Contains("pkill broke", failure.Message, StringComparison.Ordinal);
        Assert.Contains(PkillArguments(), args => args[0] == "-9");
    }

    [Theory]
    [InlineData(typeof(System.ComponentModel.Win32Exception))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(TimeoutException))]
    public async Task InstallReportsAQuitFailureWhenPkillCannotRun(Type exceptionType)
    {
        trayRunning = true;
        quitStopsTray = false;
        pkillThrows = (Exception)Activator.CreateInstance(exceptionType, "blocked")!;
        MenubarService service = Create(TrayPlatform.MacOS);

        TrayInstallException failure = await Assert.ThrowsAsync<TrayInstallException>(() => QuitForInstallAsync(service));

        Assert.Equal("quit", failure.Step);
        Assert.Contains("blocked", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task QuitStillReportsFailureWhenTheKilledTrayNeverDisappears()
    {
        _ = RecordInstall(TrayPlatform.MacOS);
        trayRunning = true;
        quitStopsTray = false;
        killTakesPolls = 500;
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(1, outcome.ExitCode);
        Assert.True(PgrepCallsAfterKill() > 1, "the grace wait must poll more than once before giving up");
        Assert.True(delayCalls > 0);
    }

    [Fact]
    public async Task QuitReportsAFailureWhenTheTrayOutlivesTheForceKill()
    {
        _ = RecordInstall(TrayPlatform.MacOS);
        trayRunning = true;
        quitStopsTray = false;
        killStopsTray = false;
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(1, outcome.ExitCode);
        Assert.Contains("after quit and kill", outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task QuitNeverForceKillsOnWindows()
    {
        _ = RecordInstall(TrayPlatform.Windows);
        trayRunning = true;
        quitStopsTray = false;
        MenubarService service = Create(TrayPlatform.Windows);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(1, outcome.ExitCode);
        Assert.Contains("still running after quit", outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(calls, call => call.File == "/usr/bin/pkill");
    }

    [Fact]
    public async Task LaunchWithNoRecordedInstallExitsOneAndStartsNothing()
    {
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.LaunchAsync();

        Assert.Equal(1, outcome.ExitCode);
        Assert.Empty(calls);
    }

    [Fact]
    public async Task LaunchOpensTheRecordedBundleOnMacos()
    {
        _ = RecordInstall(TrayPlatform.MacOS);
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.LaunchAsync();

        Assert.Equal(0, outcome.ExitCode);
        (string File, string[] Args) open = Assert.Single(calls);
        Assert.Equal("/usr/bin/open", open.File);
        Assert.Equal([Path.Combine(state.Path, "KyberDash.app")], open.Args);
    }

    [Theory]
    [InlineData(typeof(System.ComponentModel.Win32Exception))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(TimeoutException))]
    public async Task LaunchReportsAFailureOutcomeWhenOpenCannotRunOnMacos(Type exceptionType)
    {
        _ = RecordInstall(TrayPlatform.MacOS);
        Directory.CreateDirectory(Path.Combine(state.Path, "KyberDash.app"));
        openThrows = (Exception)Activator.CreateInstance(exceptionType, "blocked")!;
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.LaunchAsync();

        Assert.Equal(1, outcome.ExitCode);
        Assert.Equal("kyberdash menubar: launch: blocked", outcome.Message);
    }

    [Fact]
    public async Task LaunchStartsTheRecordedExecutableOnWindows()
    {
        string binary = RecordInstall(TrayPlatform.Windows);
        MenubarService service = Create(TrayPlatform.Windows);

        MenubarInstallOutcome outcome = await service.LaunchAsync();

        Assert.Equal(0, outcome.ExitCode);
        Assert.Equal([binary], started);
    }

    [Theory]
    [InlineData(typeof(System.ComponentModel.Win32Exception))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task LaunchReportsAFailureOutcomeWhenWindowsCannotStartTheTray(Type exceptionType)
    {
        _ = RecordInstall(TrayPlatform.Windows);
        startDetached = _ => throw (Exception)Activator.CreateInstance(exceptionType, "blocked")!;
        MenubarService service = Create(TrayPlatform.Windows);

        MenubarInstallOutcome outcome = await service.LaunchAsync();

        Assert.Equal(1, outcome.ExitCode);
        Assert.Equal("kyberdash menubar: launch: blocked", outcome.Message);
    }

    [Theory]
    [InlineData("4242\n", 0)]
    [InlineData("", 1)]
    public async Task CountRunningIsZeroForOneTrayAndOneForNone(string listing, int exitCode)
    {
        listingOutput = listing;
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.CountRunningAsync();

        Assert.Equal(exitCode, outcome.ExitCode);
    }

    [Fact]
    public async Task CountRunningReportsAFailureWhenPgrepFailsInsteadOfCountingItsOutput()
    {
        listingOutput = "4242\n";
        probeExitCode = 2;
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.CountRunningAsync();

        Assert.Equal(1, outcome.ExitCode);
        Assert.StartsWith("kyberdash menubar: could not probe for the tray:", outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("is running", outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CountRunningTreatsPgrepExitOneAsNoTrayEvenWithStrayOutput()
    {
        listingOutput = "4242\n";
        probeExitCode = 1;
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.CountRunningAsync();

        Assert.Equal(1, outcome.ExitCode);
        Assert.Equal("kyberdash: no tray process running", outcome.Message);
    }

    [Fact]
    public async Task QuitReportsAFailureWhenTheRunningProbeFailsAndSignalsNothing()
    {
        string binary = RecordInstall(TrayPlatform.MacOS);
        trayRunning = true;
        probeExitCode = 2;
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(1, outcome.ExitCode);
        Assert.StartsWith("kyberdash menubar: could not probe for the tray:", outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(calls, call => call.File == binary);
        Assert.DoesNotContain(calls, call => call.File == "/usr/bin/pkill");
    }

    [Fact]
    public async Task QuitEscapesRegexMetacharactersInTheRecordedPath()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        _ = RecordInstall(TrayPlatform.MacOS, appName: "Kyber.Dash (1).app");
        trayRunning = true;
        quitStopsTray = false;
        MenubarService service = Create(TrayPlatform.MacOS);

        _ = await service.QuitAsync();

        Assert.True(Called("/usr/bin/pkill", "-f", ExpectedPattern(@"Kyber\.Dash \(1\)\.app")));
    }

    [Fact]
    public async Task QuitReportsAFailureWhenPkillItselfFails()
    {
        _ = RecordInstall(TrayPlatform.MacOS);
        trayRunning = true;
        quitStopsTray = false;
        pkillExitCode = 2;
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(1, outcome.ExitCode);
        Assert.Equal("pkill broke", outcome.Message);
    }

    [Fact]
    public async Task QuitTreatsPkillExitOneAsNothingLeftToSignal()
    {
        _ = RecordInstall(TrayPlatform.MacOS);
        trayRunning = true;
        quitStopsTray = false;
        pkillExitCode = 1;
        MenubarService service = Create(TrayPlatform.MacOS);

        MenubarInstallOutcome outcome = await service.QuitAsync();

        Assert.Equal(0, outcome.ExitCode);
    }

    [Fact]
    public async Task CountRunningCountsOnlyTheRecordedBinaryWhenOneIsRecorded()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        _ = RecordInstall(TrayPlatform.MacOS);
        trayRunning = true;
        MenubarService service = Create(TrayPlatform.MacOS);

        _ = await service.CountRunningAsync();

        Assert.Equal(["-f", ExpectedPattern(@"KyberDash\.app")], calls.Single(call => call.File == "/usr/bin/pgrep").Args);
    }

    [Fact]
    public async Task CountRunningRefusesAPlatformTheTrayDoesNotShipFor()
    {
        MenubarService service = Create(TrayPlatform.Other);

        MenubarInstallOutcome outcome = await service.CountRunningAsync();

        Assert.Equal(1, outcome.ExitCode);
        Assert.Empty(calls);
    }

    private string? listingOutput;

    private MenubarService Create(TrayPlatform platform) => new(
        new FakeServerStateRepository(state.Path),
        RunToolAsync,
        platform,
        (_, _) =>
        {
            delayCalls++;
            return Task.CompletedTask;
        },
        path =>
        {
            started.Add(path);
            startDetached(path);
        },
        trayBinaryExists: installedBinaries.Contains);

    /// <summary>Writes the tray record and, unless told not to, the binary it names; returns the binary's path.</summary>
    private string RecordInstall(TrayPlatform platform, bool createBinary = true, string appName = "KyberDash.app")
    {
        bool mac = platform == TrayPlatform.MacOS;
        string recorded = mac ? Path.Combine(state.Path, appName) : Path.Combine(state.Path, "kyberdash-tray.exe");
        string binary = mac ? Path.Combine(recorded, "Contents", "MacOS", "kyberdash-tray") : recorded;
        if (createBinary)
        {
            _ = Directory.CreateDirectory(Path.GetDirectoryName(binary)!);
            File.WriteAllText(binary, string.Empty);
        }

        string json = System.Text.Json.JsonSerializer.Serialize(new
        {
            path = recorded,
            version = "1.0.0",
            installedAt = "2026-01-01T00:00:00.000Z",
            platform = mac ? "darwin" : "win32",
        });
        File.WriteAllText(Path.Combine(state.Path, MenubarService.TrayRecordFile), json);
        return binary;
    }

    private Task<ProcessResult> RunToolAsync(string fileName, string[] arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        calls.Add((fileName, arguments));
        if (fileName == "/usr/bin/open" && openThrows is not null)
        {
            throw openThrows;
        }

        if (fileName == "/usr/bin/pkill")
        {
            bool forced = arguments[0] == "-9";
            bool matches = !forced || runningBinary is null || System.Text.RegularExpressions.Regex.IsMatch(runningBinary, arguments[^1]);
            bool stops = killStopsTray && matches && (!onlySigkillStopsTray || forced);
            if (stops && killTakesPolls > 0)
            {
                pendingPolls = killTakesPolls;
            }
            else
            {
                trayRunning = trayRunning && !stops;
            }

            if (probeFailsAfterKill)
            {
                probeExitCode = 2;
            }

            if (pkillThrows is not null)
            {
                throw pkillThrows;
            }

            int exitCode = onlySigkillFails && !forced ? 0 : pkillExitCode;
            return Task.FromResult(new ProcessResult(exitCode, string.Empty, exitCode > 1 ? "pkill broke" : string.Empty));
        }

        if (fileName == "/usr/bin/pgrep" || fileName == "tasklist")
        {
            string output = listingOutput ?? (trayRunning ? "4242\n" : string.Empty);
            if (pendingPolls > 0 && --pendingPolls == 0)
            {
                trayRunning = false;
            }

            if (fileName == "tasklist" && trayRunning && listingOutput is null)
            {
                output = "\"kyberdash-tray.exe\",\"1\",\"Console\",\"1\",\"1 K\"\r\n";
            }

            return Task.FromResult(new ProcessResult(probeExitCode ?? (output.Length > 0 ? 0 : 1), output, probeExitCode is null ? string.Empty : "probe broke"));
        }

        // Anything else is the tray binary asked to quit.
        if (quitThrows is not null)
        {
            throw quitThrows;
        }

        if (quitThrowsTimeout)
        {
            throw new TimeoutException("the tray did not answer");
        }

        trayRunning = trayRunning && !quitStopsTray;
        return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty));
    }

    /// <summary>
    /// The pattern quit and running must use for the recorded tray, written out literally so a regression in the
    /// production escaping cannot also change the expectation. Only the scratch directory prefix is escaped here.
    /// </summary>
    /// <param name="escapedAppName">The bundle name under the state directory, already regex-escaped.</param>
    private string ExpectedPattern(string escapedAppName)
    {
        // The service joins the path with the host's separator, so the expectation does too.
        string separator = System.Text.RegularExpressions.Regex.Escape(Path.DirectorySeparatorChar.ToString());
        string directory = System.Text.RegularExpressions.Regex.Escape(state.Path);
        return "^" + string.Join(separator, directory, escapedAppName, "Contents", "MacOS", "kyberdash-tray") + "( |$)";
    }

    private const string InstallPattern = "Contents/MacOS/kyberdash-tray";

    /// <summary>Runs the install's quit step against a target under the scratch directory.</summary>
    private Task QuitForInstallAsync(MenubarService service) =>
        service.QuitRunningTrayAsync(Path.Combine(state.Path, "KyberDash.app"), null, state.Path, CancellationToken.None);

    private string[][] PkillArguments() =>
        [.. calls.Where(call => call.File == "/usr/bin/pkill").Select(call => call.Args)];

    private int PgrepCallsAfterKill()
    {
        int kill = calls.FindIndex(call => call.File == "/usr/bin/pkill");
        return calls.Skip(kill + 1).Count(call => call.File == "/usr/bin/pgrep");
    }

    private bool Called(string file, params string[] args) =>
        calls.Any(call => call.File == file && call.Args.SequenceEqual(args));
}
