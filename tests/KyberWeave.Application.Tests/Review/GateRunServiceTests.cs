using KyberWeave.Application.Review;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Processes;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Application.Tests.Review;

/// <summary>
/// The gate runner over the shared fakes: the council deadline, each gate's own timeout and its recorded duration all
/// follow the time provider, and the paths a gate names resolve against the repository root, with nothing started and
/// no clock waited on.
/// </summary>
public sealed class GateRunServiceTests
{
    private const string Root = "/repo";

    private readonly SleepingTimeProvider _clock = new(new DateTimeOffset(2026, 11, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryFileSystem _files;
    private readonly FakeProcessEnvironment _environment = new(currentDirectory: Root);
    private readonly RecordingPrograms _programs;
    private readonly GateRunService _service;

    public GateRunServiceTests()
    {
        _files = new InMemoryFileSystem(_clock);
        _files.CreateDirectory(Root);
        _programs = new RecordingPrograms(_clock);
        _service = new GateRunService(
            _programs,
            new NoCoverage(),
            _files,
            _clock,
            FakePathResolver.OverEmptyFileSystem(),
            _environment);
    }

    [Fact]
    public async Task AGatesDurationIsTheTimeTheClockAdvancedWhileItRan()
    {
        _programs.Takes("build", TimeSpan.FromMilliseconds(1500));

        GateReport report = await _service.RunAsync(Config(Gate("build")), Root);

        Assert.Equal(1500, Assert.Single(report.Gates).DurationMilliseconds);
    }

    [Fact]
    public async Task AGateTheDeadlinePassedBeforeItStartsIsReportedWithoutRunningIt()
    {
        _programs.Takes("first", TimeSpan.FromSeconds(6));

        GateReport report = await _service.RunAsync(Config(Gate("first"), Gate("second")), Root, deadline: TimeSpan.FromSeconds(5));

        Assert.Equal(GateOutcome.Completed, report.Gates[0].Outcome);
        Assert.Equal(GateOutcome.DeadlinePassed, report.Gates[1].Outcome);
        Assert.Equal(["first"], _programs.Started);
    }

    [Fact]
    public async Task EachGateRunsForTheShorterOfItsOwnTimeoutAndTheTimeLeft()
    {
        _programs.Takes("first", TimeSpan.FromSeconds(4));
        _programs.Takes("second", TimeSpan.FromSeconds(1));

        _ = await _service.RunAsync(Config(Gate("first", timeoutSeconds: 60), Gate("second", timeoutSeconds: 3)), Root, deadline: TimeSpan.FromSeconds(10));

        Assert.Equal([TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(3)], _programs.Timeouts);
    }

    [Fact]
    public async Task AGateCutAtTheDeadlineIsReportedAsDeadlinePassedWithTheTimeItRan()
    {
        _programs.TimesOut("slow", TimeSpan.FromSeconds(2));

        GateReport report = await _service.RunAsync(Config(Gate("slow", timeoutSeconds: 60)), Root, deadline: TimeSpan.FromSeconds(2));

        GateResult result = Assert.Single(report.Gates);
        Assert.Equal(GateOutcome.DeadlinePassed, result.Outcome);
        Assert.Equal(2000, result.DurationMilliseconds);
    }

    [Fact]
    public async Task AGateOverItsOwnTimeoutIsReportedAsTimedOut()
    {
        _programs.TimesOut("slow", TimeSpan.FromSeconds(3));

        GateReport report = await _service.RunAsync(Config(Gate("slow", timeoutSeconds: 3)), Root);

        GateResult result = Assert.Single(report.Gates);
        Assert.Equal(GateOutcome.TimedOut, result.Outcome);
        Assert.Equal(3000, result.DurationMilliseconds);
        Assert.Equal(3, result.TimeoutSeconds);
    }

    [Fact]
    public async Task AGateItsOwnTimeoutStoppedWhileTheMachineSleptRecordsThatLimitAndTheWholeTimeItTook()
    {
        // run-06: dotnet-build's 300-second limit fired during a 272-second clamshell sleep. The process
        // timeout counts continuous time and fired; the monotonic clock the duration was read from paused,
        // reporting 46.9 seconds for a gate that had spent its whole limit.
        _programs.TimesOut(
            "build",
            awake: TimeSpan.FromMilliseconds(46_915),
            asleep: TimeSpan.FromMilliseconds(253_085));

        GateReport report = await _service.RunAsync(Config(Gate("build", timeoutSeconds: 300)), Root);
        GateResult result = Assert.Single(report.Gates);

        Assert.Equal(GateOutcome.TimedOut, result.Outcome);
        Assert.Equal(300, result.TimeoutSeconds);
        Assert.Equal(300_000, result.DurationMilliseconds);
    }

    [Fact]
    public async Task TheCouncilDeadlineCountsTheTimeTheMachineSpentAsleep()
    {
        _programs.Takes("first", TimeSpan.FromSeconds(10), asleep: TimeSpan.FromSeconds(600));

        GateReport report = await _service.RunAsync(
            Config(Gate("first"), Gate("second")), Root, deadline: TimeSpan.FromSeconds(300));

        Assert.Equal(GateOutcome.Completed, report.Gates[0].Outcome);
        Assert.Equal(GateOutcome.DeadlinePassed, report.Gates[1].Outcome);
    }

    [Fact]
    public async Task ARequiredPathIsResolvedAgainstTheRepositoryRoot()
    {
        ReviewGate gate = new("web", ["web"]) { RequiresPaths = ["dash/node_modules"] };

        GateReport missing = await _service.RunAsync(Config(gate), Root);
        _files.CreateDirectory("/repo/dash/node_modules");
        GateReport present = await _service.RunAsync(Config(gate), Root);

        Assert.Equal(GateOutcome.NotStarted, Assert.Single(missing.Gates).Outcome);
        Assert.Equal(GateOutcome.Completed, Assert.Single(present.Gates).Outcome);
    }

    [Fact]
    public async Task AGatesWorkingDirectoryIsResolvedAgainstTheRepositoryRoot()
    {
        _files.CreateDirectory("/repo/dash");

        _ = await _service.RunTaskGatesAsync(
            [new PlannedTaskGate("lint", true, 30, [], ["lint"], "dash")],
            Root,
            fix: false);

        Assert.Equal(["/repo/dash"], _programs.WorkingDirectories);
    }

    [Fact]
    public async Task ARelativeRepositoryRootIsResolvedAgainstTheProcessWorkingDirectory()
    {
        _files.CreateDirectory("/repo/dash");

        _ = await _service.RunTaskGatesAsync(
            [new PlannedTaskGate("lint", true, 30, [], ["lint"], "dash")],
            ".",
            fix: false);

        Assert.Equal(["/repo/dash"], _programs.WorkingDirectories);
    }

    [Fact]
    public async Task RunAsyncRecordsGateDurationWithoutBlocking()
    {
        _programs.Takes("build", TimeSpan.FromMilliseconds(1500));

        GateReport report = await _service.RunAsync(Config(Gate("build")), Root, cancellationToken: CancellationToken.None);

        Assert.Equal(1500, Assert.Single(report.Gates).DurationMilliseconds);
    }

    [Fact]
    public async Task RunAsyncCancelsStillRunningConcurrentGateWhenBlockingGateFails()
    {
        TaskCompletionSource<bool> concurrentStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool concurrentCancelled = false;

        _programs.OnProgram("slow-concurrent", async (request, token) =>
        {
            concurrentStarted.TrySetResult(true);
            TaskCompletionSource<bool> cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using CancellationTokenRegistration registration = token.Register(() =>
            {
                concurrentCancelled = true;
                cancelled.TrySetResult(true);
            });
            await cancelled.Task;
            token.ThrowIfCancellationRequested();
            return new ProcessRunResult(0, string.Empty, false);
        });
        _programs.OnProgram("failing", async (request, token) =>
        {
            await concurrentStarted.Task;
            return new ProcessRunResult(1, "failed", false);
        });

        ReviewGate concurrent = new("slow-concurrent", ["slow-concurrent"]) { Concurrent = true };
        ReviewGate failing = new("failing", ["failing"], Blocking: true);

        GateReport report = await _service.RunAsync(
            Config(concurrent, failing),
            Root,
            stopOnBlockingFailure: true,
            cancellationToken: CancellationToken.None);

        Assert.True(concurrentCancelled);
        GateResult only = Assert.Single(report.Gates);
        Assert.Equal("failing", only.Id);
        Assert.False(only.Passed);
    }

    [Fact]
    public async Task RunTaskGatesAsyncResolvesWorkingDirectoryAndRunsWithoutBlocking()
    {
        _files.CreateDirectory("/repo/dash");

        TaskGateRun run = await _service.RunTaskGatesAsync(
            [new PlannedTaskGate("lint", true, 30, [], ["lint"], "dash")],
            Root,
            fix: false,
            cancellationToken: CancellationToken.None);

        Assert.Equal(["/repo/dash"], _programs.WorkingDirectories);
        Assert.True(Assert.Single(run.Report.Gates).Passed);
    }

    [Fact]
    public async Task RunAsyncPropagatesCallerCancellation()
    {
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _service.RunAsync(Config(Gate("build")), Root, cancellationToken: cts.Token));
    }

    /// <summary>.NET looks for a relative program from the launching process's directory, so the runner passes the full path.</summary>
    [Theory]
    [InlineData("./check.sh", "web", "web/check.sh")]
    [InlineData("scripts/check.sh", null, "scripts/check.sh")]
    public async Task AProgramGivenAsARelativePathStartsFromTheGatesDirectory(string program, string? directory, string expected)
    {
        _files.CreateDirectory(Path.Combine(Root, "web"));

        await _service.RunAsync(Config(new ReviewGate("check", [program], WorkingDirectory: directory)), Root);

        Assert.Equal([Path.GetFullPath(Path.Combine(Root, expected))], _programs.Started);
    }

    /// <summary>A task gate's fix command is started the same way as its check, from the same directory.</summary>
    [Fact]
    public async Task ATaskGatesFixAndCheckBothStartARelativeProgramFromTheGatesDirectory()
    {
        string web = Path.Combine(Root, "web");
        _files.CreateDirectory(web);

        TaskGateRun run = await _service.RunTaskGatesAsync(
            [new PlannedTaskGate("style", true, 30, ["./fix.sh"], ["./check.sh"], "web")], Root, fix: true);

        Assert.Equal([Path.GetFullPath(Path.Combine(web, "fix.sh")), Path.GetFullPath(Path.Combine(web, "check.sh"))], _programs.Started);
        Assert.Equal(["/repo/web", "/repo/web"], _programs.WorkingDirectories);
        Assert.Empty(run.FixFailures);
    }

    [Theory]
    [InlineData("node")]
    [InlineData("/opt/check")]
    public async Task AProgramThatIsNotARelativePathStartsAsItsOwnProgram(string program)
    {
        _files.CreateDirectory(Path.Combine(Root, "web"));

        await _service.RunAsync(Config(new ReviewGate("check", [program], WorkingDirectory: "web")), Root);

        Assert.Equal([program.StartsWith('/') ? Path.GetFullPath(program) : program], _programs.Started);
    }

    /// <summary>A program no path can be made of is one that did not start, not the end of the run.</summary>
    [Fact]
    public async Task AProgramPathThatCannotBeResolvedIsReportedAsNotStarted()
    {
        GateReport report = await _service.RunAsync(Config(new ReviewGate("check", ["./a\0b"])), Root);

        Assert.Equal(GateOutcome.NotStarted, Assert.Single(report.Gates).Outcome);
        Assert.Empty(_programs.Started);
    }

    private static ReviewConfig Config(params ReviewGate[] gates) => new() { Gates = gates };

    private static ReviewGate Gate(string id, int timeoutSeconds = 900) => new(id, [id], TimeoutSeconds: timeoutSeconds);

    private sealed class RecordingPrograms(SleepingTimeProvider clock) : IProcessRunner
    {
        private readonly Dictionary<string, (TimeSpan Elapsed, bool TimeOut, TimeSpan Asleep)> _scripts = [];
        private readonly Dictionary<string, Func<ProcessRunRequest, CancellationToken, Task<ProcessRunResult>>> _handlers = [];

        public List<string> Started { get; } = [];

        public List<TimeSpan?> Timeouts { get; } = [];

        public List<string> WorkingDirectories { get; } = [];

        public void Takes(string program, TimeSpan elapsed, TimeSpan asleep = default) =>
            _scripts[program] = (elapsed, false, asleep);

        public void TimesOut(string program, TimeSpan awake, TimeSpan asleep = default) =>
            _scripts[program] = (awake, true, asleep);

        public void OnProgram(
            string program,
            Func<ProcessRunRequest, CancellationToken, Task<ProcessRunResult>> handler) =>
            _handlers[program] = handler;

        public Task<ProcessRunResult> RunAsync(
            ProcessRunRequest request,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            Started.Add(request.Program);
            Timeouts.Add(request.Timeout);
            WorkingDirectories.Add(request.WorkingDirectory ?? string.Empty);

            if (_handlers.TryGetValue(request.Program, out Func<ProcessRunRequest, CancellationToken, Task<ProcessRunResult>>? handler))
                return handler(request, cancellationToken);

            (TimeSpan elapsed, bool timeOut, TimeSpan asleep) = _scripts.GetValueOrDefault(request.Program);
            clock.Advance(elapsed);
            clock.Sleep(asleep);
            return Task.FromResult(new ProcessRunResult(0, string.Empty, timeOut));
        }

        public bool IsAlive(int processId) => false;

        public string? FindOnPath(string program) => null;
    }

    /// <summary>A clock whose monotonic timestamp pauses while the machine sleeps, as the real one does.</summary>
    private sealed class SleepingTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        private long _awakeTicks;

        public override DateTimeOffset GetUtcNow() => _now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _awakeTicks;

        /// <summary>Time the machine was awake: both clocks advance.</summary>
        public void Advance(TimeSpan awake)
        {
            _now += awake;
            _awakeTicks += awake.Ticks;
        }

        /// <summary>Time the machine was asleep: only the wall clock advances.</summary>
        public void Sleep(TimeSpan slept) => _now += slept;
    }

    private sealed class NoCoverage : ICoverageReportSource
    {
        public CoverageResult? ReadNewest(string workingDirectory, DateTime notBeforeUtc) => null;

        public IReadOnlyList<CoverageReport> ReadAll(string workingDirectory, DateTime notBeforeUtc) => [];

        public CoverageResult? ReadFile(string path) => null;
    }
}
