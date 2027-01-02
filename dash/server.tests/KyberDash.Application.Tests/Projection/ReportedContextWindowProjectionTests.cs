using System.Text.Json;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;
using KyberDash.Data.Tests.Collector;
using KyberDash.Domain;
using Xunit;
using static KyberDash.Application.Tests.Fakes.StoreSeed;
using static KyberDash.Application.Tests.Projection.ProjectionTurns;

namespace KyberDash.Application.Tests.Projection;

/// <summary>
/// Verifies that fullness compares each turn with the context size its own tool reported for that turn,
/// in the turn chart, the latest-turn report and the compaction warning.
/// </summary>
public class ReportedContextWindowProjectionTests
{
    private const string SessionKey = "sess-window";
    private const long SmallWindow = 200_000;
    private const long LargeWindow = 1_000_000;
    private const string SmallModel = "claude-sonnet-4-6";
    private const string LargeModel = "claude-opus-4-8";

    /// <summary>
    /// A session that moves from a large window to a small one divides each turn by its own size, shows the
    /// size of its fullest turn, and warns about that turn even though another turn holds more tokens.
    /// </summary>
    [Fact]
    public void TwoSizesInOneSession_EachTurnUsesItsOwn_AndTheSessionShowsTheFullestTurn()
    {
        InMemoryRelationalStore store = new();
        WriteSession(
            store,
            SessionKey,
            [
                SizedTurn("turn-large", 0, 300_000, LargeModel, LargeWindow),
                SizedTurn("turn-small", 1, 180_000, SmallModel, SmallWindow),
            ]);

        StoredSessionContext context = Project(store);

        Assert.Equal(SmallWindow, context.ContextLimit);
        Assert.Equal("reported", context.ContextLimitSource);
        Assert.Equal([0.3, 0.9], context.Turns.Select(static turn => turn.Pressure));
        Assert.Equal([700_000L, 20_000L], context.Turns.Select(static turn => turn.Headroom));

        StoredFinding hazard = Assert.Single(
            ((IProjectionStore)store).ListFindings(sessionId: SessionKey),
            static finding => finding.DetectorId == "compaction-hazard");
        Assert.Equal(new StoredCompactionHazard(SmallWindow, "reported"), hazard.CompactionHazard);
        Assert.Equal(["turn-large", "turn-small"], hazard.EvidenceLinks.Select(static link => link.SpanId));
        Assert.Contains("(30% capacity)", hazard.EvidenceLinks[0].Description, StringComparison.Ordinal);
        Assert.Contains("(90% capacity)", hazard.EvidenceLinks[1].Description, StringComparison.Ordinal);
    }

    /// <summary>A turn with no size of its own takes the one its model reported elsewhere in the session.</summary>
    [Fact]
    public void TurnWithoutASize_TakesTheSizeReportedForItsModel()
    {
        InMemoryRelationalStore store = new();
        WriteSession(
            store,
            SessionKey,
            [
                SizedTurn("turn-1", 0, 100_000, LargeModel, LargeWindow),
                SizedTurn("turn-2", 1, 150_000, LargeModel, window: null),
                SizedTurn("turn-3", 2, 120_000, SmallModel, SmallWindow),
            ]);

        StoredSessionContext context = Project(store);

        Assert.Equal([0.1, 0.15, 0.6], context.Turns.Select(static turn => turn.Pressure));
    }

    /// <summary>A model that reported two sizes gives none to its silent turn, which then uses the session's.</summary>
    [Fact]
    public void TurnWithoutASize_OfAModelThatReportedTwo_UsesTheSessionsSize()
    {
        InMemoryRelationalStore store = new();
        WriteSession(
            store,
            SessionKey,
            [
                SizedTurn("turn-1", 0, 100_000, LargeModel, LargeWindow),
                SizedTurn("turn-2", 1, 150_000, LargeModel, window: null),
                SizedTurn("turn-3", 2, 100_000, LargeModel, 500_000),
                SizedTurn("turn-4", 3, 160_000, SmallModel, SmallWindow),
            ]);

        StoredSessionContext context = Project(store);

        Assert.Equal(SmallWindow, context.ContextLimit);
        Assert.Equal([0.1, 0.75, 0.2, 0.8], context.Turns.Select(static turn => turn.Pressure));
    }

