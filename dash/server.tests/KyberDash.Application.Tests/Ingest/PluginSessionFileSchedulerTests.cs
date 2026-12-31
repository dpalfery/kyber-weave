using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Services;
using KyberDash.Data.Collector;
using KyberDash.Domain;
using Moq;
using Xunit;

namespace KyberDash.Application.Tests.Ingest;

/// <summary>
/// Verifies the scheduler's plugin-captured counter pass and the folder-import switch over fakes:
/// <see cref="JobSchedulerService.TriggerRefresh"/> and
/// <see cref="JobSchedulerService.RunMaintenancePass"/> each run the counter pass once before
/// <see cref="ICanonProjectionService.ProjectAll"/>, the maintenance pass imports folder sources
/// only when <c>FolderImportScheduled</c> is set, and a paused host skips both file reads while
/// still purging and projecting.
/// </summary>
public class PluginSessionFileSchedulerTests
{
    private const string PluginSourceName = "kyberdash-factory-plugin";

    /// <summary>A manual refresh runs the counter pass once, before the projection pass.</summary>
    [Fact]
    public async Task TriggerRefresh_RunsTheCounterPassOnce_BeforeProjectAll()
    {
        SchedulerHarness harness = new();
        harness.SeedPluginCapture("sess-plug");
        harness.ClearStoreReadLog();

        JobOutcome outcome = harness.Jobs.TriggerRefresh();

        Assert.Equal("succeeded", outcome.Outcome);
        harness.CounterPassVerify(Times.Once(), ["sess-plug"]);
        Assert.Equal(["counters", "project", "delete old text"], harness.Events);
        Assert.Contains(nameof(InMemoryRelationalStore.SessionKeysWithRecordSource), harness.StoreReadLog);
    }

    /// <summary>The maintenance pass runs the counter pass once, before the projection pass.</summary>
    [Fact]
    public void MaintenancePass_RunsTheCounterPassOnce_BeforeProjectAll()
    {
        SchedulerHarness harness = new();
        harness.SeedPluginCapture("sess-plug");
        harness.ClearStoreReadLog();

        JobOutcome outcome = harness.Jobs.RunMaintenancePass();

        Assert.Equal("succeeded", outcome.Outcome);
        harness.CounterPassVerify(Times.Once(), ["sess-plug"]);
        Assert.Equal(["counters", "project", "delete old text"], harness.Events);
        Assert.Contains(nameof(InMemoryRelationalStore.SessionKeysWithRecordSource), harness.StoreReadLog);
    }

    /// <summary>The maintenance pass imports folder sources only when <c>FolderImportScheduled</c> is set.</summary>
    [Fact]
    public void MaintenancePass_ImportsFolderSources_OnlyWhenScheduled()
    {
        SchedulerHarness unscheduled = new();
        Assert.Equal("succeeded", unscheduled.Jobs.RunMaintenancePass().Outcome);
        unscheduled.Ingestion.Verify(
            service => service.RefreshHarnessSources(CanonRefreshEngine.DefaultHistoryWeeks),
            Times.Never);

        SchedulerHarness scheduled = new();
        scheduled.Settings.WriteBooleanSetting(SettingsService.FolderImportScheduledKey, true);

        Assert.Equal("succeeded", scheduled.Jobs.RunMaintenancePass().Outcome);
        scheduled.Ingestion.Verify(
            service => service.RefreshHarnessSources(CanonRefreshEngine.DefaultHistoryWeeks),
            Times.Once);
    }

    /// <summary>A paused maintenance pass reads no files but still purges and projects.</summary>
    [Fact]
    public void MaintenancePass_WhenPaused_SkipsBothFileReads_ButStillPurgesAndProjects()
    {
        SchedulerHarness harness = new();
        harness.SeedPluginCapture("sess-plug");
        harness.Settings.WriteBooleanSetting(SettingsService.JobsPausedKey, true);
        harness.Settings.WriteBooleanSetting(SettingsService.FolderImportScheduledKey, true);

        JobOutcome outcome = harness.Jobs.RunMaintenancePass();

        Assert.Equal("succeeded", outcome.Outcome);
        harness.Ingestion.Verify(
            service => service.RefreshHarnessSources(It.IsAny<int>()),
            Times.Never);
        harness.CounterPassVerify(Times.Never(), null);
        harness.Ingestion.Verify(service => service.PurgeExpiredContent(It.IsAny<DateTimeOffset>()), Times.Once);
        harness.Projection.Verify(projectionService => projectionService.ProjectAll(), Times.Once);
    }

