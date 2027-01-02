using System.Text.Json;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Contracts.Services;
using KyberDash.Core.Exceptions;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories;
using KyberDash.Domain;
using Moq;
using Xunit;
using static KyberDash.Application.Tests.Fakes.StoreSeed;

namespace KyberDash.Application.Tests;

/// <summary>A size is looked up only where the tool gave none, and a refresh changes only what its list changed.</summary>
public class ModelWindowServiceTests
{
    private const string KnownModel = "claude-known-1";
    private const string OtherModel = "claude-other-1";
    private static readonly DateTimeOffset Later = ModelWindowRepository.BundledAt.AddDays(1);

    [Fact]
    public void Projection_LooksUpOnlyWhereTheToolGaveNoSize_AndNeverForCopilot()
    {
        World world = new([Entry(KnownModel, 100_000)]);
        world.Write("silent", "claude-code", KnownModel);
        world.Write("reported", "claude-code", KnownModel, reported: 50_000);
        world.Write("copilot", "copilot-cli", KnownModel);
        world.Write("unlisted", "claude-code", "claude-not-listed-1");

        _ = world.Projection.ProjectAll();

        Assert.Equal(("catalog", 100_000L), world.WindowOf("silent"));
        Assert.Equal(("reported", 50_000L), world.WindowOf("reported"));
        Assert.Equal("default", world.WindowOf("copilot").Source);
        Assert.Equal("default", world.WindowOf("unlisted").Source);
    }

    [Fact]
    public void HarnessAnswer_SaysThatFullnessIsDerivedAndHowManySizesWereLookedUp()
    {
        World world = new([Entry(KnownModel, 100_000)]);
        world.Write("silent", "claude-code", KnownModel);
        world.Write("reported", "claude-code", KnownModel, reported: 50_000);
        // No turn of it gives token classes, so it shows no fullness and no size.
        world.Write("total-only", "claude-code", KnownModel, hasClasses: false);

        JsonElement harness = Assert.IsType<JsonElement>(world.Bridge.GetHarnessById("claude-code"));

        Assert.Equal(1, harness.GetProperty("lookedUpWindowSessions").GetInt32());
        Assert.Equal("derived", harness.GetProperty("measurability").GetProperty("context_pressure_median").GetString());
    }