    /// <summary>The latest-turn report pairs the turn's fullness with the size that turn was measured against.</summary>
    [Fact]
    public void LatestTurnReport_ShowsTheSizeOfThatTurn()
    {
        InMemoryRelationalStore store = new();
        WriteSession(
            store,
            SessionKey,
            [
                SizedTurn("turn-small", 0, 180_000, SmallModel, SmallWindow),
                SizedTurn("turn-large", 1, 300_000, LargeModel, LargeWindow),
            ]);
        Project(store);

        JsonElement latestTurn = NewBridge(store).GetReport(null, null, null, 50, 7)
            .GetProperty("latestSession").GetProperty("latestTurn");

        Assert.Equal(0.3, latestTurn.GetProperty("pressure").GetProperty("value").GetDouble());
        Assert.Equal(LargeWindow, latestTurn.GetProperty("contextWindow").GetProperty("value").GetInt64());
    }

    /// <summary>
    /// A turn seen by telemetry, which names no size, and by the tool's own file, which does, keeps the
    /// file's size on the one turn that remains.
    /// </summary>
    [Fact]
    public void FileCopyOfATelemetryTurn_GivesItItsSize()
    {
        StoredSessionContext context = ProjectTwins(
            SizedTurn("otlp-1", 0, 100_000, LargeModel, window: null),
            SizedTurn("synth:file-1", 0, 100_000, LargeModel, LargeWindow));

        Assert.Equal(0.1, Assert.Single(context.Turns).Pressure);
        Assert.Equal(LargeWindow, context.ContextLimit);
        Assert.Equal("reported", context.ContextLimitSource);
    }

    /// <summary>A telemetry turn that has a size of its own keeps it when its file copy names another.</summary>
    [Fact]
    public void FileCopyWithAnotherSize_LeavesTheTelemetryTurnsOwn()
    {
        StoredSessionContext context = ProjectTwins(
            SizedTurn("otlp-1", 0, 100_000, LargeModel, SmallWindow),
            SizedTurn("synth:file-1", 0, 100_000, LargeModel, LargeWindow));

        Assert.Equal(0.5, Assert.Single(context.Turns).Pressure);
        Assert.Equal(SmallWindow, context.ContextLimit);
    }

    /// <summary>A declared size held only by the file copy reaches the turn that remains.</summary>
    [Fact]
    public void FileCopyOfATelemetryTurn_GivesItItsDeclaredSize()
    {
        CollectedRecord file = SizedTurn("synth:file-1", 0, 100_000, LargeModel, window: null);

        StoredSessionContext context = ProjectTwins(
            SizedTurn("otlp-1", 0, 100_000, LargeModel, window: null),
            file with { Signals = file.Signals with { DeclaredContextWindow = LargeWindow } });

        Assert.Equal(LargeWindow, context.ContextLimit);
        Assert.Equal("declared", context.ContextLimitSource);
    }

    /// <summary>
    /// The kept turn's own usable size wins whatever attribute holds it, and an unusable one does not block
    /// its copy's.
    /// </summary>
    /// <param name="keptKey">Attribute the kept turn holds.</param>
    /// <param name="keptSize">Size under that attribute.</param>
    /// <param name="expected">Size the kept turn ends with.</param>
    [Theory]
    [InlineData("gen_ai.request.max_context_tokens", 200_000, 200_000)]
    [InlineData(CanonPricing.ReportedContextLimitKey, 0, 1_000_000)]
    public void WithDonorSkills_FillsOnlyAMissingSize(string keptKey, long keptSize, long expected)
    {
        CanonicalRecord keeper = CanonRecordHydration.Hydrate(SizedTurn("otlp-1", 0, 100_000, LargeModel, window: null));
        keeper = keeper with { Raw = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { [keptKey] = JsonSerializer.SerializeToElement(keptSize) } };
        CanonicalRecord donor = CanonRecordHydration.Hydrate(SizedTurn("synth:file-1", 0, 100_000, LargeModel, LargeWindow));

        Assert.Equal(expected, CanonPricing.ReportedSizeOf(TwinDeduplicator.WithDonorSkills(keeper, donor)));
    }