    /// <summary>A pass whose projection fails deletes no text: the findings of its sessions may not be made yet.</summary>
    [Fact]
    public void MaintenancePass_WhenTheProjectionFails_DeletesNoText()
    {
        SchedulerHarness harness = new();
        harness.Projection.Setup(projectionService => projectionService.ProjectAll()).Throws(new InvalidOperationException("broken session"));

        JobOutcome outcome = harness.Jobs.RunMaintenancePass();

        Assert.Equal("failed", outcome.Outcome);
        harness.Ingestion.Verify(service => service.PurgeExpiredContent(It.IsAny<DateTimeOffset?>()), Times.Never);
    }

    /// <summary>An error of a kind nobody expected is recorded like any other, for the timer and for a pass someone asked for.</summary>
    [Fact]
    public void AnErrorOfAnyKind_IsRecordedAsTheReason()
    {
        SchedulerHarness harness = new();
        harness.Projection.Setup(projectionService => projectionService.ProjectAll()).Throws(new KeyNotFoundException("no such model"));

        Assert.Equal(new JobOutcome("failed", "no such model"), harness.Jobs.RunMaintenancePass());
        Assert.Equal("no such model", harness.Jobs.GetStatus().LastMaintenanceFailure);

        Assert.Equal(new JobOutcome("failed", "no such model"), harness.Jobs.TriggerRefresh());
        Assert.Equal("no such model", harness.Jobs.GetStatus().LastFailure);
    }

    /// <summary>The timer goes on after a pass that failed, and the next pass that works clears the reason.</summary>
    [Fact]
    public async Task TheTimer_GoesOnAfterAPassThatFailed()
    {
        SchedulerHarness harness = new();
        harness.Projection
            .SetupSequence(projectionService => projectionService.ProjectAll())
            .Throws(new KeyNotFoundException("no such model"))
            .Throws(new OperationCanceledException("gave up"))
            .Returns((new ProjectionPassReport(0, 0, 0, 0, [], []), []));

        List<string?> reasons = await RunTimerAsync(harness, ticks: 3);

        Assert.Equal(["no such model", "gave up", null], reasons);
    }

    /// <summary>The timer goes on when it cannot even begin, for example because the jobs lease cannot be asked for.</summary>
    [Fact]
    public async Task TheTimer_GoesOnWhenAPassCannotBegin()
    {
        SchedulerHarness harness = new();
        harness.ServerState.JobsLeaseFailure = new UnauthorizedAccessException("state directory is read-only");

        List<string?> reasons = await RunTimerAsync(harness, ticks: 2, afterFirst: () => harness.ServerState.JobsLeaseFailure = null);

        Assert.Equal(["state directory is read-only", null], reasons);
        Assert.Contains("project", harness.Events);
    }

    /// <summary>The status can be read, and names the cause, while the jobs lease cannot be asked for.</summary>
    [Fact]
    public void TheStatus_SaysWhyTheLeaseCannotBeTaken()
    {
        SchedulerHarness harness = new();
        harness.ServerState.JobsLeaseFailure = new UnauthorizedAccessException("state directory is read-only");

        JobHostStatus status = harness.Jobs.GetStatus();
        Assert.Equal(("failed", "state directory is read-only", false), (status.State, status.LastFailure, status.HostedElsewhere));

        harness.ServerState.JobsLeaseFailure = null;
        Assert.Equal(("idle", null), (harness.Jobs.GetStatus().State, harness.Jobs.GetStatus().LastFailure));
    }

    /// <summary>Runs the timer without waiting and returns the recorded reason after each of its passes.</summary>
    private static async Task<List<string?>> RunTimerAsync(SchedulerHarness harness, int ticks, Action? afterFirst = null)
    {
        List<string?> reasons = [];
        int waits = 0;
        await harness.Jobs.TimerLoopAsync(async _ =>
        {
            if (waits > 0)
            {
                reasons.Add(harness.Jobs.GetStatus().LastMaintenanceFailure);
            }

            if (waits == 1)
            {
                afterFirst?.Invoke();
            }

            if (waits++ == ticks)
            {
                await harness.Jobs.DisposeAsync();
            }
        });
        return reasons;
    }

    /// <summary>An import someone asks for, also from a terminal, ends with the deletion of old text.</summary>
    [Fact]
    public void ImportHistory_DeletesOldText_AfterTheProjection()
    {
        SchedulerHarness harness = new();

        JobOutcome outcome = harness.Jobs.TriggerImportHistory(1, null);

        Assert.Equal("succeeded", outcome.Outcome);
        Assert.Equal(["counters", "project", "delete old text"], harness.Events);
    }

    /// <summary>A refresh declined while paused calls neither file read.</summary>
    [Fact]
    public async Task Refresh_WhenPaused_Declines_AndCallsNeitherRead()
    {
        SchedulerHarness harness = new();
        harness.SeedPluginCapture("sess-plug");
        harness.Settings.WriteBooleanSetting(SettingsService.JobsPausedKey, true);

        JobOutcome outcome = harness.Jobs.TriggerRefresh();

        Assert.Equal("declined", outcome.Outcome);
        harness.Ingestion.Verify(
            service => service.RefreshHarnessSources(It.IsAny<int>()),
            Times.Never);
        harness.CounterPassVerify(Times.Never(), null);
    }