    /// <summary>
    /// A session keeps what was worked out for it when a second tool starts to use its id. Like its fullness, its
    /// looked-up size then counts for the tool that wrote last.
    /// </summary>
    [Fact]
    public async Task SessionIdUsedByTwoTools_CountsAsLookedUpAndAsNotRebuilt()
    {
        World world = new([Entry(KnownModel, 100_000)]);
        world.Write("shared", "claude-code", KnownModel);
        _ = world.Projection.ProjectAll();
        world.Write("shared", "codex", "gpt-not-listed-1");
        _ = world.Projection.ProjectAll();
        world.Answer(new ModelWindowDownload([Entry(KnownModel, 400_000)]));

        JsonElement harness = Assert.IsType<JsonElement>(world.Bridge.GetHarnessById("codex"));
        (ModelWindowRefreshReport? report, _) = await world.Service.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, harness.GetProperty("lookedUpWindowSessions").GetInt32());
        Assert.Equal(1, harness.GetProperty("sessionCount").GetInt32());
        Assert.Equal(0, report?.DerivedRebuildCount);
        Assert.Equal(1, report?.NotRebuiltCount);
        Assert.Equal(("catalog", 100_000L), world.WindowOf("shared"));
    }

    [Fact]
    public async Task Refresh_StoresTheListAndRebuildsOnlySessionsWhoseSizeChanged()
    {
        World world = new([Entry(KnownModel, 100_000), Entry(OtherModel, 100_000)]);
        world.Write("grows", "claude-code", KnownModel);
        world.Write("stays", "claude-code", OtherModel);
        world.Write("reported", "claude-code", KnownModel, reported: 50_000);
        world.Write("unlisted", "claude-code", "claude-not-listed-1");
        _ = world.Projection.ProjectAll();
        world.Answer(new ModelWindowDownload([Entry(KnownModel, 400_000), Entry(OtherModel, 100_000)]));

        (ModelWindowRefreshReport? report, JobOutcome job) = await world.Service.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Equal("succeeded", job.Outcome);
        Assert.NotNull(report);
        Assert.Equal(2, report.RowCount);
        Assert.Equal(world.Now, report.LastRefreshAt);
        Assert.Equal(["litellm"], report.VendorsUpdated);
        Assert.Empty(report.VendorsFailed);
        Assert.Equal(1, report.DerivedRebuildCount);
        Assert.Equal([new UnknownModelWindow("claude-code", "claude-not-listed-1")], report.UnknownModels);
        Assert.Equal(("catalog", 400_000L), world.WindowOf("grows"));
        Assert.Equal(("catalog", 100_000L), world.WindowOf("stays"));
        Assert.Equal(("reported", 50_000L), world.WindowOf("reported"));
        Assert.Equal(0, report.NotRebuiltCount);
    }

    [Fact]
    public async Task Refresh_ThatLosesAModel_MakesItsSessionsUnknown()
    {
        World world = new([Entry(KnownModel, 100_000)]);
        world.Write("lost", "claude-code", KnownModel);
        _ = world.Projection.ProjectAll();
        world.Answer(new ModelWindowDownload([Entry(OtherModel, 100_000)]));

        (ModelWindowRefreshReport? report, _) = await world.Service.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, report?.DerivedRebuildCount);
        Assert.Equal([new UnknownModelWindow("claude-code", KnownModel)], report?.UnknownModels);
        Assert.Equal("default", world.WindowOf("lost").Source);
    }

    [Fact]
    public async Task Refresh_CountsTheSessionsThatKeepTheOldSize()
    {
        World world = new([Entry(KnownModel, 100_000)]);
        world.Write("broken", "claude-code", KnownModel);
        world.Write("whole", "claude-code", KnownModel);
        _ = world.Projection.ProjectAll();
        world.Unreadable = "broken";
        world.Answer(new ModelWindowDownload([Entry(KnownModel, 400_000)]));

        (ModelWindowRefreshReport? report, _) = await world.Service.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, report?.DerivedRebuildCount);
        Assert.Equal(1, report?.NotRebuiltCount);
        Assert.Equal(("catalog", 100_000L), world.WindowOf("broken"));
        world.Unreadable = null;
        _ = world.Projection.ProjectAll();
        Assert.Equal(("catalog", 400_000L), world.WindowOf("broken"));
    }

    /// <summary>The second tool has a session row of its own, so only its part of the session can be stored.</summary>
    [Fact]
    public async Task Refresh_CountsASessionRebuiltForOneOfItsTwoTools_AsNotRebuilt()
    {
        World world = new([Entry(KnownModel, 100_000)]);
        world.Write("shared", "claude-code", KnownModel);
        _ = world.Projection.ProjectAll();
        world.WriteSessionRow("codex:shared", "codex");
        world.Write("shared", "codex", "gpt-not-listed-1");
        _ = world.Projection.ProjectAll();
        world.Answer(new ModelWindowDownload([Entry(KnownModel, 400_000)]));

        (ModelWindowRefreshReport? report, _) = await world.Service.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Equal("default", world.WindowOf("codex:shared").Source);
        Assert.Equal(("catalog", 100_000L), world.WindowOf("shared"));
        Assert.Equal(0, report?.DerivedRebuildCount);
        Assert.Equal(1, report?.NotRebuiltCount);
    }

    [Theory]
    [InlineData(ModelWindowFetchFailure.Unreachable, "unreachable")]
    [InlineData(ModelWindowFetchFailure.TimedOut, "timed_out")]
    [InlineData(ModelWindowFetchFailure.TooLarge, "too_large")]
    [InlineData(ModelWindowFetchFailure.Unusable, "unusable")]
    public async Task Refresh_FailedDownload_LeavesTheStoredListAsItWas(ModelWindowFetchFailure failure, string reason)
    {
        World world = new([Entry(KnownModel, 100_000)]);
        world.Answer(new ModelWindowDownload(failure));

        (ModelWindowRefreshReport? report, _) = await world.Service.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(report);
        Assert.Empty(report.VendorsUpdated);
        Assert.Equal([new ModelWindowRefreshFailure("litellm", reason)], report.VendorsFailed);
        Assert.Equal(Later, report.LastRefreshAt);
        Assert.Equal(100_000, world.ModelWindows.Load().Lookup.SizeOf("claude-code", KnownModel));
        world.Jobs.Verify(static jobs => jobs.RunAlone(It.IsAny<Action>()), Times.Once);
    }

    [Fact]
    public async Task Refresh_DownloadWithoutRows_IsUnusable()
    {
        World world = new([Entry(KnownModel, 100_000)]);
        world.Answer(new ModelWindowDownload([]));

        (ModelWindowRefreshReport? report, _) = await world.Service.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Equal([new ModelWindowRefreshFailure("litellm", "unusable")], report?.VendorsFailed);
        Assert.Equal(100_000, world.ModelWindows.Load().Lookup.SizeOf("claude-code", KnownModel));
    }

    [Fact]
    public async Task Refresh_WhileAnotherJobRuns_DownloadsNothing()
    {
        World world = new([Entry(KnownModel, 100_000)]);
        world.Answer(new ModelWindowDownload([Entry(KnownModel, 400_000)]));
        world.Jobs.Setup(static jobs => jobs.RunAlone(It.IsAny<Action>())).Returns(new JobOutcome("busy"));

        (ModelWindowRefreshReport? report, JobOutcome job) = await world.Service.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Null(report);
        Assert.Equal("busy", job.Outcome);
        Assert.Equal(100_000, world.ModelWindows.Load().Lookup.SizeOf("claude-code", KnownModel));
        world.Source.Verify(static list => list.FetchAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Refresh_WhenAJobStartsDuringTheDownload_StoresNothing()
    {
        World world = new([Entry(KnownModel, 100_000)]);
        world.Answer(new ModelWindowDownload([Entry(KnownModel, 400_000)]));
        world.Jobs.SetupSequence(static jobs => jobs.RunAlone(It.IsAny<Action>()))
            .Returns(new JobOutcome("succeeded"))
            .Returns(new JobOutcome("busy"));

        (ModelWindowRefreshReport? report, JobOutcome job) = await world.Service.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Null(report);
        Assert.Equal("busy", job.Outcome);
        Assert.Equal(100_000, world.ModelWindows.Load().Lookup.SizeOf("claude-code", KnownModel));
    }

    [Fact]
    public async Task Refresh_StoppedRightAfterTheListIsStored_LeavesTheSessionsToTheNextPass()
    {
        World world = new([Entry(KnownModel, 100_000)]) { IsStoppedAfterSave = true };
        world.Write("first", "claude-code", KnownModel);
        _ = world.Projection.ProjectAll();
        world.Answer(new ModelWindowDownload([Entry(KnownModel, 400_000)]));

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => world.Service.RefreshAsync(TestContext.Current.CancellationToken));
        Assert.Equal(world.Now, world.Service.GetStatus().LastRefreshAt);
        Assert.Equal(("catalog", 100_000L), world.WindowOf("first"));
        _ = world.Projection.ProjectAll();

        Assert.Equal(("catalog", 400_000L), world.WindowOf("first"));
    }

    [Fact]
    public void RebuildSessions_KeepsTheSessionsThatWereAlreadyWaiting()
    {
        World world = new([Entry(KnownModel, 100_000)]);
        world.Write("first", "claude-code", KnownModel);
        world.Write("idle", "claude-code", KnownModel);
        _ = world.Projection.ProjectAll();
        world.Write("waiting", "claude-code", KnownModel);

        ProjectionPassReport pass = world.Projection.RebuildSessions(static queue => queue(["first"]));

        Assert.Equal(["first", "waiting"], pass.RebuiltKeys.Order(StringComparer.Ordinal));
    }

    private static ModelWindowEntry Entry(string model, int size) => new(model, "anthropic", size);

    /// <summary>The projection, the list and the refresh over one in-memory store.</summary>
    private sealed class World
    {
        private readonly InMemoryRelationalStore store = new();

        public World(IReadOnlyList<ModelWindowEntry> entries)
        {
            FakePricingRepository pricing = new();
            ModelWindows = new ModelWindowRepository(store);
            ModelWindows.Save(entries, Later);
            UnreadableSession reader = new(store, this);
            CanonSessionProjectorEngine projector = new(reader, store, store, pricing, new FakeTextTokenizer(), store, modelWindows: ModelWindows);
            CanonRollupsEngine rollups = new(store, store, store, pricing);
            Projection = new CanonProjectionService(store, store, store, projector, rollups);
            Bridge = new KyberBridgeEngine(store, store, store, pricing, projector, rollups);
            Jobs.Setup(static jobs => jobs.RunAlone(It.IsAny<Action>()))
                .Callback<Action>(static work => work())
                .Returns(new JobOutcome("succeeded"));
            Mock<TimeProvider> time = new();
            time.Setup(static clock => clock.GetUtcNow()).Returns(Now);
            Service = new ModelWindowService(new StoppingRepository(ModelWindows, this), Source.Object, store, Projection, Jobs.Object, time.Object);
        }

        public DateTimeOffset Now { get; } = Later.AddDays(1);

        public ModelWindowRepository ModelWindows { get; }

        public CanonProjectionService Projection { get; }

        public KyberBridgeEngine Bridge { get; }

        public ModelWindowService Service { get; }

        public Mock<IModelWindowSource> Source { get; } = new();

        public Mock<IJobSchedulerService> Jobs { get; } = new();

        /// <summary>Session whose records cannot be read, or <see langword="null"/>.</summary>
        public string? Unreadable { get; set; }

        /// <summary>Whether a refresh breaks off as soon as it has stored the new list.</summary>
        public bool IsStoppedAfterSave { get; init; }

        public void Answer(ModelWindowDownload download) =>
            Source.Setup(static list => list.FetchAsync(It.IsAny<CancellationToken>())).ReturnsAsync(download);

        public (string Source, long Size) WindowOf(string sessionKey)
        {
            StoredSessionProjection stored = Assert.IsType<StoredSessionProjection>(store.GetSessionProjection(sessionKey));
            Assert.NotNull(stored.Context);
            return (stored.Context.ContextLimitSource, stored.Context.ContextLimit);
        }

        public void Write(string sessionKey, string harness, string model, long? reported = null, bool hasClasses = true) =>
            WriteBatch(sessionKey, harness, [Turn(sessionKey, harness, model, reported, hasClasses)]);

        /// <summary>Stores a session that has no records.</summary>
        public void WriteSessionRow(string sessionKey, string harness) => WriteBatch(sessionKey, harness, []);

        private void WriteBatch(string sessionKey, string harness, IReadOnlyList<CollectedRecord> records) =>
            store.WriteBatch(new CollectedBatch(
                Source: new CollectedSource(harness, SourceKind.File, $"/{sessionKey}.jsonl"),
                Sessions: [new CollectedSession(sessionKey, harness, sessionKey, Workspace: null, Title: null, ReportedUsage: [])],
                Records: records,
                Problems: []));

        private static CollectedRecord Turn(string sessionKey, string harness, string model, long? reported, bool hasClasses) => new(
            RecordId: $"{sessionKey}-{harness}-turn",
            HarnessId: harness,
            Op: RecordOp.LlmInvoke,
            Kind: RecordKind.Client,
            Name: "llm.invoke",
            StartedAt: new DateTimeOffset(2027, 1, 1, 10, 0, 0, TimeSpan.Zero),
            Status: RecordStatus.Ok,
            SessionKey: sessionKey,
            ParentRecordId: null,
            TraceId: null,
            Model: model,
            EndedAt: null,
            ReportedDurationMs: 100,
            Tokens: hasClasses ? [new CollectedTokenCount(TokenClass.Input, 10_000), new CollectedTokenCount(TokenClass.Output, 10)] : [],
            ReportedCost: null,
            Parts: [TextPart(0, ContentBucket.ConversationHistory, "Refactor the login flow")],
            Tool: null,
            Agent: null,
            SkillsInvoked: [],
            AgentInstanceId: null,
            ToolDefinitions: [],
            Signals: new CollectedRecordSignals(ErrorMessage: null, EditFailures: null, CorrectionRule: null, DeclaredContextWindow: null)
            {
                ReportedContextWindow = CollectedContextWindow.From(reported, "field"),
            },
            ReportedInputTokens: 10_000);

        private sealed class StoppingRepository(IModelWindowRepository inner, World world) : IModelWindowRepository
        {
            public ModelWindowCatalog Load() => inner.Load();

            public void Save(IReadOnlyList<ModelWindowEntry> entries, DateTimeOffset retrievedAt)
            {
                inner.Save(entries, retrievedAt);
                if (world.IsStoppedAfterSave)
                    throw new InvalidOperationException("stopped");
            }
        }

        private sealed class UnreadableSession(IRelationalStoreReader inner, World world) : DelegatingRelationalStoreReader(inner)
        {
            public override IReadOnlyList<CollectedRecord> SessionRecordsForRebuild(string sessionKey) =>
                string.Equals(sessionKey, world.Unreadable, StringComparison.Ordinal)
                    ? throw new StoredDataException("unreadable")
                    : base.SessionRecordsForRebuild(sessionKey);
        }
    }
}
