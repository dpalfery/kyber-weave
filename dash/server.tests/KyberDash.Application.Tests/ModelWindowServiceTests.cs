using System.Text.Json;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Contracts.Services;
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

        JsonElement harness = Assert.IsType<JsonElement>(world.Bridge.GetHarnessById("claude-code"));

        Assert.Equal(1, harness.GetProperty("lookedUpWindowSessions").GetInt32());
        Assert.Equal("derived", harness.GetProperty("measurability").GetProperty("context_pressure_median").GetString());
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
        world.Collector.Verify(static collector => collector.PauseIngestion(), Times.Once);
        world.Collector.Verify(static collector => collector.ResumeIngestion(), Times.Once);
    }

    [Theory]
    [InlineData(ModelWindowFetchFailure.Unreachable, "unreachable")]
    [InlineData(ModelWindowFetchFailure.TimedOut, "timed_out")]
    [InlineData(ModelWindowFetchFailure.TooLarge, "too_large")]
    [InlineData(ModelWindowFetchFailure.Unusable, "unusable")]
    public async Task Refresh_FailedDownload_LeavesTheStoredListAsItWas(ModelWindowFetchFailure failure, string reason)
    {
        World world = new([Entry(KnownModel, 100_000)]);
        world.Answer(new ModelWindowDownload([], failure));

        (ModelWindowRefreshReport? report, _) = await world.Service.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(report);
        Assert.Empty(report.VendorsUpdated);
        Assert.Equal([new ModelWindowRefreshFailure("litellm", reason)], report.VendorsFailed);
        Assert.Equal(Later, report.LastRefreshAt);
        Assert.Equal(100_000, world.ModelWindows.Load().Lookup.SizeOf("claude-code", KnownModel));
        world.Jobs.Verify(static jobs => jobs.RunAlone(It.IsAny<Action>()), Times.Never);
    }

    [Fact]
    public async Task Refresh_WhileAnotherJobRuns_StoresNothing()
    {
        World world = new([Entry(KnownModel, 100_000)]);
        world.Answer(new ModelWindowDownload([Entry(KnownModel, 400_000)]));
        world.Jobs.Setup(static jobs => jobs.RunAlone(It.IsAny<Action>())).Returns(new JobOutcome("busy"));

        (ModelWindowRefreshReport? report, JobOutcome job) = await world.Service.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Null(report);
        Assert.Equal("busy", job.Outcome);
        Assert.Equal(100_000, world.ModelWindows.Load().Lookup.SizeOf("claude-code", KnownModel));
    }

    [Fact]
    public void RebuildSessions_KeepsTheSessionsThatWereAlreadyWaiting()
    {
        World world = new([Entry(KnownModel, 100_000)]);
        world.Write("first", "claude-code", KnownModel);
        world.Write("idle", "claude-code", KnownModel);
        _ = world.Projection.ProjectAll();
        world.Write("waiting", "claude-code", KnownModel);

        ProjectionPassReport pass = world.Projection.RebuildSessions(["first"]);

        Assert.Equal(["first", "waiting"], pass.RebuiltKeys.Order(StringComparer.Ordinal));
    }

    private static ModelWindowEntry Entry(string model, int size) => new(model, "anthropic", size);

    /// <summary>The projection, the list and the refresh over one in-memory store.</summary>
    private sealed class World : IModelUsageReader
    {
        private readonly InMemoryRelationalStore store = new();
        private readonly Mock<IModelWindowSource> source = new();
        private readonly List<(string Harness, string Model, string SessionKey)> silent = [];

        public World(IReadOnlyList<ModelWindowEntry> entries)
        {
            FakePricingRepository pricing = new();
            ModelWindows = new ModelWindowRepository(store);
            ModelWindows.Save(entries, Later);
            CanonSessionProjectorEngine projector = new(store, store, store, pricing, new FakeTextTokenizer(), store, modelWindows: ModelWindows);
            CanonRollupsEngine rollups = new(store, store, store, pricing);
            Projection = new CanonProjectionService(store, store, store, projector, rollups);
            Bridge = new KyberBridgeEngine(store, store, store, pricing, projector, rollups);
            Jobs.Setup(static jobs => jobs.RunAlone(It.IsAny<Action>()))
                .Callback<Action>(static work => work())
                .Returns(new JobOutcome("succeeded"));
            Mock<TimeProvider> time = new();
            time.Setup(static clock => clock.GetUtcNow()).Returns(Now);
            Service = new ModelWindowService(ModelWindows, source.Object, this, Projection, Jobs.Object, Collector.Object, time.Object);
        }

        public DateTimeOffset Now { get; } = Later.AddDays(1);

        public ModelWindowRepository ModelWindows { get; }

        public CanonProjectionService Projection { get; }

        public KyberBridgeEngine Bridge { get; }

        public ModelWindowService Service { get; }

        public Mock<IJobSchedulerService> Jobs { get; } = new();

        public Mock<IOtlpCollectorService> Collector { get; } = new();

        public void Answer(ModelWindowDownload download) =>
            source.Setup(static list => list.FetchAsync(It.IsAny<CancellationToken>())).ReturnsAsync(download);

        public IReadOnlyList<UnsizedModelUse> ListUnsizedModelUse() =>
            [.. silent.Select(static use => new UnsizedModelUse(use.Harness, use.Model, use.SessionKey))];

        public (string Source, long Size) WindowOf(string sessionKey)
        {
            StoredSessionProjection stored = Assert.IsType<StoredSessionProjection>(store.GetSessionProjection(sessionKey));
            Assert.NotNull(stored.Context);
            return (stored.Context.ContextLimitSource, stored.Context.ContextLimit);
        }

        public void Write(string sessionKey, string harness, string model, long? reported = null)
        {
            if (reported is null)
            {
                silent.Add((harness, model, sessionKey));
            }

            store.WriteBatch(new CollectedBatch(
                Source: new CollectedSource(harness, SourceKind.File, $"/{sessionKey}.jsonl"),
                Sessions: [new CollectedSession(sessionKey, harness, sessionKey, Workspace: null, Title: null, ReportedUsage: [])],
                Records: [Turn(sessionKey, harness, model, reported)],
                Problems: []));
        }

        private static CollectedRecord Turn(string sessionKey, string harness, string model, long? reported) => new(
            RecordId: $"{sessionKey}-turn",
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
            Tokens: [new CollectedTokenCount(TokenClass.Input, 10_000), new CollectedTokenCount(TokenClass.Output, 10)],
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
            });
    }
}
