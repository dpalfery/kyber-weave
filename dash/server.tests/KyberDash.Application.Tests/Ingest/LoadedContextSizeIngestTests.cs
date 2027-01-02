using System.Text.Json;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;
using KyberDash.Data.Tests.Collector;
using KyberDash.Domain;
using Xunit;

namespace KyberDash.Application.Tests.Ingest;

/// <summary>
/// A model call on LM Studio is stored with the size the model is loaded with. No other turn is asked about, because
/// a remote service can serve a model of the same name.
/// </summary>
public class LoadedContextSizeIngestTests
{
    private const string Model = "qwen-27b";
    private const string TurnId = "aabbccddeeff0011";
    private const string SentField = "opencode.model.context_limit";
    private static readonly DateTimeOffset Start = new(2026, 12, 30, 11, 0, 0, TimeSpan.Zero);
    private static readonly CollectedContextWindow Loaded = new(75_000, "lm-studio:test");

    /// <summary>The loaded size wins over a size the tool sent, and is stored with its own source.</summary>
    /// <param name="provider">Provider name from the OpenCode configuration.</param>
    /// <param name="sent">Size the tool sent, if any.</param>
    /// <param name="model">Model the span names; LM Studio is asked about it without the spaces around it.</param>
    [Theory]
    [InlineData("lmstudio", null, Model)]
    [InlineData("lm-studio", 1_000_000, Model)]
    [InlineData("LMStudio", 1_000_000, Model)]
    [InlineData(" LM-Studio ", 0, Model)]
    [InlineData("lmstudio", 1_000_000, $" {Model} ")]
    public void LocalTurn_StoresTheLoadedSize(string provider, int? sent, string model)
    {
        FakeLoadedModelSizes sizes = new(Loaded);

        InMemoryRelationalStore store = Ingest(sizes, Span(TurnId, provider, sent, model: model));

        Assert.Equal(Loaded, StoredSize(store, TurnId));
        Assert.Equal([(Model, Start.AddSeconds(1))], sizes.Asked);
    }

    /// <summary>A turn that is not a model call on a named LM Studio model keeps what the tool sent, and nothing is asked.</summary>
    /// <param name="provider">Value of the provider attribute.</param>
    /// <param name="kind">Kind the plugin gives the span.</param>
    /// <param name="model">Model the span names, if any.</param>
    /// <param name="expected">Size stored for the record.</param>
    [Theory]
    [InlineData("openrouter", "step", Model, 1_000_000L)]
    [InlineData(7, "step", Model, 1_000_000L)]
    [InlineData("lmstudio", "step", null, 1_000_000L)]
    [InlineData("lmstudio", "step", " ", 1_000_000L)]
    [InlineData("lmstudio", "tool", Model, null)]
    [InlineData("lmstudio", "request", Model, null)]
    public void OtherTurn_IsNeverAskedAbout(object provider, string kind, string? model, long? expected)
    {
        FakeLoadedModelSizes sizes = new(Loaded);

        InMemoryRelationalStore store = Ingest(sizes, Span(TurnId, provider, sent: 1_000_000, kind, model));

        Assert.Equal(CollectedContextWindow.From(expected, SentField), StoredSize(store, TurnId));
        Assert.Empty(sizes.Asked);
    }

    /// <summary>A server that is off, a model that is not loaded or a size that is not one leaves the turn as it was.</summary>
    /// <param name="answer">Size the server gives.</param>
    /// <param name="sent">Size the tool sent, if any.</param>
    [Theory]
    [InlineData(null, 1_000_000)]
    [InlineData(null, null)]
    [InlineData(0L, 1_000_000)]
    public void NoLoadedSize_KeepsWhatTheToolSent(long? answer, int? sent)
    {
        FakeLoadedModelSizes sizes = new(answer is long tokens ? new CollectedContextWindow(tokens, "lm-studio:test") : null);

        InMemoryRelationalStore store = Ingest(sizes, Span(TurnId, "lmstudio", sent));

        Assert.Equal(CollectedContextWindow.From(sent, SentField), StoredSize(store, TurnId));
        _ = Assert.Single(sizes.Asked);
    }

    /// <summary>In one batch only the local turn changes, also when both providers serve a model of the same name.</summary>
    [Fact]
    public void MixedBatch_ChangesOnlyTheLocalTurn()
    {
        const string remoteTurn = "aabbccddeeff0022";
        FakeLoadedModelSizes sizes = new(Loaded);

        InMemoryRelationalStore store = Ingest(
            sizes,
            Span(TurnId, "lmstudio", sent: 1_000_000),
            Span(remoteTurn, "openrouter", sent: 1_000_000));

        Assert.Equal(Loaded, StoredSize(store, TurnId));
        Assert.Equal(new CollectedContextWindow(1_000_000, SentField), StoredSize(store, remoteTurn));
        _ = Assert.Single(sizes.Asked);
    }

