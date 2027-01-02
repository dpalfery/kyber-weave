using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Core.Resilience;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories;
using KyberDash.Domain;
using Xunit;
using static KyberDash.Application.Tests.Fakes.StoreSeed;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>
/// Parity tests for the records write marker (<c>store_write_marker</c>) and the dirty projection
/// range (<c>projection_dirty_range</c>, <c>projection_dirty_session</c>) that the record-changing
/// write paths move: every case runs against <see cref="TestStore"/> over a real
/// database and against <see cref="InMemoryRelationalStore"/>, and asserts the same marker and
/// <see cref="DirtyProjectionState"/> on both.
/// </summary>
/// <remarks>
/// Only <see cref="IRelationalStoreWriter.WriteBatch"/> carrying a session or a record and
/// <see cref="IRelationalStoreWriter.DeleteSource"/> move the marker. A write continues the stored
/// range when the range ends at the marker it found, and restarts at that marker otherwise; a
/// wildcard (no session rows under a range) absorbs every keyed write that continues it.
/// </remarks>
public sealed class StoreWriteMarkerParityTests : IDisposable
{
    private readonly TempDirectory directory = new();

    /// <inheritdoc />
    public void Dispose()
    {
        directory.Dispose();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void KeyedBatchOnAnEmptyStore_MovesTheMarkerAndMarksSessionAndRecordKeysDirty(string kind)
    {
        StoreUnderTest store = Create(kind);

        store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-a"], records: [Record("span-1", "sess-r")]));

        Assert.Equal(1L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 0, 1, ["sess-a", "sess-r"]);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void SessionsAreAssignedToTheHarnessOfTheirLatestRecord_OnlyWhenTheirOwnHasNone(string kind)
    {
        // Two records can start at the same moment. The higher span id then decides, in whichever order they were stored.
        StoreUnderTest store = Create(kind);
        DateTimeOffset start = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);
        store.Writer.WriteBatch(Batch("claude-code", sessions: [], records: []));
        store.Writer.WriteBatch(Batch("cursor", sessions: [], records: []));
        store.Writer.WriteBatch(Batch(
            "codex",
            sessions: ["left", "shared", "empty", "tied", "tied-reversed"],
            records:
            [
                Record("left-1", "left") with { HarnessId = "cursor", StartedAt = start.AddMinutes(1) },
                Record("left-2", "left") with { HarnessId = "claude-code", StartedAt = start.AddMinutes(2) },
                Record("left-3", "left") with { HarnessId = "cursor", StartedAt = start },
                Record("shared-1", "shared") with { HarnessId = "codex", StartedAt = start },
                Record("shared-2", "shared") with { HarnessId = "claude-code", StartedAt = start.AddMinutes(1) },
                Record("tied-0", "tied") with { HarnessId = "claude-code", StartedAt = start },
                Record("tied-2", "tied") with { HarnessId = "cursor", StartedAt = start.AddMinutes(1) },
                Record("tied-1", "tied") with { HarnessId = "claude-code", StartedAt = start.AddMinutes(1) },
                Record("tied-3", "tied-reversed") with { HarnessId = "claude-code", StartedAt = start.AddMinutes(1) },
                Record("tied-4", "tied-reversed") with { HarnessId = "cursor", StartedAt = start.AddMinutes(1) },
            ]));
        long marker = store.Operational.GetWriteMarker();
        DirtyProjectionState dirty = store.Operational.GetProjectionDirtyState()!;

        store.Writer.AssignSessionsToRemainingHarness("codex");

        Assert.Equal(
            [("empty", "codex"), ("left", "claude-code"), ("shared", "codex"), ("tied", "cursor"), ("tied-reversed", "cursor")],
            ((IRelationalStoreReader)store.Writer).Sessions().Select(static session => (session.SessionKey, session.HarnessId)).Order());
        Assert.Equal(marker, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, dirty.FromSeq, dirty.ToSeq, dirty.Keys is null ? null : [.. dirty.Keys]);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void BatchWithOnlySessions_MovesTheMarkerAndMarksTheSessionKeysDirty(string kind)
    {
        StoreUnderTest store = Create(kind);

        store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-a", "sess-b"], records: []));

        Assert.Equal(1L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 0, 1, ["sess-a", "sess-b"]);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void BatchWithOnlyRecords_MovesTheMarkerAndMarksTheRecordKeysDirty(string kind)
    {
        StoreUnderTest store = Create(kind);

        store.Writer.WriteBatch(Batch("claude-code", sessions: [], records: [Record("span-1", "sess-r"), Record("span-2", "sess-s")]));

        Assert.Equal(1L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 0, 1, ["sess-r", "sess-s"]);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void SecondKeyedBatch_ContinuesTheRangeAndMergesKeysWithoutDuplicates(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-a"], records: [Record("span-1", "sess-a")]));

        store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-b"], records: [Record("span-2", "sess-a")]));

        Assert.Equal(2L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 0, 2, ["sess-a", "sess-b"]);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void BatchWithANullKeyRecord_MarksTheRangeWildcard(string kind)
    {
        StoreUnderTest store = Create(kind);

        store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-a"], records: [Record("span-1", null)]));

        Assert.Equal(1L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 0, 1, keys: null);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void BatchWithAnEmptyKeyRecord_IsRefusedAndLeavesTheMarkerAndRangeUnchanged(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-a"], records: [Record("span-1", "sess-a")]));

        DashValidationException exception = Assert.Throws<DashValidationException>(
            () => store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-a"], records: [Record("span-2", string.Empty)])));

        Assert.Equal("STORE_CONSTRAINT_VIOLATED", exception.Code);
        Assert.Equal(1L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 0, 1, ["sess-a"]);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void BatchWithOnlyProblems_LeavesTheMarkerAndRangeUnchanged(string kind)
    {
        StoreUnderTest store = Create(kind);

        store.Writer.WriteBatch(new CollectedBatch(
            Source: new CollectedSource("claude-code", SourceKind.Otlp, "otlp:claude-code"),
            Sessions: [],
            Records: [],
            Problems: [new CollectedProblem("pk-1", "warning", "W1", "message")]));

        Assert.Equal(0L, store.Operational.GetWriteMarker());
        Assert.Null(store.Operational.GetProjectionDirtyState());
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void DeleteSource_MovesTheMarkerAndMarksTheRangeWildcard(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-a"], records: [Record("span-1", "sess-a")]));

        store.Writer.DeleteSource(store.Reader.Sources().Single().SourceId);

        Assert.Equal(2L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 0, 2, keys: null);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void KeyedWriteAfterAWildcard_StaysWildcard(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-a"], records: [Record("span-1", null)]));

        store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-b"], records: [Record("span-2", "sess-b")]));

        Assert.Equal(2L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 0, 2, keys: null);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void ReplaceSource_MarksBothPriorAndNewSessionsDirty(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(FileBatch("claude-code", "/t/a.jsonl", ["sess-a", "sess-b"], [Record("span-1", "sess-a"), Record("span-2", "sess-b")]));
        store.Operational.SetProjectionDirtyState(new DirtyProjectionState(0, 1, ["sess-sentinel"], IsWildcard: false));

        store.Writer.ReplaceSource(FileBatch("claude-code", "/t/a.jsonl", ["sess-c"], [Record("span-3", "sess-c")]));

        Assert.Equal(2L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 0, 2, ["sess-a", "sess-b", "sess-c", "sess-sentinel"]);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void ReplaceSource_WhenSourceEmptiesOut_MarksPriorSessionsDirtyAndAdvancesMarker(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(FileBatch("claude-code", "/t/a.jsonl", ["sess-a"], [Record("span-1", "sess-a")]));
        store.Operational.SetProjectionDirtyState(new DirtyProjectionState(0, 1, ["sess-sentinel"], IsWildcard: false));

        store.Writer.ReplaceSource(FileBatch("claude-code", "/t/a.jsonl", [], []));

        Assert.Equal(2L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 0, 2, ["sess-a", "sess-sentinel"]);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void ReplaceSource_WhenSourceHadNoRecordsAndBatchIsEmpty_LeavesMarkerUnchanged(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(FileBatch("claude-code", "/t/empty.jsonl", [], []));

        store.Writer.ReplaceSource(FileBatch("claude-code", "/t/empty.jsonl", [], []));

        Assert.Equal(0L, store.Operational.GetWriteMarker());
        Assert.Null(store.Operational.GetProjectionDirtyState());
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void ReplaceSource_WhenSourceHadNoRecordsAndBatchIsEmpty_AfterAStaleRange_LeavesMarkerAndStaleDirtyStateUnchanged(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-a"], records: [Record("span-1", "sess-a")]));
        store.Writer.WriteBatch(FileBatch("claude-code", "/t/empty.jsonl", [], []));
        store.Operational.SetProjectionDirtyState(new DirtyProjectionState(7, 9, ["sess-stale"], IsWildcard: false));

        store.Writer.ReplaceSource(FileBatch("claude-code", "/t/empty.jsonl", [], []));

        Assert.Equal(1L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 7, 9, ["sess-stale"]);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void ReplaceSource_WithSessionsAndZeroRecordsOnEmptySource_MarksSessionsDirtyAndAdvancesMarker(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(FileBatch("claude-code", "/t/empty.jsonl", [], []));

        store.Writer.ReplaceSource(FileBatch("claude-code", "/t/empty.jsonl", ["sess-a", "sess-b"], []));

        Assert.Equal(1L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 0, 1, ["sess-a", "sess-b"]);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void ReplaceSource_WhenPriorSourceHadUnlinkedRecord_MarksWildcard(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(FileBatch("claude-code", "/t/a.jsonl", [], [Record("span-1", null)]));
        store.Operational.SetProjectionDirtyState(new DirtyProjectionState(0, 1, ["sess-sentinel"], IsWildcard: false));

        store.Writer.ReplaceSource(FileBatch("claude-code", "/t/a.jsonl", ["sess-a"], [Record("span-2", "sess-a")]));

        Assert.Equal(2L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 0, 2, keys: null);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void ReplaceSource_WhenNewBatchHasUnlinkedRecord_MarksWildcard(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(FileBatch("claude-code", "/t/a.jsonl", ["sess-a"], [Record("span-1", "sess-a")]));

        store.Writer.ReplaceSource(FileBatch("claude-code", "/t/a.jsonl", [], [Record("span-2", null)]));

        Assert.Equal(2L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 0, 2, keys: null);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void ReplaceSource_AfterAWildcard_StaysWildcard(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(FileBatch("claude-code", "/t/other.jsonl", [], [Record("span-0", null)]));

        store.Writer.ReplaceSource(FileBatch("claude-code", "/t/a.jsonl", ["sess-a"], [Record("span-1", "sess-a")]));

        Assert.Equal(2L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 0, 2, keys: null);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void ReplaceSource_ClaimingAnotherSourcesSpan_MarksPreviousOwnerDirty(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(FileBatch("claude-code", "/t/other.jsonl", ["sess-other"], [Record("span-shared", "sess-other")]));
        store.Writer.WriteBatch(FileBatch("claude-code", "/t/a.jsonl", ["sess-a"], [Record("span-1", "sess-a")]));
        store.Operational.SetProjectionDirtyState(new DirtyProjectionState(7, 9, ["sess-stale"], IsWildcard: false));

        store.Writer.ReplaceSource(FileBatch("claude-code", "/t/a.jsonl", ["sess-b"], [Record("span-shared", "sess-b")]));

        Assert.Equal(3L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 2, 3, ["sess-a", "sess-b", "sess-other"]);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void ReplaceSource_AfterAStaleRange_RestartsTheRangeAtThePreviousMarker(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(FileBatch("claude-code", "/t/a.jsonl", ["sess-a"], [Record("span-1", "sess-a")]));
        store.Operational.SetProjectionDirtyState(new DirtyProjectionState(7, 9, ["sess-stale"], IsWildcard: false));

        store.Writer.ReplaceSource(FileBatch("claude-code", "/t/a.jsonl", ["sess-b"], [Record("span-2", "sess-b")]));

        Assert.Equal(2L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 1, 2, ["sess-a", "sess-b"]);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void ReplaceSource_EmptyBatchAfterAStaleRange_RestartsTheRangeAtThePreviousMarker(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(FileBatch("claude-code", "/t/a.jsonl", ["sess-a"], [Record("span-1", "sess-a")]));
        store.Operational.SetProjectionDirtyState(new DirtyProjectionState(7, 9, ["sess-stale"], IsWildcard: false));

        store.Writer.ReplaceSource(FileBatch("claude-code", "/t/a.jsonl", [], []));

        Assert.Equal(2L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 1, 2, ["sess-a"]);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void ReplaceSource_WhenPriorSourceHadLinkedAndUnlinkedRecordAndBatchIsEmpty_MarksWildcard(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(FileBatch("claude-code", "/t/a.jsonl", ["sess-a"], [Record("span-1", "sess-a"), Record("span-2", null)]));
        store.Operational.SetProjectionDirtyState(new DirtyProjectionState(0, 1, ["sess-sentinel"], IsWildcard: false));

        store.Writer.ReplaceSource(FileBatch("claude-code", "/t/a.jsonl", [], []));

        Assert.Equal(2L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 0, 2, keys: null);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void WriteAfterAStaleRange_RestartsTheRangeAtThePreviousMarker(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-a"], records: [Record("span-1", "sess-a")]));
        store.Operational.SetProjectionDirtyState(new DirtyProjectionState(7, 9, ["sess-stale"], IsWildcard: false));

        store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-b"], records: [Record("span-2", "sess-b")]));

        Assert.Equal(2L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 1, 2, ["sess-b"]);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void WriteAfterAStaleWildcard_RestartsAsAKeyedRange(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-a"], records: [Record("span-1", "sess-a")]));
        store.Operational.SetProjectionDirtyState(new DirtyProjectionState(7, 9, Keys: null, IsWildcard: true));

        store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-b"], records: [Record("span-2", "sess-b")]));

        Assert.Equal(2L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 1, 2, ["sess-b"]);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void ProblemQuarantineAndProvenanceWrites_LeaveTheMarkerAndRangeUnchanged(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-a"], records: [Record("span-1", "sess-a")]));

        store.Writer.WriteProblem(new CollectedProblem("pk-1", "warning", "W1", "message", SessionKey: "sess-a"));
        store.Operational.PutQuarantinedSpan(new StoredQuarantinedSpan("q-1", "unclaimed", ["custom.ns"], HarnessId: "claude-code"));
        store.Operational.PutRecordProvenance(
        [
            new RecordProvenanceRow("span-1", "claude-code", "src-a", null, null, string.Empty, string.Empty, "2026-11-19T08:00:00Z", string.Empty),
        ]);

        Assert.Equal(1L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 0, 1, ["sess-a"]);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("memory")]
    public void RejectedBatch_LeavesTheMarkerAndRangeUnchanged(string kind)
    {
        StoreUnderTest store = Create(kind);
        store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-a"], records: [Record("span-1", "sess-a")]));

        DashValidationException exception = Assert.Throws<DashValidationException>(
            () => store.Writer.WriteBatch(Batch("claude-code", sessions: ["sess-b", "sess-b"], records: [Record("span-2", "sess-b")])));

        Assert.Equal("STORE_CONSTRAINT_VIOLATED", exception.Code);
        Assert.Equal(1L, store.Operational.GetWriteMarker());
        AssertDirty(store.Operational, 0, 1, ["sess-a"]);
    }

    private static void AssertDirty(IOperationalStore operational, long fromSeq, long toSeq, string[]? keys)
    {
        DirtyProjectionState? state = operational.GetProjectionDirtyState();
        Assert.NotNull(state);
        Assert.Equal(fromSeq, state.FromSeq);
        Assert.Equal(toSeq, state.ToSeq);
        if (keys is null)
        {
            Assert.True(state.IsWildcard);
            Assert.Null(state.Keys);
            return;
        }

        Assert.False(state.IsWildcard);
        Assert.NotNull(state.Keys);
        Assert.Equal(keys.Order(StringComparer.Ordinal), state.Keys.Order(StringComparer.Ordinal));
    }

    private StoreUnderTest Create(string kind)
    {
        if (string.Equals(kind, "sqlite", StringComparison.Ordinal))
        {
            TestStore sqlite = new(
                Path.Combine(directory.Path, $"marker-{Guid.NewGuid():N}.db"),
                new SqliteCircuitBreaker(), PhysicalRelationalStoreFileSystem.Instance);
            return new StoreUnderTest(sqlite, sqlite, sqlite);
        }

        if (string.Equals(kind, "memory", StringComparison.Ordinal))
        {
            InMemoryRelationalStore memory = new();
            return new StoreUnderTest(memory, memory, memory);
        }

        throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown store kind.");
    }

    private static CollectedBatch Batch(string harnessId, string[] sessions, CollectedRecord[] records) => new(
        Source: new CollectedSource(harnessId, SourceKind.Otlp, "otlp:" + harnessId),
        Sessions: [.. sessions.Select(key => new CollectedSession(key, harnessId, key, Workspace: null, Title: null, ReportedUsage: []))],
        Records: records,
        Problems: []);

    private static CollectedBatch FileBatch(string harnessId, string locator, string[] sessions, CollectedRecord[] records) => new(
        Source: new CollectedSource(harnessId, SourceKind.File, locator),
        Sessions: [.. sessions.Select(key => new CollectedSession(key, harnessId, key, Workspace: null, Title: null, ReportedUsage: []))],
        Records: records,
        Problems: []);

    private sealed record StoreUnderTest(
        IRelationalStoreWriter Writer,
        IRelationalStoreReader Reader,
        IOperationalStore Operational);
}