    /// <summary>A maintenance pass whose plugin-captured counter pass fails a unit is partial, never succeeded.</summary>
    [Fact]
    public void MaintenancePass_WhenThePluginPassFailsAUnit_ReportsPartial()
    {
        SchedulerHarness harness = new();
        harness.SeedPluginCapture("sess-plug");
        harness.PluginRows = [new RefreshSourceStatusRow("droid", "sess-plug.jsonl", "failed", 0, "unreadable")];

        JobOutcome outcome = harness.Jobs.RunMaintenancePass();

        Assert.Equal("partial", outcome.Outcome);
        Assert.Equal(1, outcome.FailedUnits);
        Assert.Equal(1, harness.Jobs.GetStatus().LastFailedUnits);
    }

    /// <summary>A manual refresh whose plugin-captured counter pass fails a unit is partial, never succeeded.</summary>
    [Fact]
    public async Task TriggerRefresh_WhenThePluginPassFailsAUnit_ReportsPartial()
    {
        SchedulerHarness harness = new();
        harness.SeedPluginCapture("sess-plug");
        harness.PluginRows = [new RefreshSourceStatusRow("droid", "sess-plug.jsonl", "failed", 0, "unreadable")];

        JobOutcome outcome = harness.Jobs.TriggerRefresh();

        Assert.Equal("partial", outcome.Outcome);
        Assert.Equal(1, outcome.FailedUnits);
        Assert.Equal(1, harness.Jobs.GetStatus().LastFailedUnits);
    }

    /// <summary>A unit that fails in both the folder import and the plugin pass of one maintenance pass counts once.</summary>
    [Fact]
    public void MaintenancePass_WhenTheSameUnitFailsInTwoReads_CountsItOnce()
    {
        SchedulerHarness harness = new();
        harness.SeedPluginCapture("sess-plug");
        harness.Settings.WriteBooleanSetting(SettingsService.FolderImportScheduledKey, true);
        harness.ImportRows = [new RefreshSourceStatusRow("droid", "sess-plug.jsonl", "failed", 0, "unreadable")];
        harness.PluginRows = [new RefreshSourceStatusRow("droid", "sess-plug.jsonl", "failed", 0, "unreadable")];

        JobOutcome outcome = harness.Jobs.RunMaintenancePass();

        Assert.Equal("partial", outcome.Outcome);
        Assert.Equal(1, outcome.FailedUnits);
    }

    /// <summary>
    /// The failed-unit count in the status describes the last pass that read sources: a later clean
    /// pass with no folder import replaces an earlier import's failures instead of leaving them stale.
    /// </summary>
    [Fact]
    public void MaintenancePass_AfterAFailedImport_ACleanPassWithoutImportClearsTheFailedUnits()
    {
        SchedulerHarness harness = new();
        harness.Settings.WriteBooleanSetting(SettingsService.FolderImportScheduledKey, true);
        harness.ImportRows = [new RefreshSourceStatusRow("droid", "sess-a.jsonl", "failed", 0, "unreadable")];
        Assert.Equal("partial", harness.Jobs.RunMaintenancePass().Outcome);
        Assert.Equal(1, harness.Jobs.GetStatus().LastFailedUnits);

        harness.Settings.WriteBooleanSetting(SettingsService.FolderImportScheduledKey, false);
        JobOutcome outcome = harness.Jobs.RunMaintenancePass();

        Assert.Equal("succeeded", outcome.Outcome);
        Assert.Equal(0, harness.Jobs.GetStatus().LastFailedUnits);
    }

    /// <summary>A paused pass reads no source, so it keeps the failed-unit count of the last pass that did.</summary>
    [Fact]
    public void MaintenancePass_WhenPaused_KeepsTheLastReadPassFailedUnits()
    {
        SchedulerHarness harness = new();
        harness.Settings.WriteBooleanSetting(SettingsService.FolderImportScheduledKey, true);
        harness.ImportRows = [new RefreshSourceStatusRow("droid", "sess-a.jsonl", "failed", 0, "unreadable")];
        Assert.Equal("partial", harness.Jobs.RunMaintenancePass().Outcome);

        harness.Settings.WriteBooleanSetting(SettingsService.JobsPausedKey, true);
        Assert.Equal("succeeded", harness.Jobs.RunMaintenancePass().Outcome);

        Assert.Equal(1, harness.Jobs.GetStatus().LastFailedUnits);
    }

