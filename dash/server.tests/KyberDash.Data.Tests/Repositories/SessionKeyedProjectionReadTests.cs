using KyberDash.Contracts.Repositories;
using KyberDash.Core.Repositories;
using KyberDash.Data.Repositories;
using KyberDash.Data.Repositories.Statements;
using Xunit;
using static KyberDash.Application.Tests.Fakes.StoreSeed;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>Reads of a projection by session id: any number of ids, and only usable pressures.</summary>
public sealed class SessionKeyedProjectionReadTests : IDisposable
{
    private readonly TempDirectory directory = new();

    /// <inheritdoc />
    public void Dispose() => directory.Dispose();

    [Fact]
    public void MoreSessionsThanOneStatementMayBind_AreAllRead()
    {
        RecordingStoreDatabase database = new(directory.Combine("many.db"));
        TestStore store = database.OpenStore();
        string[] ids = [.. Enumerable.Range(0, 700).Select(static index => $"sess-{index:D4}")];
        WriteSession(store, ids[0], []);
        WriteSession(store, ids[^1], []);
        store.ReplaceSessionProjections([Projection(ids[0], startedMinute: 0, 0.25), Projection(ids[^1], startedMinute: 1, 0.5)]);
        database.ClearRecordedSql();

        Assert.Equal([ids[^1], ids[0]], store.SessionHeadersByKeys(ids).Select(static header => header.SessionId));
        Assert.Equal(
            [(ids[0], 0.25), (ids[^1], 0.5)],
            store.SessionContextPeaks(ids).Select(static peak => (peak.SessionId, peak.PeakPressure)));
        Assert.All(
            database.ExecutedReads,
            static read => Assert.InRange(read.Split("'sess-").Length - 1, 1, SqlText.MaxKeysPerStatement));
    }

    [Fact]
    public void ExecutionsOfMoreRunsThanOneStatementMayBind_AreReadForThoseRunsOnly()
    {
        RecordingStoreDatabase database = new(directory.Combine("runs.db"));
        TestStore store = database.OpenStore();
        string[] runIds = [.. Enumerable.Range(0, 700).Select(static index => $"run-{index:D4}")];
        WriteSession(store, "sess-a", []);
        store.ReplaceRuns([.. runIds.Append("run-other").Select(static id => new StoredRun(id, "claude-code", "derived", "session_fallback", 1))]);
        store.ReplaceExecutions(
        [
            new StoredExecution("exec-first", runIds[0], "claude-code", IsRoot: true),
            new StoredExecution("exec-last", runIds[^1], "claude-code", IsRoot: true),
            new StoredExecution("exec-other", "run-other", "claude-code", IsRoot: true),
        ]);
        database.ClearRecordedSql();

        Assert.Equal(["exec-first", "exec-last"], store.ListExecutionsForRuns(runIds).Select(static execution => execution.ExecutionId));
        Assert.All(
            database.ExecutedReads,
            static read => Assert.InRange(read.Split("'run-").Length - 1, 1, SqlText.MaxKeysPerStatement));
        database.ClearRecordedSql();
        Assert.Empty(store.ListExecutionsForRuns([]));
        Assert.Empty(database.ExecutedReads);
    }

