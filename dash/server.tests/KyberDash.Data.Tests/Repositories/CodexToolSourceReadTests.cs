using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Resilience;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories;
using KyberDash.Domain;
using Xunit;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>
/// ADR 0009 decision 4 over the stored reads: one Codex tool call observed by both the OTLP
/// exporter and the rollout file is one call. The non-empty <c>call_id</c> pairs them across the
/// two source kinds; the OTLP row wins the counts, names, and errors, and the file row wins a
/// KW skill load's reply text. Every other call keeps counting.
/// </summary>
[Collection(CanonPricingStatics.Name)]
public sealed class CodexToolSourceReadTests : IDisposable
{
    private const string SessionKey = "codex-paired";
    private const string HarnessId = TranscriptReaderRepository.CodexHarnessId;

    private static readonly CollectedSource OtlpSource =
        new(HarnessId, SourceKind.Otlp, "codex_cli_rs");

    private static readonly CollectedSource FileSource =
        new(HarnessId, SourceKind.File, "/home/dev/.codex/sessions/repo/codex-paired.jsonl");

    private static readonly DateTimeOffset Start = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory directory = new();

    /// <inheritdoc />
    public void Dispose()
    {
        directory.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// The same three calls under the same call ids count once; the OTLP row supplies each
    /// call's name.
    /// </summary>
    [Fact]
    public void PairedCallsWithTheSameCallIdCountOnceFromTheOtlpRows()
    {
        InMemoryRelationalStore memory = new();
        SeamSqliteRelationalStore sqlite = NewStore("paired-same-ids");

        WriteRecords(sqlite, memory, OtlpSource,
            Turn("otlp-turn", hasTokens: false, 0),
            Tool("otlp-shell-1", "call_1", "shell", 1),
            Tool("otlp-image", "call_2", "view_image", 2),
            Tool("otlp-shell-3", "call_3", "shell", 3));
        WriteRecords(sqlite, memory, FileSource,
            Turn("file-turn", hasTokens: true, 4),
            Tool("file-shell-1", "call_1", "shell", 5),
            Tool("file-patch-2", "call_2", "apply_patch", 6),
            Tool("file-shell-3", "call_3", "shell", 7));

        AssertToolFigures(
            sqlite,
            expectedToolCalls: 3,
            expectedInvoked: ["shell", "view_image"],
            expectedInvocations: new() { ["shell"] = 2, ["view_image"] = 1 });
        AssertToolFigures(
            memory,
            expectedToolCalls: 3,
            expectedInvoked: ["shell", "view_image"],
            expectedInvocations: new() { ["shell"] = 2, ["view_image"] = 1 });
    }

    /// <summary>Calls only one source saw keep counting beside a paired call.</summary>
    [Fact]
    public void CallsOnlyOneSourceSawAllCount()
    {
        InMemoryRelationalStore memory = new();
        SeamSqliteRelationalStore sqlite = NewStore("one-sided-calls");

        WriteRecords(sqlite, memory, OtlpSource,
            Turn("otlp-turn", hasTokens: false, 0),
            Tool("otlp-shell", "call_1", "shell", 1),
            Tool("otlp-grep", "call_3", "grep", 2));
        WriteRecords(sqlite, memory, FileSource,
            Turn("file-turn", hasTokens: true, 3),
            Tool("file-shell", "call_1", "shell", 4),
            Tool("file-read", "call_2", "read_file", 5));

        AssertToolFigures(
            sqlite,
            expectedToolCalls: 3,
            expectedInvoked: ["shell", "grep", "read_file"],
            expectedInvocations: new() { ["shell"] = 1, ["grep"] = 1, ["read_file"] = 1 });
        AssertToolFigures(
            memory,
            expectedToolCalls: 3,
            expectedInvoked: ["shell", "grep", "read_file"],
            expectedInvocations: new() { ["shell"] = 1, ["grep"] = 1, ["read_file"] = 1 });
    }

    /// <summary>A paired call's error comes from the OTLP row, not the file row.</summary>
    [Fact]
    public void PairedCallUsesTheOtlpOutcome()
    {
        InMemoryRelationalStore memory = new();
        SeamSqliteRelationalStore sqlite = NewStore("paired-outcome");

        WriteRecords(sqlite, memory, OtlpSource,
            Turn("otlp-turn", hasTokens: false, 0),
            Tool("otlp-shell", "call_1", "shell", 1, succeeded: false, error: "exit 1"));
        WriteRecords(sqlite, memory, FileSource,
            Turn("file-turn", hasTokens: true, 2),
            Tool("file-shell", "call_1", "shell", 3));

        Assert.Equal(1, sqlite.SessionToolFigures(SessionKey).Tools.Single().Errors);
        Assert.Equal(1, memory.SessionToolFigures(SessionKey).Tools.Single().Errors);
        Assert.Equal(1, sqlite.SessionToolFigures(SessionKey).Tools.Single().Invocations);
        Assert.Equal(1, memory.SessionToolFigures(SessionKey).Tools.Single().Invocations);
    }

    /// <summary>A paired KW skill load lists once, from the file row that carries the reply.</summary>
    [Fact]
    public void PairedKwSkillLoadListsOnceWithTheFileReply()
    {
        InMemoryRelationalStore memory = new();
        SeamSqliteRelationalStore sqlite = NewStore("paired-kw-load");

        WriteRecords(sqlite, memory, OtlpSource,
            Turn("otlp-turn", hasTokens: false, 0),
            Tool("otlp-load", "call_load", "mcp__kw-docs__load_skill", 1));
        WriteRecords(sqlite, memory, FileSource,
            Turn("file-turn", hasTokens: true, 2),
            Tool("file-load", "call_load", "mcp__kw-docs__load_skill", 3, reply: "loaded skill"));

        SessionKwSkillLoadPageResult sqliteLoads = sqlite.SessionKwSkillLoads(SessionKey, 1, 10);
        SessionKwSkillLoadPageResult memoryLoads = memory.SessionKwSkillLoads(SessionKey, 1, 10);
        Assert.Equal(1, sqliteLoads.Total);
        Assert.Equal(1, memoryLoads.Total);
        Assert.Equal("file-load", Assert.Single(sqliteLoads.Items).SpanId);
        Assert.Equal("file-load", Assert.Single(memoryLoads.Items).SpanId);
        Assert.Equal("loaded skill", Assert.Single(sqliteLoads.Items).ReplyHead);
        Assert.Equal("loaded skill", Assert.Single(memoryLoads.Items).ReplyHead);
    }

    /// <summary>
    /// A paired call whose file row is not a KW load does not suppress the OTLP load row: the
    /// file row may win a shared call only when it is itself a load.
    /// </summary>
    [Fact]
    public void PairedOtlpKwSkillLoadListsWhenTheFileRowIsNotALoad()
    {
        InMemoryRelationalStore memory = new();
        SeamSqliteRelationalStore sqlite = NewStore("paired-kw-load-not-file-load");

        WriteRecords(sqlite, memory, OtlpSource,
            Turn("otlp-turn", hasTokens: false, 0),
            Tool("otlp-load", "call_load", "mcp__kw-docs__load_skill", 1));
        WriteRecords(sqlite, memory, FileSource,
            Turn("file-turn", hasTokens: true, 2),
            Tool("file-shell", "call_load", "load_skill", 3));

        SessionKwSkillLoadPageResult sqliteLoads = sqlite.SessionKwSkillLoads(SessionKey, 1, 10);
        SessionKwSkillLoadPageResult memoryLoads = memory.SessionKwSkillLoads(SessionKey, 1, 10);
        Assert.Equal(1, sqliteLoads.Total);
        Assert.Equal(1, memoryLoads.Total);
        Assert.Equal("otlp-load", Assert.Single(sqliteLoads.Items).SpanId);
        Assert.Equal("otlp-load", Assert.Single(memoryLoads.Items).SpanId);
    }

    private SeamSqliteRelationalStore NewStore(string name) =>
        new(Path.Combine(directory.Path, name, "canon.db"), new SqliteCircuitBreaker());

    private static void WriteRecords(
        SeamSqliteRelationalStore sqlite,
        InMemoryRelationalStore memory,
        CollectedSource source,
        params CollectedRecord[] records)
    {
        CollectedBatch batch = new(
            source,
            [new CollectedSession(SessionKey, HarnessId, SessionKey, null, null, [])],
            records,
            []);
        sqlite.WriteBatch(batch);
        memory.WriteBatch(batch);
    }

    private static CollectedRecord Turn(string spanId, bool hasTokens, int minuteOffset) => new(
        RecordId: spanId,
        HarnessId: HarnessId,
        Op: RecordOp.LlmInvoke,
        Kind: RecordKind.Client,
        Name: "llm.invoke",
        StartedAt: Start.AddMinutes(minuteOffset),
        Status: RecordStatus.Ok,
        SessionKey: SessionKey,
        ParentRecordId: null,
        TraceId: null,
        Model: "gpt-5.2-codex",
        EndedAt: null,
        ReportedDurationMs: null,
        Tokens: hasTokens
            ? [new CollectedTokenCount(TokenClass.Input, 100), new CollectedTokenCount(TokenClass.Output, 10)]
            : [],
        ReportedCost: null,
        Parts: [],
        Tool: null,
        Agent: null,
        SkillsInvoked: [],
        AgentInstanceId: null,
        ToolDefinitions: [],
        Signals: new CollectedRecordSignals(null, null, null, null),
        ReportedInputTokens: hasTokens ? 100 : null,
        ReportedOutputTokens: hasTokens ? 10 : null);

    private static CollectedRecord Tool(
        string spanId,
        string callId,
        string toolName,
        int minuteOffset,
        bool succeeded = true,
        string? error = null,
        string? reply = null) => new(
            RecordId: spanId,
            HarnessId: HarnessId,
            Op: RecordOp.ToolInvoke,
            Kind: RecordKind.Internal,
            Name: "tool.invoke",
            StartedAt: Start.AddMinutes(minuteOffset),
            Status: succeeded ? RecordStatus.Ok : RecordStatus.Error,
            SessionKey: SessionKey,
            ParentRecordId: null,
            TraceId: null,
            Model: null,
            EndedAt: null,
            ReportedDurationMs: 100,
            Tokens: [],
            ReportedCost: null,
            Parts: [],
            Tool: new CollectedToolCall(
                CallId: callId,
                ToolName: toolName,
                McpServerName: null,
                McpToolName: null,
                Input: null,
                Result: reply is null ? null : new CollectedToolContent(reply, reply.Length, reply.Length, null, null),
                Succeeded: succeeded,
                Error: error is null ? null : new CollectedError(error, null),
                ExitCode: null),
            Agent: null,
            SkillsInvoked: [],
            AgentInstanceId: null,
            ToolDefinitions: [],
            Signals: new CollectedRecordSignals(null, null, null, null));

    private static void AssertToolFigures(
        IRelationalStoreReader reader,
        int expectedToolCalls,
        string[] expectedInvoked,
        Dictionary<string, int> expectedInvocations)
    {
        SessionSummaryFigure summary = reader.SessionSummaryFigures(SessionKey)!;
        Assert.Equal(expectedToolCalls, summary.ToolCalls);
        Assert.Equal(expectedInvoked, summary.ToolsInvoked);

        SessionToolFigureSet tools = reader.SessionToolFigures(SessionKey);
        Assert.Equal(expectedToolCalls, tools.InvocationCount);
        Assert.Equal(
            expectedInvocations,
            tools.Tools.ToDictionary(static tool => tool.Name, static tool => tool.Invocations));
    }
}