    /// <summary>The store keeps the first of two spans with one id, so the provider of the dropped one has no say.</summary>
    [Fact]
    public void DroppedDuplicate_DoesNotLendItsProvider()
    {
        FakeLoadedModelSizes sizes = new(Loaded);

        InMemoryRelationalStore store = Ingest(
            sizes,
            Span(TurnId, "openrouter", sent: 1_000_000),
            Span(TurnId, "lmstudio", sent: 1_000_000));

        Assert.Equal(new CollectedContextWindow(1_000_000, SentField), StoredSize(store, TurnId));
        Assert.Empty(sizes.Asked);
    }

    /// <summary>A turn without an end time is dated by its start.</summary>
    [Fact]
    public void TurnWithoutAnEnd_IsDatedByItsStart()
    {
        FakeLoadedModelSizes sizes = new(Loaded);

        _ = Ingest(sizes, Span(TurnId, "lmstudio", sent: null) with { DurationMs = 0 });

        Assert.Equal([(Model, Start)], sizes.Asked);
    }

    /// <summary>The entry point without a model server stores a local turn with the size the tool sent.</summary>
    [Fact]
    public void WithoutAModelServer_ALocalTurnKeepsWhatTheToolSent()
    {
        InMemoryRelationalStore store = new();

        _ = CanonIngestPipeline.IngestBatch([Span(TurnId, "lmstudio", sent: 1_000_000)], store, store);

        Assert.Equal(new CollectedContextWindow(1_000_000, SentField), StoredSize(store, TurnId));
    }

    /// <summary>Sizes are asked for before the first write, so a reader that breaks its promise leaves no half-written batch.</summary>
    [Fact]
    public void ReaderThatThrows_LeavesNothingHalfWritten()
    {
        InMemoryRelationalStore store = new();
        OtlpSpan unclaimed = Span("aabbccddeeff0033", "lmstudio", sent: null) with
        {
            Attributes = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["mystery.key"] = Json("value") },
            Resource = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["service.name"] = Json("mystery") },
        };

        _ = Assert.Throws<NotSupportedException>(() => Ingestion(store, new BrokenLoadedModelSizes()).IngestSpans([unclaimed, Span(TurnId, "lmstudio", sent: null)]));

        Assert.Equal(0, store.CountQuarantinedSpans());
        Assert.Null(store.RecordContentFree(TurnId));
    }

    private static InMemoryRelationalStore Ingest(ILoadedModelSizes sizes, params OtlpSpan[] spans)
    {
        InMemoryRelationalStore store = new();
        _ = Ingestion(store, sizes).IngestSpans(spans);
        return store;
    }

    private static TranscriptIngestionService Ingestion(InMemoryRelationalStore store, ILoadedModelSizes sizes) => new(
        store,
        store,
        store,
        new HarnessSourceRegistry(new InMemoryHarnessSqliteSource()),
        new InMemoryHarnessFileSystem(),
        "/home/synthetic",
        new ManualTimeProvider(Start),
        loadedModels: sizes);

    private static CollectedContextWindow? StoredSize(InMemoryRelationalStore store, string spanId)
    {
        CollectedRecord? stored = store.RecordContentFree(spanId);
        Assert.NotNull(stored);
        return stored.Signals?.ReportedContextWindow;
    }

    private static OtlpSpan Span(string spanId, object provider, int? sent, string kind = "step", string? model = Model)
    {
        Dictionary<string, JsonElement> attributes = new(StringComparer.Ordinal)
        {
            ["opencode.contract_version"] = Json("3"),
            ["opencode.span.kind"] = Json(kind),
            ["opencode.session.id"] = Json("sess-local"),
            ["opencode.usage.input"] = Json(10_000),
            ["opencode.usage.output"] = Json(60),
            ["opencode.model.provider"] = Json(provider),
        };
        if (model is not null)
        {
            attributes["opencode.model.id"] = Json(model);
        }

        if (sent is int size)
        {
            attributes[SentField] = Json(size);
        }

        return new OtlpSpan(
            TraceId: "0102030405060708090a0b0c0d0e0f10",
            SpanId: spanId,
            ParentSpanId: null,
            Name: "opencode." + kind,
            Kind: "client",
            StartTimeUnixNano: "1798628400000000000",
            EndTimeUnixNano: "1798628401000000000",
            Timestamp: "2026-12-30T11:00:00.000Z",
            DurationMs: 1000,
            Status: new OtlpStatus("ok"),
            Attributes: attributes,
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["service.name"] = Json("opencode") },
            Scope: new OtlpScope("opencode", "1.0.0"));
    }

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private sealed class FakeLoadedModelSizes(CollectedContextWindow? answer) : ILoadedModelSizes
    {
        public List<(string ModelId, DateTimeOffset UsedAt)> Asked { get; } = [];

        public CollectedContextWindow? Find(string modelId, DateTimeOffset usedAt)
        {
            Asked.Add((modelId, usedAt));
            return answer;
        }
    }

    private sealed class BrokenLoadedModelSizes : ILoadedModelSizes
    {
        public CollectedContextWindow? Find(string modelId, DateTimeOffset usedAt) => throw new NotSupportedException();
    }
}
