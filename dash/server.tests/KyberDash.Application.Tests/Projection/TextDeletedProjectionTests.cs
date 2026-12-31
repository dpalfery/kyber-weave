using System.Text.Json;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories;
using KyberDash.Domain;
using Xunit;
using static KyberDash.Application.Tests.Fakes.StoreSeed;
using static KyberDash.Application.Tests.Projection.ProjectionTurns;

namespace KyberDash.Application.Tests.Projection;

/// <summary>
/// What a session's text showed stays after the text is deleted: a later pass cannot work it out again, so it
/// keeps the stored projection until the session's records change.
/// </summary>
public class TextDeletedProjectionTests
{
    private const string Session = "sess-deleted";
    private const string PrefixBreak = "finding-prefix-break-" + Session + "-turn-2";

    private readonly InMemoryRelationalStore store = new();

    /// <summary>Importing any file marks every session for projection. A session without its text is left alone.</summary>
    [Fact]
    public void ImportingAnotherFile_KeepsTheFindingsAndTheContext()
    {
        StoredSessionProjection before = ProjectThenDeleteText();

        store.ReplaceSource(FileBatch("other", Turn("other-1", "other", 0, inputTokens: 5)));
        ProjectionPassReport report = Project();

        Assert.Equal(["other"], report.RebuiltKeys);
        AssertUnchanged(before);
    }

    /// <summary>A new detector version rebuilds every session that still has its text.</summary>
    [Fact]
    public void ANewDetectorVersion_KeepsTheFindingsAndTheContext()
    {
        StoredSessionProjection before = ProjectThenDeleteText();

        store.SetStoreState(new StoreStateView(RelationalStoreVersions.SchemaVersion, RelationalStoreVersions.DetectorVersion - 1));
        ProjectionPassReport report = Project();

        Assert.Equal([Session], report.SkippedKeys);
        Assert.Equal(RelationalStoreVersions.DetectorVersion, store.GetStoreState()?.DetectorVersion);
        AssertUnchanged(before);
    }

    /// <summary>Importing the session's own file brings its text back, so the session is worked out again.</summary>
    [Fact]
    public void ImportingTheSessionAgain_RebuildsItFromTheRestoredText()
    {
        store.ReplaceSource(FileBatch(Session, Turns()));
        StoredSessionProjection before = ProjectThenDeleteText(write: false);
        Assert.Equal(0, store.CountRows("content_part_text"));

        store.ReplaceSource(FileBatch(Session, Turns()));
        ProjectionPassReport report = Project();

        Assert.Equal([Session], report.RebuiltKeys);
        Assert.Equal(0, store.CountRows("record_text_deletion"));
        Assert.Equal(3, store.CountRows("content_part_text"));
        AssertUnchanged(before);
    }

    /// <summary>A session that goes on after its text was deleted keeps its findings and gets new ones.</summary>
    [Fact]
    public void ASessionThatGoesOn_KeepsItsFindingsAndGetsNewOnes()
    {
        _ = ProjectThenDeleteText();

        WriteSession(store, Session,
        [
            Prompted("turn-3", 30, "System prompt three.", [new CollectedToolDefinition(0, "web_search", "fs", 80)]),
            Prompted("turn-4", 31, "System prompt four."),
        ]);
        ProjectionPassReport report = Project();

        Assert.Equal([Session], report.RebuiltKeys);
        Assert.Equal(4, ((IProjectionStore)store).GetSessionProjection(Session)!.Turns.Count);
        Assert.Equal([PrefixBreak, "finding-prefix-break-" + Session + "-turn-4"], FindingIds());
    }

    /// <summary>Another process deletes the text after a pass chose to rebuild the session.</summary>
    [Fact]
    public void TextDeletedWhileAPassRuns_KeepsTheFindingsAndTheContext()
    {
        WriteSession(store, Session, Turns());
        _ = Project();
        StoredSessionProjection before = ((IProjectionStore)store).GetSessionProjection(Session)!;
        store.SetStoreState(new StoreStateView(RelationalStoreVersions.SchemaVersion, RelationalStoreVersions.DetectorVersion - 1));

        ProjectionPassReport report = Project(new DeletingReader(store, () => Assert.Equal(3, DeleteText())));

        Assert.Equal([Session], report.SkippedKeys);
        Assert.Empty(report.RebuiltKeys);
        AssertUnchanged(before);
    }