    /// <summary>The fakes and mocks one scheduler test runs over, built once per test.</summary>
    private sealed class SchedulerHarness
    {
        public SchedulerHarness()
        {
            Store = new InMemoryRelationalStore();
            Settings = new FakeSettingsRepository();
            ServerState = new FakeServerStateRepository();
            Projection = new Mock<ICanonProjectionService>();
            Ingestion = new Mock<ITranscriptIngestionService>();
            Ingestion
                .Setup(service => service.RefreshHarnessSources(It.IsAny<int>()))
                .Returns(() => Report(ImportRows));
            Events = [];
            IReadOnlyCollection<string>? capturedKeys = null;
            Projection
                .Setup(projectionService => projectionService.ProjectAll())
                .Callback(() => Events.Add("project"));
            Ingestion
                .Setup(service => service.PurgeExpiredContent(It.IsAny<DateTimeOffset?>()))
                .Callback(() => Events.Add("delete old text"));
            Ingestion
                .Setup(service => service.RefreshPluginSessionFiles("droid", It.IsAny<IReadOnlyCollection<string>>()))
                .Callback((string harnessId, IReadOnlyCollection<string> sessionKeys) =>
                {
                    _ = harnessId;
                    capturedKeys = sessionKeys;
                    Events.Add("counters");
                })
                .Returns(() => Report(PluginRows));
            CapturedKeys = () => capturedKeys;
            Jobs = new JobSchedulerService(
                Store,
                Store,
                Projection.Object,
                Ingestion.Object,
                Settings,
                ServerState,
                new DashOptions { StateDirectory = ServerState.DefaultStateDirectory });
        }

        public InMemoryRelationalStore Store { get; }

        /// <summary>The rows the folder import reports; empty for a clean import.</summary>
        public IReadOnlyList<RefreshSourceStatusRow> ImportRows { get; set; } = [];

        /// <summary>The rows the plugin-captured counter pass reports; empty for a clean pass.</summary>
        public IReadOnlyList<RefreshSourceStatusRow> PluginRows { get; set; } = [];

        public FakeSettingsRepository Settings { get; }

        public FakeServerStateRepository ServerState { get; }

        public Mock<ICanonProjectionService> Projection { get; }

        public Mock<ITranscriptIngestionService> Ingestion { get; }

        public JobSchedulerService Jobs { get; }

        public List<string> Events { get; }

        private Func<IReadOnlyCollection<string>?> CapturedKeys { get; }

        public void SeedPluginCapture(string sessionKey) =>
            Store.WriteBatch(new CollectedBatch(
                Source: new CollectedSource("droid", SourceKind.Otlp, PluginSourceName),
                Sessions: [new CollectedSession(sessionKey, "droid", sessionKey, Workspace: null, Title: null, ReportedUsage: [])],
                Records: [PluginTurn(sessionKey)],
                Problems: []));

        public void ClearStoreReadLog() => Store.ClearReadLog();

        public IReadOnlyList<string> StoreReadLog => Store.ReadLog;

        /// <summary>Verifies the counter pass ran the expected number of times with the expected candidate keys.</summary>
        /// <param name="times">How often <c>RefreshPluginSessionFiles</c> must have run.</param>
        /// <param name="expectedKeys">The candidate keys of the one expected call, or <see langword="null"/> to skip that check.</param>
        public void CounterPassVerify(Times times, IReadOnlyCollection<string>? expectedKeys)
        {
            Ingestion.Verify(
                service => service.RefreshPluginSessionFiles("droid", It.IsAny<IReadOnlyCollection<string>>()),
                times);
            if (expectedKeys is not null)
            {
                Assert.Equal(expectedKeys, CapturedKeys());
            }
        }

        private static RefreshReport Report(IReadOnlyList<RefreshSourceStatusRow> rows) => new(
            RunId: string.Empty,
            HistoryWeeks: 0,
            CommandStartedAt: string.Empty,
            Rows: rows,
            Sessions: 0,
            Runs: 0,
            Executions: 0,
            Rollups: 0,
            ExitCode: rows.Any(static row => row.Status == "failed") ? 1 : 0);

        private static CollectedRecord PluginTurn(string sessionKey) => new(
            RecordId: $"plugin-{sessionKey}",
            HarnessId: "droid",
            Op: RecordOp.LlmInvoke,
            Kind: RecordKind.Internal,
            Name: "factory.turn",
            StartedAt: new DateTimeOffset(2026, 11, 19, 11, 59, 0, TimeSpan.Zero),
            Status: RecordStatus.Ok,
            SessionKey: sessionKey,
            ParentRecordId: null,
            TraceId: null,
            Model: null,
            EndedAt: null,
            ReportedDurationMs: null,
            Tokens: [],
            ReportedCost: null,
            Parts: [],
            Tool: null,
            Agent: null,
            SkillsInvoked: [],
            AgentInstanceId: null,
            ToolDefinitions: [],
            Signals: new CollectedRecordSignals(null, null, null, null));
    }
}
