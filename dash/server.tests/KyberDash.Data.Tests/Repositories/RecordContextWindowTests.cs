using KyberDash.Core.Repositories;
using KyberDash.Core.Resilience;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories;
using KyberDash.Data.Repositories.Statements;
using Xunit;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>
/// Verifies that the context size a tool reported for a turn, and the field it came from
/// (<c>record_reported_context_window</c>), are written and read back by every read the analysis uses.
/// </summary>
public sealed class RecordContextWindowTests : IDisposable
{
    private const string SessionKey = "sess-window";
    private const string SpanId = "turn-1";

    private readonly TempDirectory directory = new();

    /// <summary>Deletes the scratch directory when disposing.</summary>
    public void Dispose()
    {
        directory.Dispose();
    }

    /// <summary>The size and its source round-trip through every record read.</summary>
    [Fact]
    public void ReportedWindow_ReadsBackWithItsSource()
    {
        TestStore store = Create(NewPath());
        CollectedContextWindow window = new(272_000, "session.usage_record:maxPromptTokens");
        Write(store, window);

        Assert.All(ReadEveryWay(store), signals => Assert.Equal(window, signals.ReportedContextWindow));
    }

    /// <summary>A turn whose tool reported no size reads back with none.</summary>
    [Fact]
    public void AbsentWindow_ReadsBackAsNull()
    {
        TestStore store = Create(NewPath());
        Write(store, window: null);

        Assert.All(ReadRecordEveryWay(store), static signals => Assert.Null(signals.ReportedContextWindow));
        Assert.Empty(store.RecordSignals(SpanId));
    }

    /// <summary>A store written before the table existed gains it on reopening, keeps every record and stores a size.</summary>
    [Fact]
    public void ReopeningAStoreWithoutTheTable_AddsItAndKeepsRecords()
    {
        string dbPath = NewPath();
        RecordingStoreDatabase database = new(dbPath);
        Write(database.OpenStore(), window: null);
        database.ExecuteStatements([new DropWindowTable()]);

        TestStore upgraded = Create(dbPath);

        Assert.Equal(1, upgraded.CountRecords("copilot-cli"));
        Assert.Null(upgraded.RecordContentFree(SpanId)!.Signals.ReportedContextWindow);

        CollectedContextWindow window = new(272_000, "model_context_window");
        Write(upgraded, window);
        Assert.All(ReadEveryWay(upgraded), signals => Assert.Equal(window, signals.ReportedContextWindow));
    }

    /// <summary>Only a positive size is a size.</summary>
    /// <param name="tokens">Size a tool wrote.</param>
    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void From_RefusesASizeThatIsNotPositive(long? tokens) =>
        Assert.Null(CollectedContextWindow.From(tokens, "contextWindow"));

    private static List<CollectedRecordSignals> ReadEveryWay(TestStore store) =>
        [.. ReadRecordEveryWay(store), Assert.Single(store.RecordSignals(SpanId)).Signals];

    private static List<CollectedRecordSignals> ReadRecordEveryWay(TestStore store) =>
    [
        store.RecordContentFree(SpanId)!.Signals,
        Assert.Single(store.SessionRecordsForRebuild(SessionKey)).Signals,
        Assert.Single(store.AllSessionRecordsForMaintenance()).Signals,
        Assert.Single(store.SessionRecordsContentFree(SessionKey)).Signals,
        Assert.Single(store.SessionTimelineRecords(SessionKey)).Signals,
    ];

    private static void Write(TestStore store, CollectedContextWindow? window) =>
        store.WriteBatch(new CollectedBatch(
            Source: new CollectedSource("copilot-cli", SourceKind.File, "/events.jsonl"),
            Sessions: [new CollectedSession(SessionKey, "copilot-cli", SessionKey, Workspace: null, Title: null, ReportedUsage: [])],
            Records: [Record(window)],
            Problems: []));

    private static CollectedRecord Record(CollectedContextWindow? window) => new(
        RecordId: SpanId,
        HarnessId: "copilot-cli",
        Op: RecordOp.LlmInvoke,
        Kind: RecordKind.Client,
        Name: "llm.invoke",
        StartedAt: new DateTimeOffset(2026, 11, 14, 10, 0, 0, TimeSpan.Zero),
        Status: RecordStatus.Ok,
        SessionKey: SessionKey,
        ParentRecordId: null,
        TraceId: null,
        Model: "claude-sonnet-4-6",
        EndedAt: null,
        ReportedDurationMs: 100,
        Tokens: [],
        ReportedCost: null,
        Parts: [],
        Tool: null,
        Agent: null,
        SkillsInvoked: [],
        AgentInstanceId: null,
        ToolDefinitions: [],
        Signals: new CollectedRecordSignals(ErrorMessage: null, EditFailures: null, CorrectionRule: null, DeclaredContextWindow: null)
        {
            ReportedContextWindow = window,
        });

    private string NewPath() => Path.Combine(directory.Path, $"window-{Guid.NewGuid():N}.db");

    private static TestStore Create(string dbPath) =>
        new(dbPath, new SqliteCircuitBreaker(), PhysicalRelationalStoreFileSystem.Instance);

    [StoreSql("DROP TABLE record_reported_context_window;")]
    private sealed record DropWindowTable : IStoreStatement;
}