    /// <summary>A tool reported as never used is no longer reported once the session uses it.</summary>
    [Fact]
    public void AToolUsedAfterTheTextWasDeleted_DropsItsDormantFinding()
    {
        const string Dormant = "finding-dormant-tool-web_search-" + Session;
        CollectedToolDefinition[] definitions = [new(0, "web_search", "fs", 80)];
        WriteSession(store, Session, [.. Enumerable.Range(1, 3).Select(index => Prompted($"turn-{index}", index, "Same prompt.", definitions))]);
        _ = Project();
        Assert.Contains(Dormant, FindingIds());
        Assert.Equal(3, DeleteText());

        WriteSession(store, Session,
        [
            Turn(
                "call-1",
                Session,
                9,
                name: "web_search",
                op: RecordOp.ToolInvoke,
                model: null,
                tool: new CollectedToolCall("call-1", "web_search", null, null, null, null, Succeeded: true, Error: null, ExitCode: null)),
        ]);
        _ = Project();

        Assert.DoesNotContain(Dormant, FindingIds());
    }

    /// <summary>
    /// A second harness that uses the same key gives the session a new id per harness, and none of them can store a
    /// projection. What the deleted text showed stays under the old id.
    /// </summary>
    [Fact]
    public void ASecondHarnessWithTheSameKey_KeepsTheFindingsAndTheContext()
    {
        StoredSessionProjection before = ProjectThenDeleteText();

        WriteSession(store, Session, [Turn("codex-1", Session, 0, inputTokens: 5) with { HarnessId = "codex" }], "codex");
        ProjectionPassReport report = Project();

        Assert.Equal(0, report.Pruned);
        AssertUnchanged(before);
    }

    /// <summary>With its text such a session can be worked out again, so nothing out of date stays under the old id.</summary>
    [Fact]
    public void ASecondHarnessWithTheSameKey_WhileTheTextIsStored_RemovesTheOldProjection()
    {
        WriteSession(store, Session, Turns());
        _ = Project();
        Assert.Single(store.SessionHeadersByKeys([Session]));

        WriteSession(store, Session, [Turn("codex-1", Session, 0, inputTokens: 5) with { HarnessId = "codex" }], "codex");
        _ = Project();

        Assert.Empty(store.SessionHeadersByKeys([Session]));
    }

    /// <summary>Only a session that has a projection is left alone. One without gets what can still be worked out.</summary>
    [Fact]
    public void TextDeletedBeforeTheFirstProjection_TheSessionIsStillProjected()
    {
        WriteSession(store, Session, Turns());
        Assert.NotEqual(0, DeleteText());

        ProjectionPassReport report = Project();

        Assert.Equal([Session], report.RebuiltKeys);
        Assert.Single(store.SessionHeadersByKeys([Session]));
    }

    /// <summary>A stored finding goes when its evidence left, when a figure decides it, or when a record contradicts it.</summary>
    [Fact]
    public void JoinFindings_KeepsOnlyWhatStillHolds()
    {
        CanonicalRecord[] records =
        [
            Canonical("turn-1", "llm.invoke", "chat"),
            Canonical("call-1", "tool.invoke", "web_search"),
            Canonical("call-2", "tool.invoke", "Skill") with { Raw = Arguments("""{"skill":"used-skill"}""") },
            Canonical("turn-2", "llm.invoke", "chat") with
            {
                Content = new Dictionary<string, string>(StringComparer.Ordinal) { ["conversation_history"] = "Please use Named_Tool now. I have already tried." },
            },
        ];
        StoredFinding[] stored =
        [
            Finding("kept", "prefix-cache-break", "turn-1"),
            Finding("evidence-left", "prefix-cache-break", "turn-1", "gone"),
            Finding("no-evidence", "prefix-cache-break"),
            Finding("old-peak", "compaction-hazard", "turn-1"),
            Finding("finding-dormant-tool-web_search-" + Session, "dormant-tool-schema", "turn-1"),
            Finding("finding-dormant-tool-named_tool-" + Session, "dormant-tool-schema", "turn-1"),
            Finding("finding-dormant-tool-read-" + Session, "dormant-tool-schema", "turn-1"),
            Finding("finding-inactive-skill-used-skill-" + Session, "inactive-skill-reference", "turn-1"),
            Finding("finding-inactive-skill-other-" + Session, "inactive-skill-reference", "turn-1"),
        ];
        StoredFinding[] detected =
        [
            Finding("kept", "prefix-cache-break", "call-1"),
            Finding("new-peak", "compaction-hazard", "turn-1"),
            Finding("guess", "dormant-tool-schema", "turn-1"),
            Finding("guess-skill", "inactive-skill-reference", "turn-1"),
        ];

        IReadOnlyList<StoredFinding> joined = TextDeletion.JoinFindings(stored, detected, records, Session);

        Assert.Equal([stored[0], stored[6], stored[8], detected[1]], joined);
    }

