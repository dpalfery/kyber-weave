using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Resilience;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories;
using Xunit;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>Only a model turn that used tokens and came without a size from the tool is listed.</summary>
public sealed class ModelUsageReaderTests : IDisposable
{
    private readonly TempDirectory directory = new();

    /// <summary>Deletes the scratch directory when disposing.</summary>
    public void Dispose() => directory.Dispose();

    [Fact]
    public void UnsizedModels_LeaveOutTurnsWithASizeAndTurnsWithoutTokens()
    {
        SqliteStoreDatabase database = new(
            Path.Combine(directory.Path, "usage.db"),
            new SqliteCircuitBreaker(),
            PhysicalRelationalStoreFileSystem.Instance);
        TestStore store = new(database, PhysicalRelationalStoreFileSystem.Instance);
        store.EnsureInitialized();
        InMemoryRelationalStore memory = new();
        CollectedBatch batch = new(
            Source: new CollectedSource("claude-code", SourceKind.File, "/session.jsonl"),
            Sessions: [new CollectedSession("one", "claude-code", "one", Workspace: null, Title: null, ReportedUsage: [])],
            Records:
            [
                Record("silent-1", "silent"),
                Record("silent-2", "silent"),
                Record("reported", "reported", reported: new CollectedContextWindow(1_000, "field")),
                Record("declared", "declared", declared: 1_000),
                Record("synthetic", "synthetic", tokens: 0),
                Record("no-model", model: null),
                Record("total-only", "total", tokens: 0, reportedInput: 10),
                Record("no-session", "alone", sessionKey: null),
            ],
            Problems: []);
        store.WriteBatch(batch);
        memory.WriteBatch(batch);

        foreach (IModelUsageReader reader in new IModelUsageReader[] { store, memory })
        {
            Assert.Equal(
                [new UnsizedModel("claude-code", "alone"), new UnsizedModel("claude-code", "silent"), new UnsizedModel("claude-code", "total")],
                reader.ListUnsizedModels());
            Assert.Equal(
                [new UnsizedModelUse("claude-code", "silent", "one")],
                reader.ListUnsizedModelUse(["silent", "reported", "declared", "alone"]));
            Assert.Empty(reader.ListUnsizedModelUse([]));
        }
    }

    private static CollectedRecord Record(
        string id,
        string? model,
        CollectedContextWindow? reported = null,
        long? declared = null,
        long tokens = 10,
        long? reportedInput = null,
        string? sessionKey = "one") => new(
        RecordId: id,
        HarnessId: "claude-code",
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
        Tokens: [new CollectedTokenCount(TokenClass.Input, tokens)],
        ReportedCost: null,
        Parts: [],
        Tool: null,
        Agent: null,
        SkillsInvoked: [],
        AgentInstanceId: null,
        ToolDefinitions: [],
        Signals: new CollectedRecordSignals(ErrorMessage: null, EditFailures: null, CorrectionRule: null, DeclaredContextWindow: declared)
        {
            ReportedContextWindow = reported,
        },
        ReportedInputTokens: reportedInput);
}
