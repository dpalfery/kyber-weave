using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Core.Resilience;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories;
using KyberDash.Data.Tokenization;
using KyberDash.Domain;
using Xunit;
using static KyberDash.Application.Tests.Fakes.StoreSeed;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>
/// Deleting captured text removes the words and nothing else, in the SQLite store and in
/// <see cref="InMemoryRelationalStore"/> alike.
/// </summary>
public sealed class TextRetentionStoreTests : IDisposable
{
    private const string Session = "sess-text";
    private const string Prompt = "Please rename the café helper and run the tests again.";
    private const string CutPrompt = "The start of a very long prompt";

    private static readonly DateTimeOffset Cutoff = new(2026, 11, 14, 0, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory directory = new();

    /// <inheritdoc />
    public void Dispose() => directory.Dispose();

    [Fact]
    public void SessionsWithTextIdleSince_ListsSessionsWithTextAndNoLaterRecord()
    {
        foreach ((IRelationalStoreWriter writer, ITextRetentionStore retention, _) in Stores())
        {
            WriteSession(writer, "idle", [Prompted("idle-1", Cutoff.AddDays(-9), "idle"), ToolCall("idle-2", Cutoff.AddTicks(-1), "idle")]);
            WriteSession(writer, "tool-only", [ToolCall("tool-1", Cutoff.AddDays(-9), "tool-only")]);
            WriteSession(writer, "active", [Prompted("active-1", Cutoff.AddDays(-9), "active"), Record("active-2", "active") with { StartedAt = Cutoff }]);
            WriteSession(writer, "no-text", [Record("bare", "no-text") with { StartedAt = Cutoff.AddDays(-9) }]);

            Assert.Equal(["idle", "tool-only"], retention.SessionsWithTextIdleSince(Cutoff));
        }
    }

    [Fact]
    public void DeleteSessionText_MarksEveryRecordOfTheSession_UntilAnImportReplacesThem()
    {
        foreach ((IRelationalStoreWriter writer, ITextRetentionStore retention, IRelationalStoreReader reader) in Stores())
        {
            CollectedBatch file = new(
                new CollectedSource("claude-code", SourceKind.File, "/transcripts/a.jsonl"),
                [new CollectedSession(Session, "claude-code", Session, Workspace: null, Title: null, ReportedUsage: [])],
                [Prompted("old", Cutoff.AddDays(-2)), Record("bare", Session) with { StartedAt = Cutoff.AddDays(-2) }],
                []);
            writer.ReplaceSource(file);
            WriteSession(writer, "other", [Prompted("other-1", Cutoff.AddDays(-2), "other")]);

            _ = Delete(retention, Session);
            Assert.Equal(
                [new StoredSessionAttribution("other", "claude-code", 1), new StoredSessionAttribution(Session, "claude-code", 2, 2, 2)],
                reader.SessionAttributions());

            writer.ReplaceSource(file);
            Assert.Equal(new StoredSessionAttribution(Session, "claude-code", 2), reader.SessionAttributions()[1]);
        }
    }

    [Fact]
    public void DeleteTextOutsideSessions_TouchesOnlyOldRecordsOutsideAnySession()
    {
        foreach ((IRelationalStoreWriter writer, ITextRetentionStore retention, IRelationalStoreReader reader) in Stores())
        {
            WriteSession(writer, Session,
            [
                Prompted("in-session", Cutoff.AddDays(-2)),
                Prompted("loose-old", Cutoff.AddDays(-2), sessionKey: null),
                Prompted("loose-new", Cutoff, sessionKey: null),
            ]);

            string[] all = ["in-session", "loose-old", "loose-new"];
            long marker = ((IOperationalStore)retention).GetWriteMarker();
            Assert.Equal(["loose-old"], retention.RecordsWithTextOutsideSessions(Cutoff));
            Assert.Equal(0, retention.DeleteTextOutsideSessions(all, Cutoff, marker - 1));
            Assert.Equal(2, retention.DeleteTextOutsideSessions(all, Cutoff, marker));
            Assert.Empty(retention.RecordsWithTextOutsideSessions(Cutoff));

            // The record at the cutoff still had both of its texts.
            Assert.Equal(["loose-new"], retention.RecordsWithTextOutsideSessions(Cutoff.AddTicks(1)));
            Assert.Equal(2, retention.DeleteTextOutsideSessions(all, Cutoff.AddTicks(1), marker));
            Assert.All(Assert.Single(reader.SessionRecordsForRebuild(Session)).Parts, static part => Assert.NotNull(part.PlainText));
        }
    }

    [Fact]
    public void DeleteSessionText_KeepsTheSizeAndTheTokenCountOfEachPart()
    {
        foreach ((IRelationalStoreWriter writer, ITextRetentionStore retention, IRelationalStoreReader reader) in Stores())
        {
            WriteSession(writer, Session, [Prompted("old", Cutoff.AddDays(-1))]);

            Assert.Equal(2, Delete(retention, Session));

            IReadOnlyList<CollectedContentPart> parts = Assert.Single(reader.SessionRecordsForRebuild(Session)).Parts;
            TokenCount whole = LocalTextTokenizer.Shared.Count(Prompt, "gpt-4o");
            TokenCount cut = LocalTextTokenizer.Shared.Count(CutPrompt, "gpt-4o");
            Assert.Equal(
                [
                    new CollectedWithheldText(Prompt.Length + 1, Prompt.Length, whole.Count, whole.Tokenizer, whole.IsModelOwn),
                    new CollectedWithheldText(90_000, CutPrompt.Length, cut.Count, cut.Tokenizer, cut.IsModelOwn),
                ],
                parts.Select(static part => part.Withheld));
            Assert.All(parts, static part => Assert.Null(part.PlainText));
            Assert.Equal(["user", "user"], parts.Select(static part => part.Role));
            Assert.Equal(90_000, parts[1].OriginalUtf8BytesWhenTruncated);
            Assert.Empty(retention.SessionsWithTextIdleSince(Cutoff));
        }
    }

    [Fact]
    public void DeleteSessionText_RemovesToolTextAndKeepsItsSizeAndFingerprint()
    {
        foreach ((IRelationalStoreWriter writer, ITextRetentionStore retention, IRelationalStoreReader reader) in Stores())
        {
            CollectedRecord call = ToolCall("call", Cutoff.AddDays(-1));
            WriteSession(writer, Session, [call]);

            Assert.Equal(2, Delete(retention, Session));

            CollectedToolCall? stored = Assert.Single(reader.SessionRecordsForRebuild(Session)).Tool;
            Assert.Equal(call.Tool!.Input! with { PlainText = null }, stored?.Input);
            Assert.Equal(call.Tool.Result! with { PlainText = null }, stored?.Result);
        }
    }

    [Fact]
    public void DeleteSessionText_LeavesOtherSessionsTokensAndTheWriteMarkerAlone()
    {
        foreach ((IRelationalStoreWriter writer, ITextRetentionStore retention, IRelationalStoreReader reader) in Stores())
        {
            IOperationalStore operational = (IOperationalStore)retention;
            WriteSession(writer, "kept", [Prompted("kept-1", Cutoff.AddDays(-2), "kept")]);
            WriteSession(writer, Session, [Prompted("old", Cutoff.AddDays(-1))]);
            CollectedRecord keptBefore = Assert.Single(reader.SessionRecordsForRebuild("kept"));
            CollectedRecord oldBefore = Assert.Single(reader.SessionRecordsForRebuild(Session));
            long marker = operational.GetWriteMarker();

            _ = Delete(retention, Session);

            Assert.Equal(keptBefore.Parts, Assert.Single(reader.SessionRecordsForRebuild("kept")).Parts);
            Assert.Equal(oldBefore.Tokens, Assert.Single(reader.SessionRecordsForRebuild(Session)).Tokens);
            Assert.Equal(marker, operational.GetWriteMarker());
        }
    }

    [Fact]
    public void DeleteSessionText_ASecondTime_DeletesNothingAndKeepsTheCount()
    {
        foreach ((IRelationalStoreWriter writer, ITextRetentionStore retention, IRelationalStoreReader reader) in Stores())
        {
            WriteSession(writer, Session, [Prompted("old", Cutoff.AddDays(-1))]);
            _ = Delete(retention, Session);
            CollectedContentPart[] once = [.. Assert.Single(reader.SessionRecordsForRebuild(Session)).Parts];

            Assert.Equal(0, Delete(retention, Session));
            Assert.Equal(0, Delete(retention, "not-stored"));
            Assert.Equal(once, Assert.Single(reader.SessionRecordsForRebuild(Session)).Parts);
        }
    }

    [Fact]
    public void DeleteSessionText_ForASessionThatWentOn_DeletesNothing()
    {
        foreach ((IRelationalStoreWriter writer, ITextRetentionStore retention, IRelationalStoreReader reader) in Stores())
        {
            WriteSession(writer, Session, [Prompted("old", Cutoff.AddDays(-1)), Record("new", Session) with { StartedAt = Cutoff }]);

            Assert.Equal(0, Delete(retention, Session));

            AssertNothingDeleted(reader);
        }
    }

    [Fact]
    public void DeleteSessionText_WhenARecordWasWrittenSinceTheCheck_DeletesNothing()
    {
        foreach ((IRelationalStoreWriter writer, ITextRetentionStore retention, IRelationalStoreReader reader) in Stores())
        {
            WriteSession(writer, Session, [Prompted("old", Cutoff.AddDays(-2))]);
            long checkedMarker = ((IOperationalStore)retention).GetWriteMarker();
            WriteSession(writer, Session, [ToolCall("late", Cutoff.AddDays(-1))]);

            Assert.Equal(0, retention.DeleteSessionText(Session, Cutoff, checkedMarker));

            AssertNothingDeleted(reader);
        }
    }

    [Fact]
    public void AttributionsOfSession_AnswersAsTheListOfAllSessionsDoes()
    {
        foreach ((IRelationalStoreWriter writer, ITextRetentionStore retention, IRelationalStoreReader reader) in Stores())
        {
            WriteSession(writer, "other", [Prompted("other-1", Cutoff.AddDays(-2), "other")]);
            WriteSession(writer, Session, [Prompted("old", Cutoff.AddDays(-2)), ToolCall("call", Cutoff.AddDays(-1))]);
            _ = Delete(retention, Session);
            WriteSession(writer, Session, [Prompted("new", Cutoff)]);

            Assert.Equal([new StoredSessionAttribution(Session, "claude-code", 3, 2, 2)], reader.AttributionsOfSession(Session));
            Assert.Equal(reader.SessionAttributions(), [.. reader.AttributionsOfSession("other"), .. reader.AttributionsOfSession(Session)]);
            Assert.Empty(reader.AttributionsOfSession("not-stored"));
        }
    }

    [Fact]
    public void ReplaceRequestContent_OnARecordWithoutItsText_RemovesItsMark()
    {
        foreach ((IRelationalStoreWriter writer, ITextRetentionStore retention, IRelationalStoreReader reader) in Stores())
        {
            WriteSession(writer, Session, [Prompted("old", Cutoff.AddDays(-2)), Prompted("older", Cutoff.AddDays(-3))]);
            _ = Delete(retention, Session);
            long markerBefore = ((IOperationalStore)retention).GetWriteMarker();

            Assert.True(((IRequestContentStore)retention).ReplaceRequestContent("old", [TextPart(0, ContentBucket.SystemPrompt, Prompt)], []));

            Assert.Equal([new StoredSessionAttribution(Session, "claude-code", 2, 1, 2)], reader.SessionAttributions());
            Assert.Equal(0, retention.DeleteSessionText(Session, Cutoff, markerBefore));
            Assert.Equal(1, Delete(retention, Session));
        }
    }

    /// <summary>Without new text the record still lacks what was deleted, so its session keeps what it showed.</summary>
    [Fact]
    public void ReplaceRequestContent_WithoutAnyText_KeepsTheMark()
    {
        foreach ((IRelationalStoreWriter writer, ITextRetentionStore retention, IRelationalStoreReader reader) in Stores())
        {
            WriteSession(writer, Session, [Prompted("old", Cutoff.AddDays(-2))]);
            _ = Delete(retention, Session);

            Assert.True(((IRequestContentStore)retention).ReplaceRequestContent("old", [], []));

            Assert.Equal([new StoredSessionAttribution(Session, "claude-code", 1, 1, 1)], reader.SessionAttributions());
        }
    }

    /// <summary>More records than one read of texts takes.</summary>
    [Fact]
    public void DeleteSessionText_OfALongSession_DeletesAllOfIt()
    {
        foreach ((IRelationalStoreWriter writer, ITextRetentionStore retention, IRelationalStoreReader reader) in Stores())
        {
            WriteSession(writer, Session, [.. Enumerable.Range(0, 201).Select(static index => Prompted($"old-{index}", Cutoff.AddDays(-2)))]);

            Assert.Equal(402, Delete(retention, Session));

            Assert.All(reader.SessionRecordsForRebuild(Session).SelectMany(static record => record.Parts), static part => Assert.NotNull(part.Withheld));
        }
    }

    /// <summary>A figure worked out from an estimate must go, so the session may not count as unchanged.</summary>
    [Fact]
    public void ClearEstimatedRecordTokens_MakesTheMarkedSessionsOfTheFileRebuild()
    {
        foreach ((IRelationalStoreWriter writer, ITextRetentionStore retention, IRelationalStoreReader reader) in Stores())
        {
            foreach (string key in (string[])["other", Session])
            {
                writer.ReplaceSource(new CollectedBatch(
                    new CollectedSource("claude-code", SourceKind.File, $"/transcripts/{key}.jsonl"),
                    [new CollectedSession(key, "claude-code", key, Workspace: null, Title: null, ReportedUsage: [])],
                    [Prompted($"{key}-1", Cutoff.AddDays(-2), key)],
                    []));
                _ = Delete(retention, key);
            }

            IOperationalStore operational = (IOperationalStore)retention;
            long marker = operational.GetWriteMarker();
            writer.ClearEstimatedRecordTokens("claude-code", $"/transcripts/{Session}.jsonl", EstimatedRecordTokens.AllRecordTokens);

            // The same write marks every session for projection, so no text is deleted before the rebuild.
            Assert.Equal(marker + 1, operational.GetWriteMarker());
            Assert.True(operational.GetProjectionDirtyState()?.IsWildcard);

            Assert.Equal(
                [new StoredSessionAttribution("other", "claude-code", 1, 1, 1), new StoredSessionAttribution(Session, "claude-code", 1, 1, 2)],
                reader.SessionAttributions());
        }
    }

    /// <summary>A refused cutoff leaves the one of the last finished pass.</summary>
    [Theory]
    [InlineData(true, 30, 0, true)]
    [InlineData(true, 30, -1, false)]
    [InlineData(true, 31, 0, false)]
    [InlineData(false, 30, 0, false)]
    public void RecordTextDeleted_RecordsOnlyWhileTheSettingAndTheWriteMarkerStillStand(bool enabled, int days, long markerOffset, bool recorded)
    {
        foreach ((IRelationalStoreWriter writer, ITextRetentionStore retention, _) in Stores())
        {
            IOperationalStore operational = (IOperationalStore)retention;
            WriteSession(writer, Session, [Prompted("old", Cutoff.AddDays(-2))]);
            operational.SaveSettings(operational.ReadSettings() with { TextDeletionEnabled = true, TextRetentionDays = 14 });
            Assert.True(retention.RecordTextDeleted(14, "2026-10-01T08:00:00Z", operational.GetWriteMarker()));

            operational.SaveSettings(operational.ReadSettings() with { TextDeletionEnabled = enabled, TextRetentionDays = days });
            Assert.Equal(recorded, retention.RecordTextDeleted(30, "2026-10-19T08:00:00Z", operational.GetWriteMarker() + markerOffset));

            Assert.Equal(recorded ? "2026-10-19T08:00:00Z" : "2026-10-01T08:00:00Z", operational.GetContentPurgeMarkUtc());
            Assert.Equal(recorded ? 30 : 14, operational.GetContentRetentionDays());
        }
    }

    [Theory]
    [InlineData(0, "2026-10-19T08:00:00Z", StoreErrorCodes.ConstraintViolatedCode)]
    [InlineData(14, "", StoreErrorCodes.ConstraintViolatedCode)]
    [InlineData(14, "{\"at\":1}", StoreErrorCodes.JsonTextRefusedCode)]
    public void RecordTextDeleted_RefusesValuesTheStoreCannotHold(int days, string cutoffUtc, string code)
    {
        foreach ((_, ITextRetentionStore retention, _) in Stores())
        {
            IOperationalStore operational = (IOperationalStore)retention;
            operational.SaveSettings(operational.ReadSettings() with { TextDeletionEnabled = true, TextRetentionDays = 14 });
            long writeMarker = operational.GetWriteMarker();

            // The second marker is not the stored one, so that write would be refused anyway: the values are still checked first.
            foreach (long marker in new[] { writeMarker, writeMarker + 1 })
            {
                Assert.Equal(code, Assert.Throws<DashValidationException>(() => retention.RecordTextDeleted(days, cutoffUtc, marker)).Code);
                Assert.Throws<ArgumentNullException>(() => retention.RecordTextDeleted(14, null!, marker));
            }

            Assert.Null(operational.GetContentPurgeMarkUtc());
            Assert.Null(operational.GetContentRetentionDays());
        }
    }

    private static int Delete(ITextRetentionStore retention, string sessionKey) =>
        retention.DeleteSessionText(sessionKey, Cutoff, ((IOperationalStore)retention).GetWriteMarker());

    private static void AssertNothingDeleted(IRelationalStoreReader reader)
    {
        CollectedRecord old = reader.SessionRecordsForRebuild(Session).Single(static record => record.RecordId == "old");
        Assert.Equal([Prompt, CutPrompt], old.Parts.Select(static part => part.PlainText));
        Assert.All(old.Parts, static part => Assert.Null(part.Withheld));
        Assert.Equal([new StoredSessionAttribution(Session, "claude-code", 2)], reader.SessionAttributions());
    }

    private IEnumerable<(IRelationalStoreWriter Writer, ITextRetentionStore Retention, IRelationalStoreReader Reader)> Stores()
    {
        TestStore sqlite = new(Path.Combine(directory.Path, "canon.db"), new SqliteCircuitBreaker(), PhysicalRelationalStoreFileSystem.Instance);
        yield return (sqlite, sqlite, sqlite);
        InMemoryRelationalStore memory = new();
        yield return (memory, memory, memory);
    }

    private static CollectedRecord Prompted(string spanId, DateTimeOffset startedAt, string? sessionKey = Session) => Record(spanId, sessionKey) with
    {
        StartedAt = startedAt,
        Model = "gpt-4o",
        Parts =
        [
            TextPart(0, ContentBucket.UserPrompt, Prompt, role: "user"),
            TextPart(1, ContentBucket.UserPrompt, CutPrompt, role: "user") with { OriginalUtf8BytesWhenTruncated = 90_000 },
        ],
    };

    private static CollectedRecord ToolCall(string spanId, DateTimeOffset startedAt, string sessionKey = Session) => Record(spanId, sessionKey) with
    {
        StartedAt = startedAt,
        Op = RecordOp.ToolInvoke,
        Tool = new CollectedToolCall(
            CallId: "call-1",
            ToolName: "Read",
            McpServerName: null,
            McpToolName: null,
            Input: new CollectedToolContent("a.cs", 4, 4, new string('a', 64), null),
            Result: new CollectedToolContent("class A;", 8, 8, null, null),
            Succeeded: true,
            Error: null,
            ExitCode: null),
    };
}
