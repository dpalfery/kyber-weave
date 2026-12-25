using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Contracts.Services;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;
using KyberDash.Data.Harnesses.Otlp;
using KyberDash.Domain;
using Xunit;

namespace KyberDash.Application.Tests.Otlp;

/// <summary>
/// Collector-level tests of Claude Code request-body correlation: JSON in over the OTLP admission path,
/// the in-memory store and a hand-moved clock, whichever of the body and its call arrives first.
/// </summary>
public sealed class ClaudeRequestBodyCollectorTests : IDisposable
{
    private const string Session = "00000000-0000-4000-8000-0000000000d1";
    private const string Trace = "5a1e0000000000000000000000000001";
    private const string Service = "claude-code-desktop";
    private static readonly DateTimeOffset T0 = new(2026, 10, 19, 12, 0, 0, TimeSpan.Zero);

    private readonly InMemoryRelationalStore store = new();
    private readonly ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 9, 0, 0, TimeSpan.Zero));
    private readonly OtlpCollectorService collector;

    /// <summary>Creates a collector over a fresh in-memory store.</summary>
    public ClaudeRequestBodyCollectorTests()
    {
        TranscriptIngestionService ingestion = new(store, store, new HarnessSourceRegistry(HarnessSourceRegistry.CreateSqliteSource(Path.Combine(Path.GetPathRoot(Environment.CurrentDirectory) ?? "/", "kyberdash-di-test-state"))), new FakeHarnessFileSystem(), Path.Combine(Path.GetPathRoot(Environment.CurrentDirectory) ?? "/", "kyberdash-di-test-home"), clock);
        collector = new OtlpCollectorService(store, store, new BoundedIngestWriter(ingestion: ingestion, time: clock, requestContent: store), new DashOptions(), clock);
    }

    /// <summary>Releases the collector's handles.</summary>
    public void Dispose() => collector.Dispose();

    /// <summary>A body that arrives before its call's span attaches when the span is exported.</summary>
    [Fact]
    public void BodyBeforeItsCall_AttachesWhenTheSpanArrives()
    {
        Send(Logs(Body("log-1", T0.AddMilliseconds(2), "system A")));
        Assert.Empty(store.TurnContentParts(Session, spanId: SpanId(1), full: true));

        Send(Traces(Call(1, T0, 5000)));

        Assert.Equal(["system A"], Texts(1));
        Assert.Equal(1200L, store.TokenCounts(SpanId(1)).Single(static c => c.TokenClass == TokenClass.Input).Count);
    }

    /// <summary>A body that arrives after its call attaches to it.</summary>
    [Fact]
    public void BodyAfterItsCall_Attaches()
    {
        Send(Traces(Call(1, T0, 5000)));

        Send(Logs(Body("log-1", T0.AddMilliseconds(2), "system A")));

        Assert.Equal(["system A"], Texts(1));
    }

    /// <summary>A body and its call in the same flush attach.</summary>
    [Fact]
    public void BodyAndCallInTheSameFlush_Attach()
    {
        _ = collector.AdmitLogs(Encode(Logs(Body("log-1", T0.AddMilliseconds(2), "system A"))), "application/json");
        _ = collector.AdmitTraces(Encode(Traces(Call(1, T0, 5000))), "application/json");

        _ = collector.FlushPending();

        Assert.Equal(["system A"], Texts(1));
    }

    /// <summary>Two calls start within the window; the wrong call's span arrives first and each call still ends with its own body.</summary>
    [Fact]
    public void OverlappingCalls_EachEndWithTheirOwnBody()
    {
        Send(Logs(Body("log-a", T0.AddMilliseconds(2), "body A"), Body("log-b", T0.AddMilliseconds(1002), "body B")));

        Send(Traces(Call(2, T0.AddSeconds(1), 5000)));
        Assert.Equal(["body B"], Texts(2));

        Send(Traces(Call(1, T0, 5000)));

        Assert.Equal(["body A"], Texts(1));
        Assert.Equal(["body B"], Texts(2));
    }

    /// <summary>A repeated export of the call's span, within the holding period, does not lose the body.</summary>
    [Fact]
    public void RepeatedSpanExport_KeepsTheBody()
    {
        Send(Logs(Body("log-1", T0.AddMilliseconds(2), "system A")));
        Send(Traces(Call(1, T0, 5000)));

        Send(Traces(Call(1, T0, 5000)));

        Assert.Equal(["system A"], Texts(1));
    }

    /// <summary>A body whose call never arrives expires on the holding clock and warns, whatever its log time says.</summary>
    [Fact]
    public void BodyWithNoCall_ExpiresAfterTheHoldingTimeWithAWarning()
    {
        Send(Logs(Body("log-1", T0, "never matched")));
        clock.Advance(TimeSpan.FromMinutes(16));

        Send(Traces(Call(9, T0.AddHours(3), 1000)));

        StoredIngestProblem problem = Assert.Single(store.ListIngestProblems());
        Assert.Equal(OtlpLogMapper.ClaudeRequestBodyUnusableCode, problem.Problem.Code);
        Assert.DoesNotContain("never matched", problem.Problem.Message, StringComparison.Ordinal);
    }

    private static string SpanId(int n) => n.ToString("x16", CultureInfo.InvariantCulture);

    private IReadOnlyList<string?> Texts(int call) =>
        [.. store.TurnContentParts(Session, spanId: SpanId(call), full: true).Select(static p => p.Part.PlainText)];

    private void Send(JsonObject payload)
    {
        string kind = payload.ContainsKey("resourceLogs") ? "logs" : "traces";
        _ = kind == "logs"
            ? collector.AdmitLogs(Encode(payload), "application/json")
            : collector.AdmitTraces(Encode(payload), "application/json");
        _ = collector.FlushPending();
    }

    private static ReadOnlyMemory<byte> Encode(JsonObject payload) => Encoding.UTF8.GetBytes(payload.ToJsonString());

    private static string Nanos(DateTimeOffset at) =>
        ((at.ToUnixTimeMilliseconds() * 1_000_000L)).ToString(CultureInfo.InvariantCulture);

    private static JsonObject Attr(string key, string value) =>
        new() { ["key"] = key, ["value"] = new JsonObject { ["stringValue"] = value } };

    private static JsonObject IntAttr(string key, long value) =>
        new() { ["key"] = key, ["value"] = new JsonObject { ["intValue"] = value.ToString(CultureInfo.InvariantCulture) } };

    private static JsonObject Resource() => new() { ["attributes"] = new JsonArray(Attr("service.name", Service)) };

    private static JsonObject Call(int n, DateTimeOffset start, int durationMs) => new()
    {
        ["traceId"] = Trace,
        ["spanId"] = SpanId(n),
        ["parentSpanId"] = SpanId(100),
        ["name"] = "claude_code.llm_request",
        ["kind"] = 3,
        ["startTimeUnixNano"] = Nanos(start),
        ["endTimeUnixNano"] = Nanos(start.AddMilliseconds(durationMs)),
        ["status"] = new JsonObject { ["code"] = 1 },
        ["attributes"] = new JsonArray(
            Attr("service.name", Service),
            Attr("claude.deployment_mode", "1p"),
            Attr("session.id", Session),
            IntAttr("input_tokens", 1200),
            IntAttr("output_tokens", 90)),
    };

    private static JsonObject Traces(params JsonObject[] spans) => new()
    {
        ["resourceSpans"] = new JsonArray(new JsonObject
        {
            ["resource"] = Resource(),
            ["scopeSpans"] = new JsonArray(new JsonObject
            {
                ["scope"] = new JsonObject { ["name"] = "com.anthropic.claude_code" },
                ["spans"] = new JsonArray([.. spans.Select(static s => (JsonNode)s)]),
            }),
        }),
    };

    private static JsonObject Body(string id, DateTimeOffset at, string system) => new()
    {
        ["timeUnixNano"] = Nanos(at),
        ["body"] = new JsonObject { ["stringValue"] = "claude_code.api_request_body" },
        ["attributes"] = new JsonArray(
            Attr("event.name", "api_request_body"),
            Attr("body", new JsonObject { ["model"] = "claude-sonnet-5-5", ["system"] = system, ["messages"] = new JsonArray() }.ToJsonString()),
            Attr("request_body_id", id),
            Attr("session.id", Session)),
        ["traceId"] = Trace,
        ["spanId"] = SpanId(100),
    };

    private static JsonObject Logs(params JsonObject[] records) => new()
    {
        ["resourceLogs"] = new JsonArray(new JsonObject
        {
            ["resource"] = Resource(),
            ["scopeLogs"] = new JsonArray(new JsonObject
            {
                ["scope"] = new JsonObject { ["name"] = "com.anthropic.claude_code.events" },
                ["logRecords"] = new JsonArray([.. records.Select(static r => (JsonNode)r)]),
            }),
        }),
    };
}