    private static CanonicalRecord Canonical(string spanId, string op, string name) => new()
    {
        SpanId = spanId,
        Op = op,
        Name = name,
        Harness = "claude-code",
        Source = "otlp",
        Kind = "client",
        Status = "ok",
        Timestamp = "2026-11-19T12:00:00Z",
        Tokens = new TokenUsage(0, 0, 0, 0, 0, 0),
        Content = new Dictionary<string, string>(StringComparer.Ordinal),
        Cost = new CostBlock(CostBasis.Published, CostStatus.NoRate),
    };

    private static Dictionary<string, JsonElement> Arguments(string json) =>
        new(StringComparer.Ordinal) { ["arguments"] = JsonDocument.Parse(json).RootElement.Clone() };

    private static StoredFinding Finding(string id, string detectorId, params string[] evidence) => new(
        id,
        detectorId,
        "Title",
        "Mechanism",
        "high",
        "Recommendation",
        "Caveat",
        1,
        [.. evidence.Select(static spanId => new FindingEvidenceLink(spanId, 0, "Evidence"))],
        SessionId: Session);

    private int DeleteText() => store.DeleteSessionText(Session, DateTimeOffset.MaxValue, store.GetWriteMarker());

    private StoredSessionProjection ProjectThenDeleteText(bool write = true)
    {
        if (write)
        {
            WriteSession(store, Session, Turns());
        }

        _ = Project();
        Assert.Contains(PrefixBreak, FindingIds());
        StoredSessionProjection before = ((IProjectionStore)store).GetSessionProjection(Session)!;
        Assert.Equal(3, DeleteText());
        return before;
    }

    private void AssertUnchanged(StoredSessionProjection before)
    {
        StoredSessionProjection after = ((IProjectionStore)store).GetSessionProjection(Session)!;
        Assert.Equivalent(before, after, strict: true);
        Assert.Equal([PrefixBreak], FindingIds());
    }

    private string[] FindingIds() =>
        [.. ((IProjectionStore)store).ListFindings(sessionId: Session).Select(static finding => finding.FindingId).Order(StringComparer.Ordinal)];

    private ProjectionPassReport Project(IRelationalStoreReader? reader = null) =>
        new CanonSessionProjectorEngine(reader ?? store, store, store, new FakePricingRepository(), new FakeTextTokenizer()).ProjectIncremental();

    private static CollectedRecord[] Turns() =>
    [
        Prompted("turn-1", 0, "System prompt one."),
        Turn(
            "turn-2",
            Session,
            1,
            inputTokens: 200,
            parts:
            [
                TextPart(0, ContentBucket.SystemPrompt, "System prompt two."),
                TextPart(1, ContentBucket.ConversationHistory, "Please fix the login page."),
            ]),
    ];

    private static CollectedRecord Prompted(
        string spanId,
        int minute,
        string systemPrompt,
        IReadOnlyList<CollectedToolDefinition>? definitions = null) =>
        Turn(spanId, Session, minute, inputTokens: 100, parts: [TextPart(0, ContentBucket.SystemPrompt, systemPrompt)], definitions: definitions);

    private static CollectedBatch FileBatch(string sessionKey, params CollectedRecord[] records) => new(
        Source: new CollectedSource("claude-code", SourceKind.File, $"/transcripts/{sessionKey}.jsonl"),
        Sessions: [new CollectedSession(sessionKey, "claude-code", sessionKey, Workspace: null, Title: null, ReportedUsage: [])],
        Records: records,
        Problems: []);

    /// <summary>Deletes text right after a pass counted the records of each session, which is what it plans from.</summary>
    private sealed class DeletingReader(IRelationalStoreReader inner, Action delete) : DelegatingRelationalStoreReader(inner)
    {
        public override IReadOnlyList<StoredSessionAttribution> SessionAttributions()
        {
            IReadOnlyList<StoredSessionAttribution> attributions = base.SessionAttributions();
            delete();
            return attributions;
        }
    }
}
