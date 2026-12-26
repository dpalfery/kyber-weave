using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Domain;

namespace KyberDash.Application.Tests.Fakes;

/// <summary>Builds and writes the collected sessions and content parts tests seed a store with.</summary>
public static class StoreSeed
{
    /// <summary>Writes one session and its records as a single OTLP batch from the harness.</summary>
    /// <param name="store">Store to write to.</param>
    /// <param name="sessionKey">Session key, also used as the native session id.</param>
    /// <param name="records">Records of the session.</param>
    /// <param name="harnessId">Harness that reported the session.</param>
    /// <param name="title">Session title, or <see langword="null"/>.</param>
    /// <param name="workspace">Session workspace, or <see langword="null"/>.</param>
    public static void WriteSession(
        IRelationalStoreWriter store,
        string sessionKey,
        IReadOnlyList<CollectedRecord> records,
        string harnessId = "claude-code",
        string? title = null,
        CollectedWorkspace? workspace = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        store.WriteBatch(new CollectedBatch(
            Source: new CollectedSource(harnessId, SourceKind.Otlp, "otlp:" + harnessId),
            Sessions:
            [
                new CollectedSession(
                    SessionKey: sessionKey,
                    HarnessId: harnessId,
                    NativeSessionId: sessionKey,
                    Workspace: workspace,
                    Title: title,
                    ReportedUsage: []),
            ],
            Records: records,
            Problems: []));
    }

    /// <summary>Builds a workspace on a branch of a repository.</summary>
    /// <param name="repository">Repository name.</param>
    /// <param name="branch">Branch name.</param>
    /// <returns>The workspace.</returns>
    public static CollectedWorkspace Workspace(string repository, string branch) =>
        new("/tmp/working-directory", repository, branch);

    /// <summary>Builds a content part holding plain text.</summary>
    /// <param name="position">Zero-based part position.</param>
    /// <param name="bucket">Content bucket.</param>
    /// <param name="text">Part text.</param>
    /// <param name="role">Message role, or <see langword="null"/>.</param>
    /// <param name="resident">Whether the part stays in context, or <see langword="null"/>.</param>
    /// <param name="reportedTokens">Token count the harness reported for the part, or <see langword="null"/>.</param>
    /// <returns>The part.</returns>
    public static CollectedContentPart TextPart(
        int position,
        ContentBucket bucket,
        string text,
        string? role = null,
        bool? resident = null,
        long? reportedTokens = null) =>
        new(
            Position: position,
            Bucket: bucket,
            PlainText: text,
            Withheld: null,
            ReportedTokens: reportedTokens,
            Server: null,
            Role: role,
            Resident: resident,
            OriginalUtf8BytesWhenTruncated: null);

    /// <summary>Builds a minimal Claude Code model call with ten input tokens.</summary>
    /// <param name="spanId">Record id.</param>
    /// <param name="sessionKey">Session key, or <see langword="null"/> for a record without one.</param>
    /// <returns>The record.</returns>
    public static CollectedRecord Record(string spanId, string? sessionKey) => new(
        RecordId: spanId,
        HarnessId: "claude-code",
        Op: RecordOp.LlmInvoke,
        Kind: RecordKind.Client,
        Name: "llm.invoke",
        StartedAt: new DateTimeOffset(2026, 11, 14, 10, 0, 0, TimeSpan.Zero),
        Status: RecordStatus.Ok,
        SessionKey: sessionKey,
        ParentRecordId: null,
        TraceId: null,
        Model: null,
        EndedAt: null,
        ReportedDurationMs: 100,
        Tokens: [new CollectedTokenCount(TokenClass.Input, 10)],
        ReportedCost: null,
        Parts: [],
        Tool: null,
        Agent: null,
        SkillsInvoked: [],
        AgentInstanceId: null,
        ToolDefinitions: [],
        Signals: new CollectedRecordSignals(ErrorMessage: null, EditFailures: null, CorrectionRule: null, DeclaredContextWindow: null));
}
