using System.Text.Json;
using System.Text.RegularExpressions;
using KyberDash.Application;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Data.Collector;
using KyberDash.Data.Tests.Repositories;
using KyberDash.Domain;
using Xunit;
using static KyberDash.Application.Tests.Fakes.StoreSeed;

namespace KyberDash.Data.Tests.Projection;

/// <summary>
/// Holds the projection pass and the harness totals to a number of statements that does not grow with the
/// store, and holds the totals reused between passes equal to totals computed from scratch.
/// </summary>
public sealed class ProjectionQueryBudgetTests : IDisposable
{
    private const string Harness = "claude-code";

    private static readonly DateTimeOffset TurnBase = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Tables a session's projection spreads over, none of which a count or an id list needs.</summary>
    private static readonly string[] ProjectionChildTables =
    [
        "session_request",
        "session_turn",
        "session_context_turn",
        "session_context_turn_bucket",
        "session_schema_ranked_tool",
    ];

    private static bool Reads(string sql, string table) => Regex.IsMatch(sql, $@"\b(FROM|JOIN)\s+{table}\b");

    private static bool ReadsProjectionChildTable(string sql) => ProjectionChildTables.Any(table => Reads(sql, table));

    private readonly TempDirectory directory = new();

    /// <inheritdoc />
    public void Dispose()
    {
        directory.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void AnUpdateOfOneSession_RunsTheSameStatementsWhateverTheStoreHolds()
    {
        Assert.Equal(StatementsToUpdateOneSessionAmong(3), StatementsToUpdateOneSessionAmong(30));
    }

    [Fact]
    public void AnUpdateOfOneSession_ReadsNoOtherSessionsProjection()
    {
        Harnessed store = Seeded(3);
        WriteSession(store.Store, Key(1), [Turn(Key(1), 5)]);
        store.Database.ClearRecordedSql();

        _ = store.Service.ProjectAll();

        string[] childReads = [.. store.Database.ExecutedReads.Where(ReadsProjectionChildTable)];
        Assert.NotEmpty(childReads);
        Assert.All(childReads, static sql => Assert.True(RecordingStoreDatabase.BindsKey(sql, Key(1)), sql));
    }

    [Fact]
    public void UpdatingOneTranscriptRebuildsOnlyItsSession()
    {
        RecordingStoreDatabase database = new(directory.Combine($"transcripts-{Guid.NewGuid():N}.db"));
        Harnessed store = Harnessed.Over(database, database.OpenStore());
        CollectedBatch Transcript(int index, params int[] minutes) => new(
            new CollectedSource(Harness, SourceKind.File, $"/transcripts/{Key(index)}.jsonl"),
            [new CollectedSession(Key(index), Harness, Key(index), null, null, [])],
            [.. minutes.Select(minute => Turn(Key(index), minute))],
            []);
        for (int index = 0; index < 5; index++)
        {
            store.Store.WriteBatch(Transcript(index, 0));
        }

        Assert.Equal(5, store.Service.ProjectAll().Projection.Built);
        store.Store.ReplaceSource(Transcript(0, 0, 1));

        Assert.Equal([Key(0)], store.Service.ProjectIncremental().RebuiltKeys);
    }

    [Fact]
    public void AMaintenancePassWithNothingNew_ReadsNoProjectionChildTable()
    {
        Harnessed store = Seeded(3);
        store.Database.ClearRecordedSql();

        _ = store.Service.ProjectAll();

        Assert.DoesNotContain(store.Database.ExecutedReads, ReadsProjectionChildTable);
    }

    [Fact]
    public void AMaintenancePassWithNothingNew_RunsTheSameStatementsWhateverTheStoreHolds()
    {
        Assert.Equal(StatementsToRepeatAPassOver(3), StatementsToRepeatAPassOver(30));
    }

    [Fact]
    public void TotalsFromScratch_RunTheSameStatementsWhateverTheStoreHolds()
    {
        Assert.Equal(StatementsToTotalFromScratch(3), StatementsToTotalFromScratch(30));
    }

    [Fact]
    public void CheckingWhetherTheProjectionIsCurrent_ReadsNoProjectionChildTable()
    {
        Harnessed current = Seeded(3);
        Harnessed neverProjected = Seeded(0);
        current.Database.ClearRecordedSql();
        neverProjected.Database.ClearRecordedSql();

        Assert.True(current.Projector.IsProjectionCurrent());
        Assert.True(current.Projector.IsProjectionCurrentForReads());
        Assert.True(neverProjected.Projector.IsProjectionCurrent());

        Assert.Contains(neverProjected.Database.ExecutedReads, static sql => Reads(sql, "session_projection"));
        Assert.DoesNotContain(current.Database.ExecutedReads, ReadsProjectionChildTable);
        Assert.DoesNotContain(neverProjected.Database.ExecutedReads, ReadsProjectionChildTable);
    }

    [Fact]
    public void AnUpdateOfOneSession_LeavesOtherRunsUnwritten()
    {
        Harnessed store = Seeded(4);
        WriteSession(store.Store, Key(1), [Turn(Key(1), 5)]);
        store.Database.ClearRecordedSql();

        _ = store.Service.ProjectAll();

        Assert.Single(store.Database.ExecutedSql, static sql => sql.Contains("INSERT INTO run (", StringComparison.Ordinal));
        Assert.Single(store.Database.ExecutedSql, static sql => sql.Contains("INSERT INTO execution (", StringComparison.Ordinal));
    }

    [Fact]
    public void ARunWhoseExecutionsWereStoredInAnotherOrder_IsNotRewritten()
    {
        const string Prefixed = Harness + ":sess-000";
        const string RunId = "derived:" + Harness + ":sess-000";
        Harnessed store = Seeded(1);
        WriteSession(store.Store, Prefixed, [Turn(Prefixed, 5)]);
        _ = store.Service.ProjectAll();
        IReadOnlyList<StoredExecution> executions = store.Store.ListExecutionsForRun(RunId);
        Assert.Equal(2, executions.Count);
        store.Store.DeleteExecutionsForRuns([RunId]);
        store.Store.ReplaceExecutions(executions.Reverse());
        WriteSession(store.Store, "sess-new", [Turn("sess-new", 0)]);
        store.Database.ClearRecordedSql();

        _ = store.Service.ProjectAll();

        Assert.Single(store.Database.ExecutedSql, static sql => sql.Contains("INSERT INTO execution (", StringComparison.Ordinal));
        Assert.Equal(executions.Reverse(), store.Store.ListExecutionsForRun(RunId));
    }

    [Fact]
    public void AnIncrementalPassWhereOnlyTheParentSessionChanges_PreservesTheChildsParentLink()
    {
        RecordingStoreDatabase database = new(directory.Combine($"parent-link-{Guid.NewGuid():N}.db"));
        Harnessed store = Harnessed.Over(database, database.OpenStore());
        const string ParentKey = "sess-parent";
        const string ChildKey = "sess-parent#agent-sub1";

        WriteSession(store.Store, ParentKey, [Turn(ParentKey, 0)]);
        WriteSession(store.Store, ChildKey, [Turn(ChildKey, 1)]);
        Assert.Equal(2, store.Projector.ProjectIncremental().Built);
        Assert.Equal($"exec:{ParentKey}", store.Store.GetExecution($"exec:{ChildKey}")?.ParentExecutionId);

        WriteSession(store.Store, ParentKey, [Turn(ParentKey, 0), Turn(ParentKey, 2)]);
        store.Database.ClearRecordedSql();
        Assert.Equal(1, store.Projector.ProjectIncremental().Built);

        Assert.Single(store.Database.ExecutedSql, static sql => sql.Contains("INSERT INTO run (", StringComparison.Ordinal));
        Assert.Single(store.Database.ExecutedSql, static sql => sql.Contains("INSERT INTO execution (", StringComparison.Ordinal));
        Assert.DoesNotContain(store.Database.ExecutedSql, static sql => sql.Contains("DELETE FROM execution WHERE", StringComparison.Ordinal));

        StoredExecution? child = store.Store.GetExecution($"exec:{ChildKey}");
        Assert.NotNull(child);
        Assert.Equal($"exec:{ParentKey}", child!.ParentExecutionId);
        Assert.Contains(
            store.Store.ListExecutions(),
            execution => execution.ExecutionId == $"exec:{ChildKey}" && execution.ParentExecutionId == $"exec:{ParentKey}");
    }

    [Fact]
    public void AnIncrementalPassWhereBothParentAndChildChange_UpdatesBothWithoutDuplicateOrCascade()
    {
        RecordingStoreDatabase database = new(directory.Combine($"parent-child-both-{Guid.NewGuid():N}.db"));
        Harnessed store = Harnessed.Over(database, database.OpenStore());
        const string ParentKey = "sess-parent";
        const string ChildKey = "sess-parent#agent-sub1";

        WriteSession(store.Store, ParentKey, [Turn(ParentKey, 0)]);
        WriteSession(store.Store, ChildKey, [Turn(ChildKey, 1)]);
        Assert.Equal(2, store.Projector.ProjectIncremental().Built);

        WriteSession(store.Store, ParentKey, [Turn(ParentKey, 0), Turn(ParentKey, 2)]);
        WriteSession(store.Store, ChildKey, [Turn(ChildKey, 1), Turn(ChildKey, 3)]);
        store.Database.ClearRecordedSql();
        Assert.Equal(2, store.Projector.ProjectIncremental().Built);

        Assert.Equal(2, store.Database.ExecutedSql.Count(static sql => sql.Contains("INSERT INTO run (", StringComparison.Ordinal)));
        Assert.Equal(2, store.Database.ExecutedSql.Count(static sql => sql.Contains("INSERT INTO execution (", StringComparison.Ordinal)));
        Assert.DoesNotContain(store.Database.ExecutedSql, static sql => sql.Contains("DELETE FROM execution WHERE", StringComparison.Ordinal));

        StoredExecution? child = store.Store.GetExecution($"exec:{ChildKey}");
        Assert.NotNull(child);
        Assert.Equal($"exec:{ParentKey}", child!.ParentExecutionId);
        Assert.Equal("2026-11-19T12:03:00.000Z", child.EndedAtUtc);
    }

    [Fact]
    public void HarnessTotals_ReadNoExecutionOfARunWhoseHarnessHasNoSessions()
    {
        const string Unused = "run-of-a-harness-without-sessions";
        Harnessed store = Seeded(2);
        _ = store.Service.ProjectAll();
        // Registers the harness without giving it a session.
        store.Store.WriteBatch(new CollectedBatch(
            Source: new CollectedSource("codex", SourceKind.Otlp, "otlp:codex"),
            Sessions: [],
            Records: [],
            Problems: []));
        store.Store.ReplaceRuns([.. store.Store.ListRuns(), new StoredRun(Unused, "codex", "explicit", "explicit_run_id", 1)]);
        store.Store.ReplaceExecutions([.. store.Store.ListExecutions(), new StoredExecution("exec-unused", Unused, "codex", IsRoot: true)]);
        ProjectionPassReport pass = store.Projector.ProjectIncrementalForReads();
        store.Database.ClearRecordedSql();

        _ = store.Rollups.ProjectRunsAndHarnesses(pass);

        string read = Assert.Single(store.Database.ExecutedReads, static sql => Reads(sql, "execution"));
        Assert.Contains("e.run_id IN (SELECT value FROM json_each(", read, StringComparison.Ordinal);
        Assert.DoesNotContain(Unused, read, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadingOneSession_NeverScansEveryRecord()
    {
        Harnessed store = Seeded(3);
        string session = Key(1);
        store.Database.ClearRecordedSql();

        Assert.NotEmpty(store.Store.SessionRecordsForRebuild(session));
        _ = store.Store.TokenCounts(sessionKey: session);
        _ = store.Store.ReportedTotals(sessionKey: session);
        _ = store.Store.ReportedCosts(sessionKey: session);
        _ = store.Store.SkillsInvoked(sessionKey: session);
        _ = store.Store.ToolCalls(sessionKey: session);
        _ = store.Store.ToolDefinitions(sessionKey: session);
        _ = store.Store.TurnContentParts(session);
        _ = store.Store.TurnContentPartCount(session);

        Assert.All(
            [.. store.Database.ExecutedReads],
            read => Assert.Empty(store.Database.StoreScansOf(read)));
    }

    /// <summary>
    /// These reads start from one session's spans. Left to itself SQLite starts from every model call in the
    /// store, or tries every span of the session at each step of a request's tree.
    /// </summary>
    [Fact]
    public void ReadingOneSessionsSections_StartsFromThatSessionsSpans()
    {
        Harnessed store = Seeded(3);
        string session = Key(1);
        store.Database.ClearRecordedSql();

        Assert.NotNull(store.Store.SessionRequestFigures(session, 1, 25));
        Assert.NotNull(store.Store.SessionReconciliationFigures(session, 1, 25));
        Assert.NotNull(store.Store.SessionToolFigures(session));
        Assert.NotEmpty(store.Store.RequestPromptPreviews(session, [$"{session}-turn-0"]));

        string[] reads = [.. store.Database.ExecutedReads];
        Assert.Contains(reads, static read => StoredTableNames(read) is string[] names && names.Contains("cp") && names.Contains("cpt"));
        Assert.Equal(2, reads.Count(static read => read.Contains("record_parent ch", StringComparison.Ordinal)));
        foreach (string read in reads)
        {
            IReadOnlyList<string> plan = store.Database.PlanOf(read);
            Assert.DoesNotContain(plan, static step => step.Contains("record_by_op", StringComparison.Ordinal));
            Assert.All(StoredTableNames(read), name => Assert.DoesNotContain(plan, step => Regex.IsMatch(step, $@"^SCAN {name}\b")));
            string[] childSteps = [.. plan.Where(static step => Regex.IsMatch(step, @"^(SEARCH|SCAN) ch\b"))];
            Assert.Equal(read.Contains("record_parent ch", StringComparison.Ordinal), childSteps.Length > 0);
            Assert.All(childSteps, static step => Assert.EndsWith("(parent_span_id=?)", step, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void ReadingOneTurn_LoadsOneRecord()
    {
        Harnessed store = Seeded(1);
        WriteSession(store.Store, Key(0), [Turn(Key(0), 0), Turn(Key(0), 1), Turn(Key(0), 2)]);
        _ = store.Service.ProjectAll();
        store.Database.ClearRecordedSql();

        ReadTimeTurnSummary? turn = store.Store.TurnFigures(Key(0), 1);
        _ = store.Store.TurnContentParts(Key(0), turnIndex: 1);
        _ = store.Store.TurnContentPartCount(Key(0), turnIndex: 1);

        Assert.Equal($"{Key(0)}-turn-1", turn?.SpanId);
        Assert.DoesNotContain(store.Database.ExecutedReads, static sql => Reads(sql, "record r") && !sql.Contains("-turn-1'", StringComparison.Ordinal));
        string tokenRead = Assert.Single(
            store.Database.ExecutedReads,
            static sql => sql.Contains("FROM record_token_count", StringComparison.Ordinal));
        Assert.Contains($"= '{Key(0)}-turn-1'", tokenRead, StringComparison.Ordinal);
    }

    [Fact]
    public void OneTurn_IsTheTurnTheWholeSessionNumbers()
    {
        Harnessed store = Seeded(1);
        WriteSession(store.Store, Key(0), [Turn(Key(0), 0), Turn(Key(0), 1), Turn(Key(0), 2)]);
        _ = store.Service.ProjectAll();
        store.Store.ReplaceSessionTurns(
            Key(0),
            [
                new StoredSessionTurn(Key(0), 0, $"{Key(0)}-turn-2"),
                new StoredSessionTurn(Key(0), 1, "span-gone"),
                new StoredSessionTurn(Key(0), 2, $"{Key(0)}-turn-0"),
            ]);
        WriteSession(store.Store, "sess-unprojected", [Turn("sess-unprojected", 4), Turn("sess-unprojected", 3)]);

        foreach (string session in (string[])[Key(0), "sess-unprojected"])
        {
            IReadOnlyList<ReadTimeTurnSummary> all = store.Store.SessionTurnFigures(session)?.Turns ?? [];
            Assert.Equal(2, all.Count);
            Assert.Equal(
                all.Select(static turn => (turn.Position, turn.SpanId)),
                Enumerable.Range(0, 2).Select(index => store.Store.TurnFigures(session, index)).Select(static turn => (turn!.Position, turn.SpanId)));
            Assert.Null(store.Store.TurnFigures(session, 2));
            Assert.Null(store.Store.TurnFigures(session, -1));
        }
    }

    [Fact]
    public void ManyChangedRuns_HaveTheirExecutionsClearedInOneStatement()
    {
        Harnessed store = Seeded(5);
        List<StoredExecution> withStrays = [.. store.Store.ListExecutions()];
        for (int index = 0; index < 5; index++)
        {
            withStrays.Add(new StoredExecution($"exec:stray-{index}", RunOf(Key(index)), Harness, IsRoot: true));
            WriteSession(store.Store, Key(index), [Turn(Key(index), 5)]);
        }

        store.Store.ReplaceExecutions(withStrays);
        store.Database.ClearRecordedSql();
        _ = store.Service.ProjectAll();

        Assert.Single(store.Database.ExecutedSql, static sql => sql.Contains("DELETE FROM execution WHERE execution_id", StringComparison.Ordinal));
        Assert.DoesNotContain(store.Database.ExecutedSql, static sql => sql.Contains("DELETE FROM execution WHERE run_id", StringComparison.Ordinal));
        Assert.Equal(
            Enumerable.Range(0, 5).Select(static index => $"exec:{Key(index)}"),
            store.Store.ListExecutions().Select(static execution => execution.ExecutionId).OrderBy(static id => id, StringComparer.Ordinal));
    }

    [Fact]
    public void DeletingTheExecutionsOfMoreRunsThanOneStatementMayBind_DeletesThemAll()
    {
        Harnessed store = Seeded(3);

        store.Store.DeleteExecutionsForRuns(
            [RunOf(Key(0)), .. Enumerable.Range(0, 500).Select(static index => $"run-{index}"), RunOf(Key(2))]);

        Assert.Equal([RunOf(Key(1))], store.Store.ListExecutions().Select(static execution => execution.RunId));
        store.Store.DeleteExecutionsForRuns([]);
        Assert.Single(store.Store.ListExecutions());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void DeletingTheExecutionsOfABlankRun_IsRefusedAndDeletesNothing(string? blank)
    {
        InMemoryRelationalStore memory = new();
        WriteSession(memory, Key(0), [Turn(Key(0), 0)]);
        memory.ReplaceRuns([new StoredRun(RunOf(Key(0)), Harness, "derived", "session_fallback", 1)]);
        memory.ReplaceExecutions([new StoredExecution("exec", RunOf(Key(0)), Harness, IsRoot: true)]);

        foreach (IProjectionStore store in (IProjectionStore[])[Seeded(1).Store, memory])
        {
            Assert.ThrowsAny<ArgumentException>(() => store.DeleteExecutionsForRuns([RunOf(Key(0)), blank!]));
            Assert.Single(store.ListExecutions());
        }
    }

    [Fact]
    public void DeletingManyExecutions_TakesOneStatementAndDeletesThemAll()
    {
        Harnessed store = Seeded(3);
        string[] extra = [.. Enumerable.Range(0, 500).Select(static index => $"exec-extra-{index}")];
        store.Store.ReplaceExecutions(extra.Select(static id => new StoredExecution(id, RunOf(Key(1)), Harness, IsRoot: true)));
        store.Database.ClearRecordedSql();

        store.Store.DeleteExecutions([$"exec:{Key(0)}", .. extra, $"exec:{Key(2)}"]);

        Assert.Single(store.Database.ExecutedSql, static sql => sql.Contains("DELETE FROM execution WHERE execution_id", StringComparison.Ordinal));
        Assert.Equal([$"exec:{Key(1)}"], store.Store.ListExecutions().Select(static execution => execution.ExecutionId));
        store.Store.DeleteExecutions([]);
        Assert.Single(store.Store.ListExecutions());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void DeletingABlankOrJsonExecution_IsRefusedAndDeletesNothing(string? blank)
    {
        InMemoryRelationalStore memory = new();
        WriteSession(memory, Key(0), [Turn(Key(0), 0)]);
        memory.ReplaceRuns([new StoredRun(RunOf(Key(0)), Harness, "derived", "session_fallback", 1)]);
        memory.ReplaceExecutions([new StoredExecution("exec", RunOf(Key(0)), Harness, IsRoot: true)]);

        foreach (IProjectionStore store in (IProjectionStore[])[Seeded(1).Store, memory])
        {
            Assert.Throws<ArgumentNullException>(() => store.DeleteExecutions(null!));
            string stored = Assert.Single(store.ListExecutions()).ExecutionId;
            Assert.ThrowsAny<ArgumentException>(() => store.DeleteExecutions([stored, blank!]));
            Assert.Throws<DashValidationException>(() => store.DeleteExecutions([stored, "[1]"]));
            Assert.Throws<DashValidationException>(() => store.DeleteExecutionsForRuns([RunOf(Key(0)), "[1]"]));
            Assert.Single(store.ListExecutions());
        }
    }

    /// <summary>Records can arrive before their session does.</summary>
    [Fact]
    public void OneTurnOfASessionWithoutASessionRow_IsReadWithoutItsOtherSpans()
    {
        Harnessed store = Seeded(1);
        store.Store.WriteBatch(new CollectedBatch(
            Source: new CollectedSource(Harness, SourceKind.Otlp, "otlp:" + Harness),
            Sessions: [],
            Records: [Turn("sess-unnamed", 0), Turn("sess-unnamed", 1)],
            Problems: []));
        Assert.Null(store.Store.GetSession("sess-unnamed"));
        IReadOnlyList<ReadTimeTurnSummary> all = store.Store.SessionTurnFigures("sess-unnamed")!.Turns;
        store.Database.ClearRecordedSql();

        ReadTimeTurnSummary? turn = store.Store.TurnFigures("sess-unnamed", 1);

        Assert.Equal(JsonSerializer.Serialize(all[1]), JsonSerializer.Serialize(turn));
        Assert.Single(store.Database.ExecutedReads, static sql => Reads(sql, "record r") && !sql.Contains("-turn-1'", StringComparison.Ordinal));
    }

    /// <summary>The seeding pass left this process with kept totals, which the other process's pass makes stale.</summary>
    [Fact]
    public void TotalsOfAPassAnotherProcessOvertook_DoNotReplaceTheNewerOnes()
    {
        Harnessed store = Seeded(3);
        WriteSession(store.Store, Key(0), [Turn(Key(0), 6)]);
        ProjectionPassReport overtaken = store.Projector.ProjectIncremental();

        Harnessed otherProcess = Harnessed.Over(store.Database, store.Database.OpenStore());
        WriteSession(otherProcess.Store, Key(1), [Turn(Key(1), 7, input: 9_000, cacheRead: 4_000, offered: ["grep"])]);
        _ = otherProcess.Service.ProjectAll();

        AssertTotalsMatchScratch(store, store.Rollups.ProjectRunsAndHarnesses(overtaken));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void TotalsOvertakenWhileTheyAreRead_AreProjectedAgainAtOnce(int times)
    {
        (Harnessed store, OvertakenReader reader, CanonRollupsEngine rollups) = Overtaken(times);
        ProjectionPassReport pass = store.Projector.ProjectIncremental();

        IReadOnlyList<HarnessRollupRow> totals = rollups.ProjectRunsAndHarnesses(pass);

        Assert.Empty(reader.AfterReads);
        AssertTotalsMatchScratch(store, totals);
    }

    [Fact]
    public void TotalsOvertakenOnEveryAttempt_AreProjectedOnTheNextRequest()
    {
        (Harnessed store, OvertakenReader reader, CanonRollupsEngine rollups) = Overtaken(4);

        _ = rollups.ProjectRunsAndHarnesses(store.Projector.ProjectIncremental());
        Assert.Equal(4, reader.SessionsPerRead.Count);
        rollups.ProjectMissingRollups();
        Assert.Equal(5, reader.SessionsPerRead.Count);

        AssertStoredTotalsMatchScratch(store);
    }

    /// <summary>
    /// Rebuilding a session a read pass deferred leaves the watermark where it was, and a new record marks the
    /// session dirty again.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TotalsOvertakenAtTheSameWatermark_AreProjectedAgain(bool dirtyAgain)
    {
        Harnessed store = Seeded(3, readPathSessionRecordBudget: 2);
        Harnessed otherProcess = Harnessed.Over(store.Database, store.Database.OpenStore());
        WriteSession(store.Store, Key(7), [Turn(Key(7), 1), Turn(Key(7), 2), Turn(Key(7), 3)]);
        ProjectionPassReport pass = store.Projector.ProjectIncrementalForReads();
        Assert.Equal([Key(7)], pass.DeferredKeys);
        long? watermark = store.Store.GetProjectionState()?.RecordsMarker;
        OvertakenReader reader = new(store.Store);
        reader.AfterReads.Enqueue(() =>
        {
            _ = otherProcess.Service.ProjectAll();
            if (dirtyAgain)
            {
                WriteSession(otherProcess.Store, Key(7), [Turn(Key(7), 4)]);
            }
        });
        CanonRollupsEngine rollups = new(reader, store.Store, store.Store, new FakePricingRepository());

        IReadOnlyList<HarnessRollupRow> totals = rollups.ProjectRunsAndHarnesses(pass);

        Assert.Equal(watermark, store.Store.GetProjectionState()?.RecordsMarker);
        AssertTotalsMatchScratch(store, totals);
    }

    /// <summary>Requests of one process overlap. A pass waits for the totals before it, so those are never overtaken by it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnotherUpdateOfThisProcess_WaitsForTheTotalsBeforeIt(bool forARequest)
    {
        Harnessed store = Seeded(3);
        OvertakenReader reader = new(store.Store);
        CanonRollupsEngine rollups = new(reader, store.Store, store.Store, new FakePricingRepository());
        KyberBridgeEngine bridge = new(store.Store, store.Store, store.Store, new FakePricingRepository(), store.Projector, rollups);
        CanonProjectionService service = new(store.Store, store.Store, store.Store, store.Projector, rollups);
        Action update = forARequest ? bridge.EnsureProjected : () => _ = service.ProjectAll();
        WriteSession(store.Store, Key(0), [Turn(Key(0), 6)]);
        Thread newer = new(() => update());
        reader.AfterReads.Enqueue(() =>
        {
            WriteSession(store.Store, Key(1), [Turn(Key(1), 7, input: 9_000, cacheRead: 4_000)]);
            newer.Start();
            Assert.False(newer.Join(TimeSpan.FromMilliseconds(300)));
        });

        update();
        newer.Join();

        Assert.Equal([3, 1], reader.SessionsPerRead);
        AssertStoredTotalsMatchScratch(store);
    }

    /// <summary>Another process rebuilds a deferred session while totals are read, and then this process runs its first pass.</summary>
    [Fact]
    public void TotalsOvertakenBeforeThisProcessesFirstPass_AreProjectedAgain()
    {
        Harnessed otherProcess = Seeded(3, readPathSessionRecordBudget: 2);
        WriteSession(otherProcess.Store, Key(7), [Turn(Key(7), 1), Turn(Key(7), 2), Turn(Key(7), 3)]);
        Assert.Equal([Key(7)], otherProcess.Projector.ProjectIncrementalForReads().DeferredKeys);
        Harnessed store = Harnessed.Over(otherProcess.Database, otherProcess.Database.OpenStore());
        OvertakenReader reader = new(store.Store);
        CanonRollupsEngine rollups = new(reader, store.Store, store.Store, new FakePricingRepository());
        reader.AfterReads.Enqueue(() =>
        {
            _ = otherProcess.Service.ProjectAll();
            _ = store.Projector.ProjectIncrementalForReads();
        });

        IReadOnlyList<HarnessRollupRow> totals = rollups.ProjectRunsAndHarnesses();

        Assert.Equal(2, reader.SessionsPerRead.Count);
        AssertTotalsMatchScratch(store, totals);
    }

    /// <summary>
    /// A pass stamps the marker it started from, even over a later one: it may have written an older projection of
    /// a session the other process rebuilt. The projection is then not current, so the next request repairs it.
    /// </summary>
    [Fact]
    public void APassThatStampsOverANewerOne_IsRepairedByTheNextRequest()
    {
        Harnessed store = Seeded(3, readPathSessionRecordBudget: 2);
        Harnessed otherProcess = Harnessed.Over(store.Database, store.Database.OpenStore());
        OvertakenReader reader = new(store.Store);
        CanonSessionProjectorEngine projector = new(reader, store.Store, store.Store, new FakePricingRepository(), new FakeTextTokenizer(), store.Store, 2);
        KyberBridgeEngine bridge = new(store.Store, store.Store, store.Store, new FakePricingRepository(), projector, store.Rollups);
        WriteSession(store.Store, Key(0), [Turn(Key(0), 6)]);
        long started = store.Store.GetWriteMarker();
        reader.AfterSessionLists.Enqueue(static () => { });
        reader.AfterSessionLists.Enqueue(() =>
        {
            WriteSession(otherProcess.Store, Key(8), [Turn(Key(8), 1, input: 9_000, cacheRead: 4_000)]);
            _ = otherProcess.Service.ProjectAll();
            Assert.True(store.Store.GetProjectionState()?.RecordsMarker > started);
        });

        bridge.EnsureProjected();
        Assert.Empty(reader.AfterSessionLists);
        Assert.Equal(started, store.Store.GetProjectionState()?.RecordsMarker);
        Assert.False(projector.IsProjectionCurrentForReads());

        bridge.EnsureProjected();
        Assert.True(projector.IsProjectionCurrentForReads());
        AssertStoredTotalsMatchScratch(store);
    }

    /// <summary>Checking whether totals were overtaken reads the waiting sessions' executions, not every one.</summary>
    [Fact]
    public void TotalsOfAPassThatDefers_ReadOnlyTheWaitingSessionsExecutions()
    {
        Harnessed store = Seeded(3, readPathSessionRecordBudget: 2);
        WriteSession(store.Store, Key(7), [Turn(Key(7), 1), Turn(Key(7), 2), Turn(Key(7), 3)]);
        ProjectionPassReport pass = store.Projector.ProjectIncrementalForReads();
        Assert.Equal([Key(7)], pass.DeferredKeys);
        store.Database.ClearRecordedSql();

        IReadOnlyList<HarnessRollupRow> totals = store.Rollups.ProjectRunsAndHarnesses(pass);

        string[] reads = [.. store.Database.ExecutedReads.Where(static read => read.Contains("FROM execution e", StringComparison.Ordinal))];
        string[] bySession = [.. reads.Where(static read => read.Contains("FROM execution_session", StringComparison.Ordinal))];
        Assert.NotEmpty(bySession);
        Assert.All(bySession, read =>
        {
            Assert.Equal([$"\"{Key(7)}\""], Regex.Matches(read, "\"sess-[^\"]*\"").Select(static match => match.Value));
            Assert.Empty(store.Database.StoreScansOf(read));
        });
        Assert.Contains("e.run_id IN", Assert.Single(reads.Except(bySession)), StringComparison.Ordinal);
        AssertTotalsMatchScratch(store, totals);
    }

    /// <summary>Sessions of an excluded harness leave nothing to total, which is not a reason to total again on every request.</summary>
    [Fact]
    public void AStoreWithNothingToTotal_IsTotalledOncePerWatermark()
    {
        RecordingStoreDatabase database = new(directory.Combine("excluded.db"));
        Harnessed store = Harnessed.Over(database, database.OpenStore());
        WriteSession(store.Store, "sess-aider", [Turn("sess-aider", 0) with { HarnessId = "aider" }], "aider");
        _ = store.Projector.ProjectIncremental();
        Assert.Equal(1, store.Store.CountSessionProjections());

        store.Rollups.ProjectMissingRollups();
        Assert.Empty(store.Store.ListHarnessRollups());
        store.Database.ClearRecordedSql();
        store.Rollups.ProjectMissingRollups();
        Assert.DoesNotContain(store.Database.ExecutedReads, static sql => Reads(sql, "run") || Reads(sql, "execution e") || Reads(sql, "session s"));

        WriteSession(store.Store, Key(0), [Turn(Key(0), 0)]);
        _ = store.Projector.ProjectIncremental();
        store.Rollups.ProjectMissingRollups();
        Assert.Equal([Harness], store.Store.ListHarnessRollups().Select(static rollup => rollup.HarnessId));
    }

    /// <summary>The report and the harness totals need tool names, not tool servers, schemas, arguments or results.</summary>
    [Fact]
    public void ReportFigures_ReadToolNamesOnly()
    {
        Harnessed store = Seeded(3);
        store.Database.ClearRecordedSql();

        IReadOnlyList<SessionReportFigure> figures = store.Store.SessionReportFigures([Key(0), Key(1), Key(2)]);

        Assert.All(figures, static figure => Assert.Equal(["read_file"], figure.ToolsOffered));
        Assert.All(
            store.Database.ExecutedReads,
            static sql =>
            {
                Assert.DoesNotContain("tool_definition_", sql, StringComparison.Ordinal);
                Assert.DoesNotContain("tool_call_", sql, StringComparison.Ordinal);
            });
    }

    [Fact]
    public void ReusedTotals_EqualTotalsFromScratch_AfterEachUpdate()
    {
        Harnessed store = Seeded(4);

        WriteSession(store.Store, Key(2), [Turn(Key(2), 7, input: 900, cacheRead: 450, offered: ["read_file", "grep"])]);
        AssertTotalsMatchScratch(store, store.Service.ProjectAll().Rollups);

        WriteSession(store.Store, "sess-new", [Turn("sess-new", 0, input: 40, cacheRead: 11)]);
        AssertTotalsMatchScratch(store, store.Service.ProjectAll().Rollups);

        AssertTotalsMatchScratch(store, store.Service.ProjectAll().Rollups);
    }

    [Fact]
    public void AnotherProcessProjectingFirst_DoesNotLeaveStaleTotals()
    {
        Harnessed store = Seeded(3);
        Harnessed otherProcess = Harnessed.Over(store.Database, store.Store);

        WriteSession(store.Store, Key(0), [Turn(Key(0), 9, input: 5_000, cacheRead: 2_500)]);
        _ = otherProcess.Service.ProjectAll();

        AssertTotalsMatchScratch(store, store.Service.ProjectAll().Rollups);
    }

    [Fact]
    public void APassWhoseTotalsNeverRan_DoesNotLeaveStaleTotals()
    {
        Harnessed store = Seeded(3);

        WriteSession(store.Store, Key(0), [Turn(Key(0), 9, input: 5_000, cacheRead: 2_500)]);
        _ = store.Projector.ProjectIncremental();
        WriteSession(store.Store, Key(1), [Turn(Key(1), 9, input: 70, cacheRead: 35)]);

        AssertTotalsMatchScratch(store, store.Service.ProjectAll().Rollups);
    }

    [Fact]
    public void ASessionAReadPassDeferred_IsTotalledFreshOnceItIsRebuilt()
    {
        Harnessed store = Seeded(3, readPathSessionRecordBudget: 2);
        WriteSession(store.Store, Key(0), [Turn(Key(0), 8, input: 5_000, cacheRead: 2_500), Turn(Key(0), 9, input: 5_000)]);
        WriteSession(store.Store, Key(1), [Turn(Key(1), 9, input: 70, cacheRead: 35)]);

        ProjectionPassReport readPass = store.Projector.ProjectIncrementalForReads();
        Assert.Equal([Key(0)], readPass.DeferredKeys);
        AssertTotalsMatchScratch(store, store.Rollups.ProjectRunsAndHarnesses(readPass));

        // Another process rebuilds the deferred session at the same write marker.
        _ = Harnessed.Over(store.Database, store.Store).Service.ProjectAll();

        AssertTotalsMatchScratch(store, store.Service.ProjectAll().Rollups);
    }

    [Fact]
    public void AReadPassThatOnlyDefers_KeepsTheOtherSessionsReusable()
    {
        Harnessed store = Seeded(3, readPathSessionRecordBudget: 2);
        WriteSession(store.Store, Key(0), [Turn(Key(0), 8), Turn(Key(0), 9)]);
        ProjectionPassReport deferring = store.Projector.ProjectIncrementalForReads();
        Assert.Equal(0, deferring.Built);
        store.Rollups.NotePassWithoutTotals(deferring);

        WriteSession(store.Store, Key(1), [Turn(Key(1), 9)]);
        ProjectionPassReport building = store.Projector.ProjectIncrementalForReads();
        store.Database.ClearRecordedSql();
        IReadOnlyList<HarnessRollupRow> totals = store.Rollups.ProjectRunsAndHarnesses(building);

        string recordRead = Assert.Single(
            store.Database.ExecutedReads,
            static sql => Reads(sql, "record r"));
        Assert.True(RecordingStoreDatabase.BindsKey(recordRead, Key(1)), recordRead);
        Assert.False(RecordingStoreDatabase.BindsKey(recordRead, Key(2)), recordRead);
        AssertTotalsMatchScratch(store, totals);
    }

    private int StatementsToUpdateOneSessionAmong(int sessions)
    {
        Harnessed store = Seeded(sessions);
        WriteSession(store.Store, Key(1), [Turn(Key(1), 5)]);
        store.Database.ClearRecordedSql();

        (ProjectionPassReport pass, _) = store.Service.ProjectAll();

        Assert.Equal([Key(1)], pass.RebuiltKeys);
        return store.Database.ExecutedSql.Count;
    }

    private int StatementsToRepeatAPassOver(int sessions)
    {
        Harnessed store = Seeded(sessions);
        store.Database.ClearRecordedSql();

        (ProjectionPassReport pass, _) = store.Service.ProjectAll();

        Assert.Equal(0, pass.Built);
        Assert.Equal(sessions, pass.Skipped);
        return store.Database.ExecutedSql.Count;
    }

    private int StatementsToTotalFromScratch(int sessions)
    {
        Harnessed store = Seeded(sessions);
        store.Database.ClearRecordedSql();

        HarnessRollupRow totals = Assert.Single(store.Rollups.ProjectRunsAndHarnesses());

        Assert.Equal(sessions, totals.SampleCount);
        return store.Database.ExecutedSql.Count;
    }

    /// <summary>The names a plan gives the stored tables of <paramref name="read"/>: the alias, or the table itself.</summary>
    private static string[] StoredTableNames(string read)
    {
        HashSet<string> named = [.. Regex.Matches(read, @"\b([a-z_]+)(?:\([^)]*\))? AS (?:NOT )?(?:MATERIALIZED )?\(").Select(static match => match.Groups[1].Value)];
        return
        [
            .. Regex.Matches(read, @"\b(?:FROM|JOIN) ([a-z_]+)\b(?: ([a-z]+)\b)?")
                .Where(match => match.Groups[1].Value != "json_each" && !named.Contains(match.Groups[1].Value))
                .Select(static match => match.Groups[2].Success ? match.Groups[2].Value : match.Groups[1].Value)
                .Distinct(StringComparer.Ordinal),
        ];
    }

    /// <summary>Compares every stored total and metric with those a new engine computes with nothing to reuse.</summary>
    private static void AssertTotalsMatchScratch(Harnessed store, IReadOnlyList<HarnessRollupRow> reused)
    {
        string stored = Describe(store.Store.ListHarnessRollups());
        IReadOnlyList<HarnessRollupRow> scratch = Harnessed.Over(store.Database, store.Store).Rollups.ProjectRunsAndHarnesses();

        Assert.Equal(Describe(store.Store.ListHarnessRollups()), stored);
        Assert.Equal(JsonSerializer.Serialize(scratch), JsonSerializer.Serialize(reused));
    }

    private static void AssertStoredTotalsMatchScratch(Harnessed store)
    {
        string stored = Describe(store.Store.ListHarnessRollups());
        _ = Harnessed.Over(store.Database, store.Store).Rollups.ProjectRunsAndHarnesses();
        Assert.Equal(Describe(store.Store.ListHarnessRollups()), stored);
    }

    /// <summary>A store with a changed session, and totals another process overtakes while they are read.</summary>
    private (Harnessed Store, OvertakenReader Reader, CanonRollupsEngine Rollups) Overtaken(int times)
    {
        Harnessed store = Seeded(3);
        Harnessed otherProcess = Harnessed.Over(store.Database, store.Database.OpenStore());
        OvertakenReader reader = new(store.Store);
        for (int index = 0; index < times; index++)
        {
            int minute = 7 + index;
            reader.AfterReads.Enqueue(() =>
            {
                WriteSession(otherProcess.Store, Key(1), [Turn(Key(1), minute, input: 9_000, cacheRead: 4_000)]);
                _ = otherProcess.Service.ProjectAll();
            });
        }

        WriteSession(store.Store, Key(0), [Turn(Key(0), 6)]);
        return (store, reader, new CanonRollupsEngine(reader, store.Store, store.Store, new FakePricingRepository()));
    }

    private static string Describe(IReadOnlyList<StoredHarnessRollup> rollups) =>
        string.Join('\n', rollups.Select(static rollup =>
            $"{rollup with { Metrics = [] }} {string.Join(", ", rollup.Metrics)}"));

    private Harnessed Seeded(
        int sessions,
        int readPathSessionRecordBudget = CanonSessionProjectorEngine.DefaultReadPathSessionRecordBudget)
    {
        RecordingStoreDatabase database = new(directory.Combine($"budget-{Guid.NewGuid():N}.db"));
        Harnessed store = Harnessed.Over(database, database.OpenStore(), readPathSessionRecordBudget);
        for (int index = 0; index < sessions; index++)
        {
            WriteSession(store.Store, Key(index), [Turn(Key(index), 0, input: 300 + index, cacheRead: 100 + index, offered: ["read_file"])]);
        }

        Assert.Equal(sessions, store.Service.ProjectAll().Projection.Built);
        return store;
    }

    private static string Key(int index) => $"sess-{index:D3}";

    private static string RunOf(string sessionKey) => $"derived:{Harness}:{sessionKey}";

    private static CollectedRecord Turn(
        string sessionKey,
        int minuteOffset,
        long input = 300,
        long cacheRead = 0,
        IReadOnlyList<string>? offered = null) =>
        new(
            RecordId: $"{sessionKey}-turn-{minuteOffset}",
            HarnessId: Harness,
            Op: RecordOp.LlmInvoke,
            Kind: RecordKind.Client,
            Name: "chat.turn",
            StartedAt: TurnBase.AddMinutes(minuteOffset),
            Status: RecordStatus.Ok,
            SessionKey: sessionKey,
            ParentRecordId: null,
            TraceId: null,
            Model: "claude-sonnet-4-6",
            EndedAt: null,
            ReportedDurationMs: 1_000,
            Tokens:
            [
                new CollectedTokenCount(TokenClass.Input, input),
                new CollectedTokenCount(TokenClass.CacheRead, cacheRead),
                new CollectedTokenCount(TokenClass.CacheWrite, 0),
                new CollectedTokenCount(TokenClass.Output, 30),
            ],
            ReportedCost: null,
            Parts: [],
            Tool: null,
            Agent: null,
            SkillsInvoked: [],
            AgentInstanceId: null,
            ToolDefinitions: [.. (offered ?? []).Select(static (name, position) => new CollectedToolDefinition(position, name, "fs", 120))],
            Signals: new CollectedRecordSignals(ErrorMessage: null, EditFailures: null, CorrectionRule: null, DeclaredContextWindow: 200_000),
            ReportedInputTokens: input + cacheRead,
            ReportedOutputTokens: 30);

    /// <summary>Runs the next queued action after each read of session totals, as another process could.</summary>
    private sealed class OvertakenReader(IRelationalStoreReader inner) : DelegatingRelationalStoreReader(inner)
    {
        public Queue<Action> AfterReads { get; } = new();

        public Queue<Action> AfterSessionLists { get; } = new();

        public List<int> SessionsPerRead { get; } = [];

        /// <inheritdoc />
        public override IReadOnlyList<CollectedSession> Sessions(string? harnessId = null)
        {
            IReadOnlyList<CollectedSession> sessions = base.Sessions(harnessId);
            if (AfterSessionLists.TryDequeue(out Action? overtake))
            {
                overtake();
            }

            return sessions;
        }

        /// <inheritdoc />
        public override IReadOnlyList<SessionReportFigure> SessionReportFigures(
            IReadOnlyCollection<string> sessionKeys,
            IModelPricingLookup? pricing = null)
        {
            SessionsPerRead.Add(sessionKeys.Count);
            IReadOnlyList<SessionReportFigure> figures = base.SessionReportFigures(sessionKeys, pricing);
            if (AfterReads.TryDequeue(out Action? overtake))
            {
                overtake();
            }

            return figures;
        }
    }

    /// <summary>One process's engines over a store; two of these over one database stand for two processes.</summary>
    private sealed record Harnessed(
        RecordingStoreDatabase Database,
        TestStore Store,
        CanonSessionProjectorEngine Projector,
        CanonRollupsEngine Rollups,
        CanonProjectionService Service)
    {
        public static Harnessed Over(
            RecordingStoreDatabase database,
            TestStore store,
            int readPathSessionRecordBudget = CanonSessionProjectorEngine.DefaultReadPathSessionRecordBudget)
        {
            FakePricingRepository pricing = new();
            CanonSessionProjectorEngine projector = new(store, store, store, pricing, new FakeTextTokenizer(), store, readPathSessionRecordBudget);
            CanonRollupsEngine rollups = new(store, store, store, pricing);
            return new Harnessed(database, store, projector, rollups, new CanonProjectionService(store, store, store, projector, rollups));
        }
    }
}
