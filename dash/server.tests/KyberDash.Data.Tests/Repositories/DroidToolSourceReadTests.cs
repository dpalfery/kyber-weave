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
/// The Factory source-precedence rule over the stored reads: a Droid session captured by both the
/// plugin (OTLP) and its transcript file counts each tool call once, from the file's tool records
/// when the transcript has any and from the plugin's otherwise. Every other session is unchanged.
/// </summary>
[Collection(CanonPricingStatics.Name)]
public sealed class DroidToolSourceReadTests : IDisposable
{
    private const string SessionKey = "droid-paired";

    private static readonly CollectedSource DroidFileSource =
        new("droid", SourceKind.File, "/home/dev/.factory/sessions/repo/droid-paired.jsonl");

    private static readonly CollectedSource DroidPluginSource =
        new("droid", SourceKind.Otlp, "kyberdash-factory-plugin");

    private static readonly DateTimeOffset Start = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory directory = new();

    /// <inheritdoc />
    public void Dispose()
    {
        directory.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// A paired session whose transcript carries tool records counts the file's calls once: the
    /// summary and tools reads must not add the plugin's copies of the same calls.
    /// </summary>
    [Fact]
    public void PairedSessionWithFileToolRecordsCountsTheFileCallsOnce()
    {
        InMemoryRelationalStore memory = new();
        SeamSqliteRelationalStore sqlite = NewStore("paired-file-tools");

        WriteRecords(sqlite, memory, DroidPluginSource,
            PluginTurn("plugin-turn"),
            Tool("plugin-tool-1", "write_file", 2),
            Tool("plugin-tool-2", "write_file", 3),
            Tool("plugin-tool-3", "list", 4));
        WriteRecords(sqlite, memory, DroidFileSource,
            FileTurn("file-turn"),
            Tool("file-tool-1", "read_file", 5),
            Tool("file-tool-2", "read_file", 6),
            Tool("file-tool-3", "grep", 7));

        AssertToolFigures(sqlite, expectedToolCalls: 3, expectedInvoked: ["read_file", "grep"], expectedInvocations: new() { ["read_file"] = 2, ["grep"] = 1 });
        AssertToolFigures(memory, expectedToolCalls: 3, expectedInvoked: ["read_file", "grep"], expectedInvocations: new() { ["read_file"] = 2, ["grep"] = 1 });
    }

    /// <summary>
    /// A paired session whose transcript carries no tool record keeps the plugin's calls, once.
    /// </summary>
    [Fact]
    public void PairedSessionWithoutFileToolRecordsCountsThePluginCallsOnce()
    {
        InMemoryRelationalStore memory = new();
        SeamSqliteRelationalStore sqlite = NewStore("paired-no-file-tools");

        WriteRecords(sqlite, memory, DroidPluginSource,
            PluginTurn("plugin-turn"),
            Tool("plugin-tool-1", "write_file", 2),
            Tool("plugin-tool-2", "write_file", 3),
            Tool("plugin-tool-3", "list", 4));
        WriteRecords(sqlite, memory, DroidFileSource, FileTurn("file-turn"));

        AssertToolFigures(sqlite, expectedToolCalls: 3, expectedInvoked: ["write_file", "list"], expectedInvocations: new() { ["write_file"] = 2, ["list"] = 1 });
        AssertToolFigures(memory, expectedToolCalls: 3, expectedInvoked: ["write_file", "list"], expectedInvocations: new() { ["write_file"] = 2, ["list"] = 1 });
    }

    /// <summary>An unpaired plugin-only session keeps every plugin call.</summary>
    [Fact]
    public void PluginOnlySessionCountsItsOwnCalls()
    {
        InMemoryRelationalStore memory = new();
        SeamSqliteRelationalStore sqlite = NewStore("plugin-only");

        WriteRecords(sqlite, memory, DroidPluginSource,
            PluginTurn("plugin-turn"),
            Tool("plugin-tool-1", "write_file", 2),
            Tool("plugin-tool-2", "write_file", 3),
            Tool("plugin-tool-3", "list", 4));

        AssertToolFigures(sqlite, expectedToolCalls: 3, expectedInvoked: ["write_file", "list"], expectedInvocations: new() { ["write_file"] = 2, ["list"] = 1 });
        AssertToolFigures(memory, expectedToolCalls: 3, expectedInvoked: ["write_file", "list"], expectedInvocations: new() { ["write_file"] = 2, ["list"] = 1 });
    }

    /// <summary>An unpaired file-only session keeps every file call.</summary>
    [Fact]
    public void FileOnlySessionCountsItsOwnCalls()
    {
        InMemoryRelationalStore memory = new();
        SeamSqliteRelationalStore sqlite = NewStore("file-only");

        WriteRecords(sqlite, memory, DroidFileSource,
            FileTurn("file-turn"),
            Tool("file-tool-1", "read_file", 2),
            Tool("file-tool-2", "read_file", 3),
            Tool("file-tool-3", "grep", 4));

        AssertToolFigures(sqlite, expectedToolCalls: 3, expectedInvoked: ["read_file", "grep"], expectedInvocations: new() { ["read_file"] = 2, ["grep"] = 1 });
        AssertToolFigures(memory, expectedToolCalls: 3, expectedInvoked: ["read_file", "grep"], expectedInvocations: new() { ["read_file"] = 2, ["grep"] = 1 });
    }

    /// <summary>
    /// A paired session's KW skill load page follows the same source choice: one load recorded by
    /// both sources lists once, from the file.
    /// </summary>
    [Fact]
    public void PairedSessionListsAKwSkillLoadOnceFromTheFile()
    {
        InMemoryRelationalStore memory = new();
        SeamSqliteRelationalStore sqlite = NewStore("paired-kw-load");

        WriteRecords(sqlite, memory, DroidPluginSource,
            PluginTurn("plugin-turn"),
            Tool("plugin-load", "mcp__kw-docs__load_skill", 2));
        WriteRecords(sqlite, memory, DroidFileSource,
            FileTurn("file-turn"),
            Tool("file-load", "mcp__kw-docs__load_skill", 3));

        SessionKwSkillLoadPageResult sqliteLoads = sqlite.SessionKwSkillLoads(SessionKey, 1, 10);
        SessionKwSkillLoadPageResult memoryLoads = memory.SessionKwSkillLoads(SessionKey, 1, 10);
        Assert.Equal(1, sqliteLoads.Total);
        Assert.Equal(1, memoryLoads.Total);
        Assert.Equal("file-load", Assert.Single(sqliteLoads.Items).SpanId);
        Assert.Equal("file-load", Assert.Single(memoryLoads.Items).SpanId);
    }

    /// <summary>
    /// A paired session whose plugin and file rows carry the same call ids counts the file's calls
    /// once: the Droid source choice runs first, so the plugin row it drops cannot also drop the
    /// file row that shares its call id.
    /// </summary>
    [Fact]
    public void PairedSessionWithSharedCallIdsCountsTheFileCallsOnce()
    {
        InMemoryRelationalStore memory = new();
        SeamSqliteRelationalStore sqlite = NewStore("paired-shared-call-ids");

        WriteRecords(sqlite, memory, DroidPluginSource,
            PluginTurn("plugin-turn"),
            Tool("plugin-tool-1", "read_file", 2, callId: "call-1"),
            Tool("plugin-tool-2", "read_file", 3, callId: "call-2"),
            Tool("plugin-load", "mcp__kw-docs__load_skill", 4, callId: "call-3"));
        WriteRecords(sqlite, memory, DroidFileSource,
            FileTurn("file-turn"),
            Tool("file-tool-1", "read_file", 5, callId: "call-1"),
            Tool("file-tool-2", "read_file", 6, callId: "call-2"),
            Tool("file-load", "mcp__kw-docs__load_skill", 7, callId: "call-3"));

        AssertToolFigures(
            sqlite,
            expectedToolCalls: 3,
            expectedInvoked: ["read_file", "mcp__kw-docs__load_skill"],
            expectedInvocations: new() { ["read_file"] = 2, ["mcp__kw-docs__load_skill"] = 1 });
        AssertToolFigures(
            memory,
            expectedToolCalls: 3,
            expectedInvoked: ["read_file", "mcp__kw-docs__load_skill"],
            expectedInvocations: new() { ["read_file"] = 2, ["mcp__kw-docs__load_skill"] = 1 });

        SessionKwSkillLoadPageResult sqliteLoads = sqlite.SessionKwSkillLoads(SessionKey, 1, 10);
        SessionKwSkillLoadPageResult memoryLoads = memory.SessionKwSkillLoads(SessionKey, 1, 10);
        Assert.Equal(1, sqliteLoads.Total);
        Assert.Equal(1, memoryLoads.Total);
        Assert.Equal("file-load", Assert.Single(sqliteLoads.Items).SpanId);
        Assert.Equal("file-load", Assert.Single(memoryLoads.Items).SpanId);
    }

    /// <summary>
    /// The KW skill-load pairing ignores rows the Droid source choice excluded, so another
    /// harness's file row cannot suppress the Droid plugin load that shares its call id.
    /// </summary>
    [Fact]
    public void PairedSessionIgnoresSourceChoiceExcludedRowsWhenPairingKwSkillLoads()
    {
        InMemoryRelationalStore memory = new();
        SeamSqliteRelationalStore sqlite = NewStore("paired-kw-load-excluded-row");

        WriteRecords(sqlite, memory, DroidPluginSource,
            PluginTurn("plugin-turn"),
            Tool("plugin-load", "mcp__kw-docs__load_skill", 2, callId: "call-load"));
        WriteRecords(sqlite, memory, DroidFileSource,
            FileTurn("file-turn"));
        WriteRecords(sqlite, memory, new CollectedSource("claude-code", SourceKind.File, "/home/dev/.claude/projects/repo/sess.jsonl"), "claude-code",
            FileTurn("claude-file-turn", "claude-code"),
            Tool("claude-tool", "shell", 4, "claude-code", callId: "call-load"));

        SessionKwSkillLoadPageResult sqliteLoads = sqlite.SessionKwSkillLoads(SessionKey, 1, 10);
        SessionKwSkillLoadPageResult memoryLoads = memory.SessionKwSkillLoads(SessionKey, 1, 10);
        Assert.Equal(1, sqliteLoads.Total);
        Assert.Equal(1, memoryLoads.Total);
        Assert.Equal("plugin-load", Assert.Single(sqliteLoads.Items).SpanId);
        Assert.Equal("plugin-load", Assert.Single(memoryLoads.Items).SpanId);
    }

    /// <summary>
    /// A paired session of any other harness keeps every row: the Factory source-precedence rule is
    /// inert for a harness it does not name.
    /// </summary>
    [Fact]
    public void AnotherHarnessCountsBothSourcesCalls()
    {
        InMemoryRelationalStore memory = new();
        SeamSqliteRelationalStore sqlite = NewStore("other-harness");

        WriteRecords(sqlite, memory, new CollectedSource("claude-code", SourceKind.Otlp, "otlp:claude-code"), "claude-code",
            PluginTurn("claude-turn", "claude-code"),
            Tool("claude-tool-1", "read_file", 2, "claude-code"),
            Tool("claude-tool-2", "read_file", 3, "claude-code"),
            Tool("claude-tool-3", "grep", 4, "claude-code"));
        WriteRecords(sqlite, memory, new CollectedSource("claude-code", SourceKind.File, "/home/dev/.claude/projects/repo/sess.jsonl"), "claude-code",
            FileTurn("claude-file-turn", "claude-code"),
            Tool("claude-file-tool-1", "read_file", 5, "claude-code"),
            Tool("claude-file-tool-2", "read_file", 6, "claude-code"),
            Tool("claude-file-tool-3", "grep", 7, "claude-code"));

        AssertToolFigures(sqlite, expectedToolCalls: 6, expectedInvoked: ["read_file", "grep"], expectedInvocations: new() { ["read_file"] = 4, ["grep"] = 2 });
        AssertToolFigures(memory, expectedToolCalls: 6, expectedInvoked: ["read_file", "grep"], expectedInvocations: new() { ["read_file"] = 4, ["grep"] = 2 });
    }

    private SeamSqliteRelationalStore NewStore(string name) =>
        new(Path.Combine(directory.Path, name, "canon.db"), new SqliteCircuitBreaker());

    private static void WriteRecords(
        SeamSqliteRelationalStore sqlite,
        InMemoryRelationalStore memory,
        CollectedSource source,
        params CollectedRecord[] records) =>
        WriteRecords(sqlite, memory, source, "droid", records);

    private static void WriteRecords(
        SeamSqliteRelationalStore sqlite,
        InMemoryRelationalStore memory,
        CollectedSource source,
        string harnessId,
        params CollectedRecord[] records)
    {
        CollectedBatch batch = new(
            source,
            [new CollectedSession(SessionKey, harnessId, SessionKey, null, null, [])],
            records,
            []);
        sqlite.WriteBatch(batch);
        memory.WriteBatch(batch);
    }

    private static CollectedRecord PluginTurn(string spanId, string harnessId = "droid") => Turn(spanId, hasTokens: false, 0, harnessId);

    private static CollectedRecord FileTurn(string spanId, string harnessId = "droid") => Turn(spanId, hasTokens: true, 1, harnessId);

    private static CollectedRecord Turn(string spanId, bool hasTokens, int minuteOffset, string harnessId = "droid") => new(
        RecordId: spanId,
        HarnessId: harnessId,
        Op: RecordOp.LlmInvoke,
        Kind: RecordKind.Client,
        Name: "llm.invoke",
        StartedAt: Start.AddMinutes(minuteOffset),
        Status: RecordStatus.Ok,
        SessionKey: SessionKey,
        ParentRecordId: null,
        TraceId: null,
        Model: "claude-sonnet-4-6",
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
        string toolName,
        int minuteOffset,
        string harnessId = "droid",
        string? callId = null) => new(
        RecordId: spanId,
        HarnessId: harnessId,
        Op: RecordOp.ToolInvoke,
        Kind: RecordKind.Internal,
        Name: "tool.invoke",
        StartedAt: Start.AddMinutes(minuteOffset),
        Status: RecordStatus.Ok,
        SessionKey: SessionKey,
        ParentRecordId: null,
        TraceId: null,
        Model: null,
        EndedAt: null,
        ReportedDurationMs: null,
        Tokens: [],
        ReportedCost: null,
        Parts: [],
        Tool: new CollectedToolCall(
            CallId: callId ?? spanId,
            ToolName: toolName,
            McpServerName: null,
            McpToolName: null,
            Input: null,
            Result: null,
            Succeeded: true,
            Error: null,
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
