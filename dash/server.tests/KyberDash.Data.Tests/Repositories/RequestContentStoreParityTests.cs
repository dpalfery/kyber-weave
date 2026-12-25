using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Resilience;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories;
using KyberDash.Domain;
using Xunit;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>
/// Parity tests for <see cref="IRequestContentStore"/>: every case runs against
/// <see cref="SqliteRelationalStore"/> over a real database and against <see cref="InMemoryRelationalStore"/>.
/// </summary>
public sealed class RequestContentStoreParityTests : IDisposable
{
    private const string Session = "sess-body";
    private const string Trace = "trace-body";
    private static readonly DateTimeOffset Start = new(2026, 11, 25, 10, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory directory = new();

    /// <summary>Deletes the scratch directory when disposing.</summary>
    public void Dispose()
    {
        directory.Dispose();
    }

    /// <summary>Replacing content keeps the call's tokens, cost and parts outside the body's buckets.</summary>
    /// <param name="kind">Store under test.</param>
    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void Replace_KeepsTokensCostAndUnrelatedParts_AndPlacesBodyPartsAfterThem(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(OtlpBatch(Call("call-1", Start, parts: [Part(0, ContentBucket.UserPrompt, "keep me")])));

        bool updated = store.Content.ReplaceRequestContent(
            "call-1",
            [Part(0, ContentBucket.SystemPrompt, "system text"), Part(1, ContentBucket.ConversationHistory, "hello", role: "user")],
            [new CollectedToolDefinition(0, "Bash", null, 11, "tok", false)]);

        Assert.True(updated);
        IReadOnlyList<StoredContentPart> parts = store.Reader.TurnContentParts(Session, spanId: "call-1", full: true);
        Assert.Equal(
            [(0, ContentBucket.UserPrompt, "keep me"), (1, ContentBucket.SystemPrompt, "system text"), (2, ContentBucket.ConversationHistory, "hello")],
            parts.Select(static p => (p.Part.Position, p.Part.Bucket, p.Part.PlainText)).ToArray());
        Assert.Equal("user", parts[2].Part.Role);
        Assert.Equal(["Bash"], store.Reader.ToolDefinitions("call-1").Select(static t => t.Definition.ToolName).ToArray());
        Assert.Equal(7L, Assert.Single(store.Reader.TokenCounts("call-1")).Count);
        Assert.Equal(0.5, Assert.Single(store.Reader.ReportedCosts("call-1")).Amount);
    }

    /// <summary>A second replacement leaves only the second body's content.</summary>
    /// <param name="kind">Store under test.</param>
    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void Replace_Twice_LeavesOnlyTheSecondBodysContent(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(OtlpBatch(Call("call-1", Start, parts: [Part(0, ContentBucket.UserPrompt, "keep me")])));
        _ = store.Content.ReplaceRequestContent(
            "call-1",
            [Part(0, ContentBucket.SystemPrompt, "first")],
            [new CollectedToolDefinition(0, "First", null, 3)]);

        _ = store.Content.ReplaceRequestContent(
            "call-1",
            [Part(0, ContentBucket.ConversationHistory, "second")],
            [new CollectedToolDefinition(0, "Second", "srv", 5)]);

        Assert.Equal(
            ["keep me", "second"],
            store.Reader.TurnContentParts(Session, spanId: "call-1", full: true).Select(static p => p.Part.PlainText).ToArray());
        StoredToolDefinition tool = Assert.Single(store.Reader.ToolDefinitions("call-1"));
        Assert.Equal("Second", tool.Definition.ToolName);
        Assert.Equal("srv", tool.Definition.Server);
    }

    /// <summary>Replacing with nothing removes the body's content and nothing else.</summary>
    /// <param name="kind">Store under test.</param>
    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void Replace_WithNothing_RemovesBodyContentOnly(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(OtlpBatch(Call("call-1", Start, parts: [Part(0, ContentBucket.UserPrompt, "keep me")])));
        _ = store.Content.ReplaceRequestContent("call-1", [Part(0, ContentBucket.SystemPrompt, "gone")], [new CollectedToolDefinition(0, "Bash", null, 1)]);

        _ = store.Content.ReplaceRequestContent("call-1", [], []);

        Assert.Equal(
            ["keep me"],
            store.Reader.TurnContentParts(Session, spanId: "call-1", full: true).Select(static p => p.Part.PlainText).ToArray());
        Assert.Empty(store.Reader.ToolDefinitions("call-1"));
    }

    /// <summary>A call that is not stored is reported, and nothing is written.</summary>
    /// <param name="kind">Store under test.</param>
    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void Replace_OnAnUnknownCall_ReturnsFalseAndMovesNoMarker(string kind)
    {
        StoreUnderTest store = Create(kind);

        bool updated = store.Content.ReplaceRequestContent("missing", [Part(0, ContentBucket.SystemPrompt, "x")], []);

        Assert.False(updated);
        Assert.Equal(0L, store.Operational.GetWriteMarker());
    }

    /// <summary>A replacement moves the write marker and marks the call's session dirty, so it projects again.</summary>
    /// <param name="kind">Store under test.</param>
    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void Replace_MarksTheCallsSessionDirty(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(OtlpBatch(Call("call-1", Start)));
        long before = store.Operational.GetWriteMarker();

        _ = store.Content.ReplaceRequestContent("call-1", [Part(0, ContentBucket.SystemPrompt, "x")], []);

        Assert.Equal(before + 1, store.Operational.GetWriteMarker());
        DirtyProjectionState? dirty = store.Operational.GetProjectionDirtyState();
        Assert.NotNull(dirty);
        Assert.False(dirty.IsWildcard);
        Assert.Contains(Session, dirty.Keys!);
    }

    /// <summary>Candidates are the OTLP Claude model calls that reported tokens, within the range, scoped by trace.</summary>
    /// <param name="kind">Store under test.</param>
    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void ModelCallCandidates_ListOnlyOtlpClaudeModelCallsWithTokensInRange(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(OtlpBatch(
            Call("in-range", Start),
            Call("too-late", Start.AddMinutes(5)),
            Call("no-tokens", Start, tokens: []),
            Call("tool", Start, op: RecordOp.ToolInvoke),
            Call("other-trace", Start, trace: "elsewhere")));
        store.Writer.WriteBatch(new CollectedBatch(
            new CollectedSource("claude-code", SourceKind.File, "/home/dev/.claude/projects/repo/transcript.jsonl"),
            [],
            [Call("transcript", Start)],
            []));

        IReadOnlyList<StoredModelCallCandidate> byTrace =
            store.Content.ModelCallCandidates(Trace, null, Start.AddSeconds(-2), Start.AddSeconds(2));

        StoredModelCallCandidate candidate = Assert.Single(byTrace);
        Assert.Equal("in-range", candidate.RecordId);
        Assert.Equal(Session, candidate.SessionKey);
        Assert.Equal(Trace, candidate.TraceId);
        Assert.Equal(Start, candidate.StartedAt);
        Assert.Equal(Start.AddMilliseconds(900), candidate.EndedAt);
        Assert.Equal(900L, candidate.ReportedDurationMs);
    }

    /// <summary>With no trace the scope is the session, and a call in another session is not listed.</summary>
    /// <param name="kind">Store under test.</param>
    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void ModelCallCandidates_WithoutATrace_ScopeBySession(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(OtlpBatch(
            Call("same-session", Start, trace: null),
            Call("other-session", Start, session: "sess-other")));

        Assert.Equal(
            ["same-session"],
            store.Content.ModelCallCandidates(null, Session, Start.AddSeconds(-2), Start.AddSeconds(2)).Select(static c => c.RecordId).ToArray());
        Assert.Empty(store.Content.ModelCallCandidates(null, null, Start.AddSeconds(-2), Start.AddSeconds(2)));
    }

    private StoreUnderTest Create(string kind)
    {
        if (string.Equals(kind, "sqlite", StringComparison.Ordinal))
        {
            SqliteRelationalStore sqlite = new(
                Path.Combine(directory.Path, $"request-content-{Guid.NewGuid():N}.db"),
                new SqliteCircuitBreaker(), PhysicalRelationalStoreFileSystem.Instance);
            return new StoreUnderTest(sqlite, sqlite, sqlite, sqlite);
        }

        if (string.Equals(kind, "memory", StringComparison.Ordinal))
        {
            InMemoryRelationalStore memory = new();
            return new StoreUnderTest(memory, memory, memory, memory);
        }

        throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown store kind.");
    }

    private static CollectedBatch OtlpBatch(params CollectedRecord[] records) => new(
        Source: new CollectedSource("claude-code", SourceKind.Otlp, "claude-code"),
        Sessions:
        [
            new CollectedSession(Session, "claude-code", Session, Workspace: null, Title: null, ReportedUsage: []),
            new CollectedSession("sess-other", "claude-code", "sess-other", Workspace: null, Title: null, ReportedUsage: []),
        ],
        Records: records,
        Problems: []);

    private static CollectedContentPart Part(int position, ContentBucket bucket, string text, string? role = null) => new(
        Position: position,
        Bucket: bucket,
        PlainText: text,
        Withheld: null,
        ReportedTokens: null,
        Server: null,
        Role: role,
        Resident: null,
        OriginalUtf8BytesWhenTruncated: null);

    private static CollectedRecord Call(
        string id,
        DateTimeOffset startedAt,
        RecordOp op = RecordOp.LlmInvoke,
        string? trace = Trace,
        string session = Session,
        IReadOnlyList<CollectedTokenCount>? tokens = null,
        IReadOnlyList<CollectedContentPart>? parts = null) => new(
        RecordId: id,
        HarnessId: "claude-code",
        Op: op,
        Kind: RecordKind.Internal,
        Name: "claude_code.llm_request",
        StartedAt: startedAt,
        Status: RecordStatus.Ok,
        SessionKey: session,
        ParentRecordId: null,
        TraceId: trace,
        Model: "claude-sonnet-4-5",
        EndedAt: startedAt.AddMilliseconds(900),
        ReportedDurationMs: 900,
        Tokens: tokens ?? [new CollectedTokenCount(TokenClass.Input, 7)],
        ReportedCost: new CollectedCost(0.5, "USD"),
        Parts: parts ?? [],
        Tool: null,
        Agent: null,
        SkillsInvoked: [],
        AgentInstanceId: null,
        ToolDefinitions: [],
        Signals: new CollectedRecordSignals(ErrorMessage: null, EditFailures: null, CorrectionRule: null, DeclaredContextWindow: null));

    private sealed record StoreUnderTest(
        IRelationalStoreWriter Writer,
        IRelationalStoreReader Reader,
        IOperationalStore Operational,
        IRequestContentStore Content);
}
