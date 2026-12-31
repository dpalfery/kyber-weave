using System.Text.Json;
using System.Text.RegularExpressions;
using KyberDash.Application;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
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

        Assert.All(
            store.Database.ExecutedReads.Where(ReadsProjectionChildTable),
            static sql => Assert.Contains($"'{Key(1)}'", sql, StringComparison.Ordinal));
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
        store.Store.DeleteExecutionsForRun(RunId);
        store.Store.ReplaceExecutions(executions.Reverse());
        WriteSession(store.Store, "sess-new", [Turn("sess-new", 0)]);
        store.Database.ClearRecordedSql();

        _ = store.Service.ProjectAll();

        Assert.Single(store.Database.ExecutedSql, static sql => sql.Contains("INSERT INTO execution (", StringComparison.Ordinal));
        Assert.Equal(executions.Reverse(), store.Store.ListExecutionsForRun(RunId));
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
            read => Assert.DoesNotContain(PlanOf(store.Database, read), static step => step.StartsWith("SCAN ", StringComparison.Ordinal)));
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

        foreach (string read in (string[])[.. store.Database.ExecutedReads])
        {
            Assert.All(PlanOf(store.Database, read), static step =>
            {
                Assert.DoesNotContain("record_by_op", step, StringComparison.Ordinal);
                Assert.DoesNotContain("SEARCH ch USING INDEX sqlite_autoindex_record_parent_1", step, StringComparison.Ordinal);
            });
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
        _ = store.Store.SessionTurnSkillFigure(Key(0), 1);

        Assert.Equal($"{Key(0)}-turn-1", turn?.SpanId);
        string tokenRead = Assert.Single(
            store.Database.ExecutedReads,
            static sql => sql.Contains("FROM record_token_count", StringComparison.Ordinal));
        Assert.Contains($"= '{Key(0)}-turn-1'", tokenRead, StringComparison.Ordinal);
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
            static sql => sql.Contains("FROM record r ", StringComparison.Ordinal));
        Assert.Contains($"'{Key(1)}'", recordRead, StringComparison.Ordinal);
        Assert.DoesNotContain($"'{Key(2)}'", recordRead, StringComparison.Ordinal);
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

    /// <summary>Compares every stored total and metric with those a new engine computes with nothing to reuse.</summary>
    private static IReadOnlyList<string> PlanOf(RecordingStoreDatabase database, string read) =>
        database.QueryRows(
            "EXPLAIN QUERY PLAN " + read,
            new Dictionary<string, object?>(StringComparer.Ordinal),
            static reader => reader.GetString(reader.GetOrdinal("detail")));

    private static void AssertTotalsMatchScratch(Harnessed store, IReadOnlyList<HarnessRollupRow> reused)
    {
        string stored = Describe(store.Store.ListHarnessRollups());
        IReadOnlyList<HarnessRollupRow> scratch = Harnessed.Over(store.Database, store.Store).Rollups.ProjectRunsAndHarnesses();

        Assert.Equal(Describe(store.Store.ListHarnessRollups()), stored);
        Assert.Equal(JsonSerializer.Serialize(scratch), JsonSerializer.Serialize(reused));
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
            CanonSessionProjectorEngine projector = new(store, store, store, pricing, new FakeTextTokenizer(), readPathSessionRecordBudget);
            CanonRollupsEngine rollups = new(store, store, pricing);
            return new Harnessed(database, store, projector, rollups, new CanonProjectionService(store, store, store, projector, rollups));
        }
    }
}