    /// <summary>
    /// A size sent by telemetry reaches the session's fullness through the same path a live run takes: span,
    /// ingest, store, projection.
    /// </summary>
    [Theory]
    [InlineData("github.copilot", "copilot_chat.request.max_prompt_tokens")]
    [InlineData("opencode", "opencode.model.context_limit")]
    public void SizeSentByTelemetry_ReachesTheSessionsFullness(string serviceName, string sizeField)
    {
        InMemoryRelationalStore store = new();
        Dictionary<string, JsonElement> attributes = string.Equals(serviceName, "opencode", StringComparison.Ordinal)
            ? OpenCodeStep()
            : new(StringComparer.Ordinal)
            {
                ["gen_ai.operation.name"] = JsonSerializer.SerializeToElement("chat"),
                ["gen_ai.request.model"] = JsonSerializer.SerializeToElement(LargeModel),
                ["copilot_chat.chat_session_id"] = JsonSerializer.SerializeToElement(SessionKey),
                ["gen_ai.usage.input_tokens"] = JsonSerializer.SerializeToElement(100_000),
                ["gen_ai.usage.output_tokens"] = JsonSerializer.SerializeToElement(60),
                ["gen_ai.system_instructions"] = JsonSerializer.SerializeToElement("Be concise."),
            };
        attributes[sizeField] = JsonSerializer.SerializeToElement(LargeWindow);

        Assert.Equal(new IngestOutcome(1, 0, 0), CanonIngestPipeline.IngestBatch([TelemetrySpan(serviceName, attributes)], store, store));
        StoredSessionContext context = Project(store);

        Assert.Equal(0.1, Assert.Single(context.Turns).Pressure);
        Assert.Equal(LargeWindow, context.ContextLimit);
        Assert.Equal("reported", context.ContextLimitSource);
    }

    /// <summary>
    /// A turn on a local LM Studio model takes the size the model was loaded with, also over the size the tool sent.
    /// A turn of another provider never asks, even when the model has the same name.
    /// </summary>
    [Theory]
    [InlineData("lmstudio", null, 0.5, "reported")]
    [InlineData("lm-studio", 1_000_000, 0.5, "reported")]
    [InlineData("openrouter", 1_000_000, 0.1, "reported")]
    [InlineData("openrouter", null, 0.5, "default")]
    public void LocalModelTurn_TakesTheSizeTheModelWasLoadedWith(string provider, int? sent, double pressure, string source)
    {
        InMemoryRelationalStore store = new();
        FakeLoadedModelSizes loaded = new(new CollectedContextWindow(SmallWindow, "lm-studio:test"));
        Dictionary<string, JsonElement> attributes = OpenCodeStep();
        attributes["opencode.model.id"] = JsonSerializer.SerializeToElement("qwen-27b");
        attributes["opencode.model.provider"] = JsonSerializer.SerializeToElement(provider);
        if (sent is int size)
        {
            attributes["opencode.model.context_limit"] = JsonSerializer.SerializeToElement(size);
        }

        TranscriptIngestionService ingestion = new(
            store,
            store,
            store,
            new HarnessSourceRegistry(new InMemoryHarnessSqliteSource()),
            new InMemoryHarnessFileSystem(),
            "/home/synthetic",
            new ManualTimeProvider(TurnBase),
            loadedModels: loaded);

        Assert.Equal(new IngestOutcome(1, 0, 0), ingestion.IngestSpans([TelemetrySpan("opencode", attributes)]));
        StoredSessionContext context = Project(store);

        Assert.Equal(pressure, Assert.Single(context.Turns).Pressure);
        Assert.Equal(source, context.ContextLimitSource);
        Assert.Equal(
            provider.StartsWith("lm", StringComparison.Ordinal) ? [("qwen-27b", new DateTimeOffset(2026, 12, 30, 11, 0, 1, TimeSpan.Zero))] : [],
            loaded.Asked);
    }