    [Fact]
    public void ExecutionsOfMoreSessionsThanOneStatementMayBind_AreReadForThoseSessionsOnly()
    {
        RecordingStoreDatabase database = new(directory.Combine("sessions.db"));
        TestStore store = database.OpenStore();
        string[] ids = [.. Enumerable.Range(0, 700).Select(static index => $"sess-{index:D4}")];
        foreach (string id in (string[])[ids[0], ids[^1], "sess-other"])
        {
            WriteSession(store, id, []);
        }

        store.ReplaceRuns([new StoredRun("run", "claude-code", "derived", "session_fallback", 4)]);
        store.ReplaceExecutions(
        [
            new StoredExecution("exec-first", "run", "claude-code", IsRoot: true, SessionId: ids[0]),
            new StoredExecution("exec-last", "run", "claude-code", IsRoot: true, SessionId: ids[^1]),
            new StoredExecution("exec-other", "run", "claude-code", IsRoot: true, SessionId: "sess-other"),
            new StoredExecution("exec-none", "run", "claude-code", IsRoot: true),
        ]);
        database.ClearRecordedSql();

        Assert.Equal(["exec-first", "exec-last"], store.ListExecutionsForSessions(ids).Select(static execution => execution.ExecutionId));
        Assert.All(
            database.ExecutedReads,
            static read => Assert.InRange(read.Split("'sess-").Length - 1, 1, SqlText.MaxKeysPerStatement));
        database.ClearRecordedSql();
        Assert.Empty(store.ListExecutionsForSessions([]));
        Assert.Empty(database.ExecutedReads);
    }

    [Fact]
    public void ContextPeaks_LeaveOutInfinitePressureAndSessionsWithNone()
    {
        RecordingStoreDatabase database = new(directory.Combine("peaks.db"));
        TestStore store = database.OpenStore();
        foreach (string id in (string[])["sess-finite", "sess-infinite", "sess-unmeasured"])
        {
            WriteSession(store, id, []);
        }

        store.ReplaceSessionProjections(
        [
            Projection("sess-finite", 0, 0.25, 0.75),
            Projection("sess-infinite", 0, 0.5),
            Projection("sess-unmeasured", 0, (double?)null),
        ]);
        database.ExecuteStatements(
        [
            new StoreInfinitePressures(),
        ]);

        Dictionary<string, double?> peaks = store
            .SessionContextPeaks(["sess-finite", "sess-finite", "sess-infinite", "sess-unmeasured", "sess-unknown"])
            .ToDictionary(static peak => peak.SessionId, static peak => peak.PeakPressure, StringComparer.Ordinal);

        Assert.Equal(3, peaks.Count);
        Assert.Equal(0.25, peaks["sess-finite"]);
        Assert.Null(peaks["sess-infinite"]);
        Assert.Null(peaks["sess-unmeasured"]);
        Assert.Empty(store.SessionContextPeaks([]));
        Assert.Equal(3, store.SessionContextPeaks().Count);
    }

    private static StoredSessionProjection Projection(string sessionId, int startedMinute, params double?[] pressures) =>
        new(
            SessionId: sessionId,
            Label: sessionId,
            IsSubagent: false,
            SpanCount: 0,
            StartedAtUtc: $"2026-11-19T12:0{startedMinute}:00.000Z",
            EndedAtUtc: $"2026-11-19T12:0{startedMinute}:00.000Z",
            ParentSessionId: null,
            AgentName: null,
            IncludedInParent: false,
            RequestSpanIds: [],
            Turns: [],
            Context: new StoredSessionContext(
                ContextLimit: 1_000,
                ContextLimitSource: "telemetry",
                ResidualTotal: 0,
                FreshJumpFactor: 0,
                AccumulationRate: 0,
                ObservedBuckets: [],
                DerivedCounts: [],
                FlaggedTurnIndexes: [],
                Turns:
                [
                    .. pressures.Select(static (pressure, position) => new StoredSessionContextTurn(
                        Position: position,
                        InputTokens: 0,
                        BucketedTokens: 0,
                        ResidualTokens: 0,
                        ResidualAttribution: "unattributed",
                        BuiltinToolDefinitionTokens: 0,
                        FreshInput: 0,
                        Buckets: [],
                        ServerDefinitions: [],
                        Headroom: pressure is null ? null : 100,
                        Pressure: pressure)),
                ]));

    [StoreSql("UPDATE session_context_turn_headroom SET pressure = 9e999 WHERE session_id = 'sess-infinite' OR position = 1;\n")]
    private sealed record StoreInfinitePressures : IStoreStatement;
}
