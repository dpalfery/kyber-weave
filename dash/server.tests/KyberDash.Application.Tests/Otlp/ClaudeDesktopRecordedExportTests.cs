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
/// The recorded, sanitized Claude Code Desktop export, sent logs first and then traces as the sender does,
/// produces the right session end to end: each readable request body on the model call that started just
/// before it, a warning for the truncated one, and no phantom zero-count model call.
/// </summary>
/// <remarks>
/// The six body logs, in time order: (1) and (2) name the interaction span, on its first and second model
/// calls; (3) and (4) name the tool-execution span, on the two sub-agent calls, the first carrying the
/// 14 tool definitions and a skill listing; (5) names nothing but its session, on the interaction's last
/// call; (6) is truncated, for the second interaction's call. Main-thread bodies carry no tools array.
/// </remarks>
public sealed class ClaudeDesktopRecordedExportTests : IDisposable
{
    private const string Session = "00000000-0000-4000-8000-0000000000d1";
    private const string InactiveSkillDetector = "inactive-skill-reference";

    private static readonly string FixtureDirectory = Path.Combine(AppContext.BaseDirectory, "Otlp", "Fixtures", "claude-desktop");

    private readonly InMemoryRelationalStore store = new();
    private readonly OtlpCollectorService collector;

    /// <summary>Sends the recorded export — logs first, then traces — through a collector over a fresh store.</summary>
    public ClaudeDesktopRecordedExportTests()
    {
        TranscriptIngestionService ingestion = new(store, store, new HarnessSourceRegistry(HarnessSourceRegistry.CreateSqliteSource(Path.Combine(Path.GetPathRoot(Environment.CurrentDirectory) ?? "/", "kyberdash-di-test-state"))), new FakeHarnessFileSystem(), Path.Combine(Path.GetPathRoot(Environment.CurrentDirectory) ?? "/", "kyberdash-di-test-home"), new ManualTimeProvider(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero)));
        collector = new OtlpCollectorService(store, store, new BoundedIngestWriter(ingestion: ingestion, requestContent: store), new DashOptions());

        _ = collector.AdmitLogs(File.ReadAllBytes(Path.Combine(FixtureDirectory, "logs.otlp.json")), "application/json");
        _ = collector.FlushPending();
        _ = collector.AdmitTraces(File.ReadAllBytes(Path.Combine(FixtureDirectory, "traces.otlp.json")), "application/json");
        _ = collector.FlushPending();
    }

    /// <summary>Releases the collector's handles.</summary>
    public void Dispose() => collector.Dispose();

    /// <summary>Each readable body lands on the call that started just before it, the context-free one included.</summary>
    [Theory]
    [InlineData("0000000000000002", new[] { "system_prompt:", "conversation_history:user" })]
    [InlineData("0000000000000003", new[] { "system_prompt:", "tool_result_content:user", "tool_result_content:user", "conversation_history:system" })]
    [InlineData("0000000000000008", new[] { "system_prompt:", "tool_result_content:user" })]
    [InlineData("0000000000000004", new[] { "system_prompt:", "conversation_history:user" })]
    public void ReadableBody_AttachesToTheCallThatStartedJustBeforeIt(string call, string[] expected)
    {
        Assert.Equal(expected, Parts(call).Select(static p => $"{BucketName(p.Part.Bucket)}:{p.Part.Role}").ToArray());
        Assert.Empty(store.ToolDefinitions(call));
    }

    /// <summary>The sub-agent body supplies its 14 tool definitions and the skill listing, and a main-thread body supplies no tools.</summary>
    [Fact]
    public void SubAgentBody_SuppliesItsFourteenToolsAndItsSkillListing()
    {
        Assert.Equal(14, store.ToolDefinitions("0000000000000007").Count);
        Assert.Contains(
            Parts("0000000000000007"),
            static p => p.Part.Role == "system" && p.Part.PlainText!.StartsWith("The following skills are available", StringComparison.Ordinal));
    }

    /// <summary>The sub-agent body's skill listing reaches the inactive-skill detector, which names a listed skill nobody invoked.</summary>
    [Fact]
    public void SubAgentSkillListing_ReachesTheInactiveSkillDetector()
    {
        new CanonSessionProjectorEngine(store, store, store, new FakePricingRepository(), new FakeTextTokenizer()).ProjectIncremental();

        IReadOnlyList<StoredFinding> findings = ((IProjectionStore)store).ListFindings(sessionId: Session);

        Assert.Contains(
            findings,
            static f => f.DetectorId == InactiveSkillDetector && f.Title.Contains("sanitized-skill-", StringComparison.Ordinal));
    }

    /// <summary>The truncated body warns, without its text, and leaves its call's counts and content as they were.</summary>
    [Fact]
    public void TruncatedBody_WarnsAndLeavesItsCallUnchanged()
    {
        const string call = "000000000000000c";

        StoredIngestProblem problem = Assert.Single(store.ListIngestProblems(), static p => p.Problem.Code == OtlpLogMapper.ClaudeRequestBodyUnusableCode);
        Assert.Contains("CLAUDE_CODE_OTEL_CONTENT_MAX_LENGTH", problem.Problem.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("sanitized", problem.Problem.Message, StringComparison.Ordinal);
        Assert.Empty(Parts(call));
        Assert.Equal(
            [(TokenClass.Input, 2100L), (TokenClass.Output, 70L)],
            store.TokenCounts(call)
                .Where(static c => c.Count > 0)
                .OrderBy(static c => c.TokenClass)
                .Select(static c => (c.TokenClass, c.Count))
                .ToArray());
    }

    /// <summary>The session holds exactly the six recorded model calls, none with zero counts: no body became a call of its own.</summary>
    [Fact]
    public void Session_HasNoZeroCountModelCall()
    {
        IReadOnlyList<CollectedRecord> calls =
        [
            .. ((IRelationalStoreReader)store).SessionRecordsForRebuild(Session).Where(static r => r.Op == RecordOp.LlmInvoke),
        ];

        Assert.Equal(6, calls.Count);
        Assert.All(calls, static call => Assert.Contains(call.Tokens, static t => t.Count > 0));
    }

    private IReadOnlyList<StoredContentPart> Parts(string call) => store.TurnContentParts(Session, spanId: call, full: true);

    private static string BucketName(ContentBucket bucket) => bucket switch
    {
        ContentBucket.SystemPrompt => "system_prompt",
        ContentBucket.ConversationHistory => "conversation_history",
        ContentBucket.ToolResultContent => "tool_result_content",
        _ => bucket.ToString(),
    };
}