    private sealed class FakeLoadedModelSizes(CollectedContextWindow? answer) : ILoadedModelSizes
    {
        public List<(string ModelId, DateTimeOffset UsedAt)> Asked { get; } = [];

        public CollectedContextWindow? Find(string modelId, DateTimeOffset usedAt)
        {
            Asked.Add((modelId, usedAt));
            return answer;
        }
    }

    private static Dictionary<string, JsonElement> OpenCodeStep() => new(StringComparer.Ordinal)
    {
        ["opencode.contract_version"] = JsonSerializer.SerializeToElement("3"),
        ["opencode.span.kind"] = JsonSerializer.SerializeToElement("step"),
        ["opencode.session.id"] = JsonSerializer.SerializeToElement(SessionKey),
        ["opencode.usage.input"] = JsonSerializer.SerializeToElement(100_000),
        ["opencode.usage.output"] = JsonSerializer.SerializeToElement(60),
        ["opencode.prompt.text"] = JsonSerializer.SerializeToElement("Refactor the login flow"),
    };

    private static OtlpSpan TelemetrySpan(string serviceName, Dictionary<string, JsonElement> attributes) => new(
        TraceId: "0102030405060708090a0b0c0d0e0f10",
        SpanId: "aabbccddeeff0011",
        ParentSpanId: null,
        Name: "chat",
        Kind: "client",
        StartTimeUnixNano: "1798628400000000000",
        EndTimeUnixNano: "1798628401000000000",
        Timestamp: "2026-12-30T11:00:00.000Z",
        DurationMs: 1000,
        Status: new OtlpStatus("ok"),
        Attributes: attributes,
        Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["service.name"] = JsonSerializer.SerializeToElement(serviceName) },
        Scope: new OtlpScope(serviceName, "1.0.0"));

    private static CollectedRecord SizedTurn(string spanId, int minute, long inputTokens, string model, long? window)
    {
        CollectedRecord turn = Turn(
            spanId,
            SessionKey,
            minute,
            inputTokens: inputTokens,
            outputTokens: 60,
            model: model,
            parts: [TextPart(0, ContentBucket.ConversationHistory, "Refactor the login flow")]);
        return turn with { Signals = turn.Signals with { ReportedContextWindow = CollectedContextWindow.From(window, "contextWindow") } };
    }

    private static StoredSessionContext ProjectTwins(CollectedRecord telemetry, CollectedRecord file)
    {
        InMemoryRelationalStore store = new();
        WriteSession(store, SessionKey, [telemetry with { ResponseId = "msg_1", RequestId = "req_1" }]);
        store.WriteBatch(new CollectedBatch(
            Source: new CollectedSource("claude-code", SourceKind.File, "/transcript.jsonl"),
            Sessions: [new CollectedSession(SessionKey, "claude-code", SessionKey, Workspace: null, Title: null, ReportedUsage: [])],
            Records: [file with { ResponseId = "msg_1", RequestId = "req_1" }],
            Problems: []));
        return Project(store);
    }

    private static StoredSessionContext Project(InMemoryRelationalStore store)
    {
        NewProjector(store).ProjectIncremental();
        return ((IProjectionStore)store).GetSessionProjection(SessionKey)!.Context!;
    }

    private static CanonSessionProjectorEngine NewProjector(InMemoryRelationalStore store) =>
        new(store, store, store, new FakePricingRepository(), new FakeTextTokenizer(), store);

    private static KyberBridgeEngine NewBridge(InMemoryRelationalStore store) =>
        new(
            store,
            store,
            store,
            new FakePricingRepository(),
            NewProjector(store),
            new CanonRollupsEngine(store, store, store, new FakePricingRepository()),
            clock: static () => TurnBase.AddHours(1),
            instanceId: "test-instance");
}
