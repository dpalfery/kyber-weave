using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Harnesses.Claude;
using KyberDash.Data.Harnesses.Otlp;
using KyberDash.Domain;
using Xunit;

namespace KyberDash.Application.Tests.Otlp;

/// <summary>Tests for <see cref="ClaudeRequestBodyCorrelator"/> over the in-memory store and a hand-moved clock.</summary>
public class ClaudeRequestBodyCorrelatorTests
{
    private const string Session = "sess-1";
    private const string Trace = "trace-1";
    private static readonly DateTimeOffset At = new(2026, 11, 25, 10, 0, 0, TimeSpan.Zero);
    private static readonly IReadOnlySet<string> NothingRewritten = new HashSet<string>();

    private readonly InMemoryRelationalStore store = new();
    private readonly ManualTimeProvider clock = new(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero));

    /// <summary>A body that arrives after its call attaches to it and leaves the call's counts alone.</summary>
    [Fact]
    public void BodyAfterItsCall_AttachesAndKeepsCounts()
    {
        WriteCalls(Call("call-1", At));
        ClaudeRequestBodyCorrelator correlator = Create();

        correlator.Hold([Body("log-1", At.AddMilliseconds(3), "system text")], store);
        correlator.Correlate(store, NothingRewritten);

        Assert.Equal(["system text"], PartTexts("call-1"));
        Assert.Equal(7L, Assert.Single(store.TokenCounts("call-1")).Count);
        Assert.Empty(Problems());
    }

    /// <summary>A body that arrives before its call is held, and attaches when the call is written.</summary>
    [Fact]
    public void BodyBeforeItsCall_IsHeldThenAttached()
    {
        ClaudeRequestBodyCorrelator correlator = Create();
        correlator.Hold([Body("log-1", At.AddMilliseconds(3), "system text")], store);
        correlator.Correlate(store, NothingRewritten);
        Assert.Equal(1, correlator.HeldCount);

        WriteCalls(Call("call-1", At));
        correlator.Correlate(store, NothingRewritten);

        Assert.Equal(["system text"], PartTexts("call-1"));
        Assert.Equal(1, correlator.HeldCount);
    }

    /// <summary>A body carries its tool definitions to the call.</summary>
    [Fact]
    public void BodyWithTools_AttachesToolDefinitions()
    {
        WriteCalls(Call("call-1", At));
        ClaudeRequestBodyCorrelator correlator = Create();

        correlator.Hold([Body("log-1", At, "sys", tools: [new CollectedToolDefinition(0, "Bash", null, 12, "tok", false)])], store);
        correlator.Correlate(store, NothingRewritten);

        Assert.Equal(["Bash"], store.ToolDefinitions("call-1").Select(static t => t.Definition.ToolName).ToArray());
    }

    /// <summary>Two bodies claiming one call: the later log wins and the loser leaves nothing behind.</summary>
    [Fact]
    public void TwoBodiesForOneCall_TheLaterWins()
    {
        WriteCalls(Call("call-1", At));
        ClaudeRequestBodyCorrelator correlator = Create();

        correlator.Hold([Body("log-b", At.AddMilliseconds(8), "later"), Body("log-a", At.AddMilliseconds(2), "earlier")], store);
        correlator.Correlate(store, NothingRewritten);

        Assert.Equal(["later"], PartTexts("call-1"));
    }

    /// <summary>Equal log times go to the higher log id, whichever arrived first.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EqualTimes_GoToTheHigherLogId(bool higherFirst)
    {
        WriteCalls(Call("call-1", At));
        ClaudeRequestBodyCorrelator correlator = Create();
        CollectedClaudeRequestBodyCandidate low = Body("log-1", At.AddMilliseconds(5), "low");
        CollectedClaudeRequestBodyCandidate high = Body("log-2", At.AddMilliseconds(5), "high");

        correlator.Hold(higherFirst ? [high, low] : [low, high], store);
        correlator.Correlate(store, NothingRewritten);

        Assert.Equal(["high"], PartTexts("call-1"));
    }

    /// <summary>A body log the sender exports again is held once, so its repeat never reads as a lost body.</summary>
    [Fact]
    public void RepeatedBodyLog_IsHeldOnce_AndExpiresQuietly()
    {
        WriteCalls(Call("call-1", At));
        ClaudeRequestBodyCorrelator correlator = Create();
        correlator.Hold([Body("log-1", At, "system text")], store);
        correlator.Correlate(store, NothingRewritten);

        correlator.Hold([Body("log-1", At, "system text")], store);
        correlator.Correlate(store, NothingRewritten);
        Assert.Equal(1, correlator.HeldCount);

        clock.Advance(ClaudeRequestBodyCorrelator.DefaultHoldFor);
        correlator.Correlate(store, NothingRewritten);

        Assert.Equal(0, correlator.HeldCount);
        Assert.Equal(["system text"], PartTexts("call-1"));
        Assert.Empty(Problems());
    }

    /// <summary>
    /// Two calls start within the window and the wrong call's span arrives first: when the right call
    /// arrives, each call ends with its own body.
    /// </summary>
    [Fact]
    public void OverlappingCalls_EachEndWithTheirOwnBody_EvenWhenTheWrongCallArrivesFirst()
    {
        ClaudeRequestBodyCorrelator correlator = Create();
        correlator.Hold([Body("log-a", At.AddMilliseconds(2), "body A"), Body("log-b", At.AddMilliseconds(1002), "body B")], store);

        WriteCalls(Call("call-b", At.AddSeconds(1)));
        correlator.Correlate(store, NothingRewritten);
        Assert.Equal(["body B"], PartTexts("call-b"));

        WriteCalls(Call("call-a", At));
        correlator.Correlate(store, NothingRewritten);

        Assert.Equal(["body A"], PartTexts("call-a"));
        Assert.Equal(["body B"], PartTexts("call-b"));
    }

    /// <summary>A body that moves to a nearer call takes its content off the first call.</summary>
    [Fact]
    public void BodyMovesToANearerCall_AndLeavesTheFirst()
    {
        WriteCalls(Call("far", At.AddMilliseconds(-1500)));
        ClaudeRequestBodyCorrelator correlator = Create();
        correlator.Hold([Body("log-1", At, "mine")], store);
        correlator.Correlate(store, NothingRewritten);
        Assert.Equal(["mine"], PartTexts("far"));

        WriteCalls(Call("near", At.AddMilliseconds(-1)));
        correlator.Correlate(store, NothingRewritten);

        Assert.Equal(["mine"], PartTexts("near"));
        Assert.Empty(PartTexts("far"));
    }

    /// <summary>A repeated span export drops the attached content; the held body attaches again.</summary>
    [Fact]
    public void RewrittenCall_GetsItsBodyBack()
    {
        WriteCalls(Call("call-1", At));
        ClaudeRequestBodyCorrelator correlator = Create();
        correlator.Hold([Body("log-1", At, "mine")], store);
        correlator.Correlate(store, NothingRewritten);

        WriteCalls(Call("call-1", At));
        Assert.Empty(PartTexts("call-1"));

        correlator.Correlate(store, NothingRewritten);
        Assert.Empty(PartTexts("call-1"));

        correlator.Correlate(store, new HashSet<string> { "call-1" });
        Assert.Equal(["mine"], PartTexts("call-1"));
    }

    /// <summary>A transcript record in the same session is never chosen.</summary>
    [Fact]
    public void TranscriptRecord_IsNeverChosen()
    {
        store.WriteBatch(new CollectedBatch(
            new CollectedSource("claude-code", SourceKind.File, "/home/dev/.claude/projects/repo/s.jsonl"),
            [],
            [Call("transcript", At)],
            []));
        ClaudeRequestBodyCorrelator correlator = Create();

        correlator.Hold([Body("log-1", At, "mine")], store);
        correlator.Correlate(store, NothingRewritten);

        Assert.Empty(PartTexts("transcript"));
    }

    /// <summary>An unmatched body expires after the hold time from receipt, with a warning that carries no body text.</summary>
    [Fact]
    public void UnmatchedBody_ExpiresWithAWarning_EvenWithAnOldLogTimestamp()
    {
        ClaudeRequestBodyCorrelator correlator = Create();
        correlator.Hold([Body("log-1", At, "secret body text")], store);

        clock.Advance(TimeSpan.FromMinutes(14));
        correlator.Correlate(store, NothingRewritten);
        Assert.Empty(Problems());

        clock.Advance(TimeSpan.FromMinutes(1));
        correlator.Correlate(store, NothingRewritten);

        CollectedProblem problem = Assert.Single(Problems());
        Assert.Equal(OtlpLogMapper.ClaudeRequestBodyUnusableCode, problem.Code);
        Assert.Equal("warning", problem.Severity);
        Assert.DoesNotContain("secret body text", problem.Message, StringComparison.Ordinal);
        Assert.Equal(0, correlator.HeldCount);
    }

    /// <summary>An attached body that expires leaves its content and writes no warning.</summary>
    [Fact]
    public void AttachedBody_ExpiresQuietly_AndKeepsItsContent()
    {
        WriteCalls(Call("call-1", At));
        ClaudeRequestBodyCorrelator correlator = Create();
        correlator.Hold([Body("log-1", At, "mine")], store);
        correlator.Correlate(store, NothingRewritten);

        clock.Advance(TimeSpan.FromMinutes(16));
        correlator.Correlate(store, NothingRewritten);

        Assert.Equal(["mine"], PartTexts("call-1"));
        Assert.Empty(Problems());
        Assert.Equal(0, correlator.HeldCount);
    }

    /// <summary>When too many bodies are held, the oldest unattached one is dropped with a warning.</summary>
    [Fact]
    public void TooManyBodies_EvictTheOldestWithAWarning()
    {
        ClaudeRequestBodyCorrelator correlator = new(store, clock, maxHeldBodies: 2);

        correlator.Hold([Body("log-1", At, "one"), Body("log-2", At.AddMinutes(1), "two"), Body("log-3", At.AddMinutes(2), "three")], store);

        Assert.Equal(2, correlator.HeldCount);
        CollectedProblem problem = Assert.Single(Problems());
        Assert.Equal("log-1", problem.Location);
    }

    /// <summary>Held body text is bounded by size too.</summary>
    [Fact]
    public void TooMuchBodyText_EvictsTheOldest()
    {
        ClaudeRequestBodyCorrelator correlator = new(store, clock, maxHeldBytes: 40);

        correlator.Hold([Body("log-1", At, new string('a', 15)), Body("log-2", At, new string('b', 15))], store);

        Assert.Equal(1, correlator.HeldCount);
        Assert.Equal("log-1", Assert.Single(Problems()).Location);
    }

    private ClaudeRequestBodyCorrelator Create() => new(store, clock);

    private IReadOnlyList<CollectedProblem> Problems() => [.. store.ListIngestProblems().Select(static p => p.Problem)];

    private IReadOnlyList<string?> PartTexts(string callId) =>
        [.. store.TurnContentParts(Session, spanId: callId, full: true).Select(static p => p.Part.PlainText)];

    private void WriteCalls(params CollectedRecord[] calls) => store.WriteBatch(new CollectedBatch(
        new CollectedSource("claude-code", SourceKind.Otlp, "claude-code-desktop"),
        [new CollectedSession(Session, "claude-code", Session, Workspace: null, Title: null, ReportedUsage: [])],
        calls,
        []));

    private static CollectedClaudeRequestBodyCandidate Body(
        string logId,
        DateTimeOffset at,
        string text,
        IReadOnlyList<CollectedToolDefinition>? tools = null) => new(
        LogId: logId,
        TraceId: Trace,
        SpanId: null,
        SessionKey: Session,
        Model: "claude-sonnet-5-5",
        Timestamp: at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture),
        RequestBodyId: null,
        Parts: [new ClaudeRequestBodyPart(ContentBucket.SystemPrompt, text)],
        ToolDefinitions: tools ?? []);

    private static CollectedRecord Call(string id, DateTimeOffset start) => new(
        RecordId: id,
        HarnessId: "claude-code",
        Op: RecordOp.LlmInvoke,
        Kind: RecordKind.Internal,
        Name: "claude_code.llm_request",
        StartedAt: start,
        Status: RecordStatus.Ok,
        SessionKey: Session,
        ParentRecordId: null,
        TraceId: Trace,
        Model: "claude-sonnet-5-5",
        EndedAt: start.AddSeconds(10),
        ReportedDurationMs: 10_000,
        Tokens: [new CollectedTokenCount(TokenClass.Input, 7)],
        ReportedCost: null,
        Parts: [],
        Tool: null,
        Agent: null,
        SkillsInvoked: [],
        AgentInstanceId: null,
        ToolDefinitions: [],
        Signals: new CollectedRecordSignals(ErrorMessage: null, EditFailures: null, CorrectionRule: null, DeclaredContextWindow: null));
}
