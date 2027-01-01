using System.Text;
using KyberDash.Application;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Resilience;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories;
using KyberDash.Data.Tests.Repositories;
using Xunit;

namespace KyberDash.Data.Tests.Projection;

/// <summary>
/// The duplicate-tool-call finding through the real store rebuild: hydration carries each stored
/// tool input's fingerprint into the detector, so only calls whose captured inputs match are
/// compared. A call whose input was never stored is not evidence of an identical invocation.
/// </summary>
public sealed class DuplicateToolCallHydrationTests : IDisposable
{
    private const string SessionKey = "sess-dup";

    private static readonly DateTimeOffset StartedAt = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory directory = new();

    /// <inheritdoc />
    public void Dispose()
    {
        directory.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void DifferentStoredInputs_DoNotReportADuplicate()
    {
        IReadOnlyList<StoredFinding> findings = Project(
            Tool("tool-1", DocumentInput("{\"command\":\"git status\"}")),
            Tool("tool-2", DocumentInput("{\"command\":\"git diff\"}")));

        Assert.DoesNotContain(findings, static finding => finding.DetectorId == "duplicate-tool-call");
    }

    [Fact]
    public void SameStoredInputTwice_ReportsOneDuplicate()
    {
        IReadOnlyList<StoredFinding> findings = Project(
            Tool("tool-1", DocumentInput("{\"command\":\"git status\"}")),
            Tool("tool-2", DocumentInput("{\"command\":\"git status\"}")));

        Assert.Single(findings, static finding => finding.DetectorId == "duplicate-tool-call");
    }

    [Fact]
    public void NoStoredInput_IsNotCompared()
    {
        IReadOnlyList<StoredFinding> findings = Project(
            Tool("tool-1", input: null),
            Tool("tool-2", input: null));

        Assert.DoesNotContain(findings, static finding => finding.DetectorId == "duplicate-tool-call");
    }

    [Fact]
    public void DifferentPlainTextWithoutStoredFingerprint_IsNotADuplicate()
    {
        IReadOnlyList<StoredFinding> findings = Project(
            Tool("tool-1", PlainInput("git status")),
            Tool("tool-2", PlainInput("git diff")));

        Assert.DoesNotContain(findings, static finding => finding.DetectorId == "duplicate-tool-call");
    }

    [Fact]
    public void SamePlainTextWithoutStoredFingerprint_ReportsOneDuplicate()
    {
        IReadOnlyList<StoredFinding> findings = Project(
            Tool("tool-1", PlainInput("git status")),
            Tool("tool-2", PlainInput("git status")));

        Assert.Single(findings, static finding => finding.DetectorId == "duplicate-tool-call");
    }

    private IReadOnlyList<StoredFinding> Project(params CollectedRecord[] toolRecords)
    {
        TestStore store = new(directory.Combine($"dup-{Guid.NewGuid():N}.db"), new SqliteCircuitBreaker(), PhysicalRelationalStoreFileSystem.Instance);
        store.WriteBatch(new CollectedBatch(
            Source: new CollectedSource("claude-code", SourceKind.Otlp, "otlp:claude-code"),
            Sessions:
            [
                new CollectedSession(
                    SessionKey: SessionKey,
                    HarnessId: "claude-code",
                    NativeSessionId: SessionKey,
                    Workspace: null,
                    Title: null,
                    ReportedUsage: []),
            ],
            Records: [Turn("turn-1"), .. toolRecords],
            Problems: []));

        _ = new CanonSessionProjectorEngine(store, store, store, new FakePricingRepository(), new FakeTextTokenizer(), store).ProjectIncremental();
        return ((IProjectionStore)store).ListFindings(sessionId: SessionKey);
    }

    private static CollectedToolContent DocumentInput(string json) => ToolContentMeasurer.Measure(json).ToToolContent();

    private static CollectedToolContent PlainInput(string text) =>
        new(PlainText: text, Utf8Bytes: Encoding.UTF8.GetByteCount(text), Characters: text.Length, Sha256Fingerprint: null, OriginalUtf8BytesWhenTruncated: null);

    private static CollectedRecord Turn(string spanId) => new(
        RecordId: spanId,
        HarnessId: "claude-code",
        Op: RecordOp.LlmInvoke,
        Kind: RecordKind.Client,
        Name: "chat.turn",
        StartedAt: StartedAt,
        Status: RecordStatus.Ok,
        SessionKey: SessionKey,
        ParentRecordId: null,
        TraceId: null,
        Model: "claude-sonnet-4-6",
        EndedAt: null,
        ReportedDurationMs: 1_000,
        Tokens:
        [
            new CollectedTokenCount(TokenClass.Input, 300),
            new CollectedTokenCount(TokenClass.Output, 30),
        ],
        ReportedCost: null,
        Parts: [new CollectedContentPart(0, ContentBucket.ConversationHistory, "check the working tree", null, null, null, null, null, null)],
        Tool: null,
        Agent: null,
        SkillsInvoked: [],
        AgentInstanceId: null,
        ToolDefinitions: [],
        Signals: new CollectedRecordSignals(ErrorMessage: null, EditFailures: null, CorrectionRule: null, DeclaredContextWindow: null),
        ReportedInputTokens: 300,
        ReportedOutputTokens: 30);

    private static CollectedRecord Tool(string spanId, CollectedToolContent? input) => new(
        RecordId: spanId,
        HarnessId: "claude-code",
        Op: RecordOp.ToolInvoke,
        Kind: RecordKind.Internal,
        Name: "shell",
        StartedAt: StartedAt.AddMinutes(1),
        Status: RecordStatus.Ok,
        SessionKey: SessionKey,
        ParentRecordId: "turn-1",
        TraceId: null,
        Model: null,
        EndedAt: StartedAt.AddMinutes(1).AddMilliseconds(5),
        ReportedDurationMs: 5,
        Tokens: [],
        ReportedCost: null,
        Parts: [],
        Tool: new CollectedToolCall(
            CallId: $"call-{spanId}",
            ToolName: "shell",
            McpServerName: null,
            McpToolName: null,
            Input: input,
            Result: null,
            Succeeded: true,
            Error: null,
            ExitCode: null),
        Agent: null,
        SkillsInvoked: [],
        AgentInstanceId: null,
        ToolDefinitions: [],
        Signals: new CollectedRecordSignals(ErrorMessage: null, EditFailures: null, CorrectionRule: null, DeclaredContextWindow: null),
        ReportedInputTokens: null,
        ReportedOutputTokens: null);
}
