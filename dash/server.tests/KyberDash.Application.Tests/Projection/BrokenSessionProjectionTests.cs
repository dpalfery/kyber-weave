using System.Reflection;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories;
using KyberDash.Domain;
using Xunit;
using static KyberDash.Application.Tests.Fakes.StoreSeed;
using static KyberDash.Application.Tests.Projection.ProjectionTurns;

namespace KyberDash.Application.Tests.Projection;

/// <summary>A session that cannot be projected does not hold up the others, and its problem says so.</summary>
public class BrokenSessionProjectionTests
{
    private const string Broken = "b-broken";
    private static readonly StoredDataException Unreadable = new("Partial record row returned.");

    private readonly InMemoryRelationalStore store = new();

    [Fact]
    public void TheSessionsAfterABrokenOne_AreStillUpdated()
    {
        WriteThreeSessions();

        ProjectionPassReport report = Engine(Unreadable).ProjectIncremental();

        Assert.Equal(["a-first", "c-last"], report.RebuiltKeys);
        Assert.Equal([Broken], report.FailedKeys);
        Assert.Equal(["a-first", "c-last"], StoredSessions());
    }

    /// <summary>A session without a model turn is not stored, so it does not count as rebuilt.</summary>
    [Fact]
    public void ASessionWithoutAModelTurn_IsNotCountedAsRebuilt()
    {
        WriteThreeSessions();
        WriteSession(store, "d-tool-only", [Turn("tool-1", "d-tool-only", 0, inputTokens: 1) with { Op = RecordOp.ToolInvoke }]);

        ProjectionPassReport report = Engine().ProjectIncremental();

        Assert.Equal(["a-first", Broken, "c-last"], report.RebuiltKeys);
        Assert.Equal(["a-first", Broken, "c-last"], StoredSessions());
    }

    [Fact]
    public void ABrokenSession_IsListedUnderProblems()
    {
        WriteThreeSessions();

        _ = Engine(Unreadable).ProjectIncremental();
        _ = Engine(Unreadable).ProjectIncremental();

        CollectedProblem problem = Assert.Single(store.ListIngestProblems()).Problem;
        Assert.Equal("SESSION_PROJECTION_FAILED", problem.Code);
        Assert.Equal("error", problem.Severity);
        Assert.Equal(Broken, problem.SessionKey);
        Assert.Equal("claude-code", problem.HarnessId);
        Assert.Contains(Unreadable.Message, problem.Message, StringComparison.Ordinal);
        Assert.NotNull(problem.TimestampUtc);
    }

    [Fact]
    public void ASessionThatBreaksLater_KeepsItsLastVersion()
    {
        WriteThreeSessions();
        _ = Engine().ProjectIncremental();

        WriteSession(store, Broken, [Turn("broken-2", Broken, 5, inputTokens: 7)]);
        _ = Engine(Unreadable).ProjectIncremental();

        Assert.Equal(1, ((IProjectionStore)store).GetSessionProjection(Broken)?.SpanCount);
    }

    /// <summary>Only the broken session is tried again. A full pass that skipped one does not start over from the first session.</summary>
    [Fact]
    public void TheNextPass_TriesOnlyTheBrokenSessionAgain()
    {
        WriteThreeSessions();
        _ = Engine(Unreadable).ProjectIncremental();
        Assert.False(Engine().IsProjectionCurrent());
        Assert.Equal(RelationalStoreVersions.DetectorVersion, store.GetStoreState()?.DetectorVersion);

        ProjectionPassReport report = Engine().ProjectIncremental();

        Assert.Equal([Broken], report.RebuiltKeys);
        Assert.Empty(report.FailedKeys!);
        Assert.Empty(store.ListIngestProblems());
        Assert.True(Engine().IsProjectionCurrent());
    }

    [Fact]
    public void ASessionBrokenWhileNewRecordsArrive_IsTriedAgainToo()
    {
        WriteThreeSessions();
        BrokenReader reader = new(store, Unreadable, () => WriteSession(store, "d-new", [Turn("new-1", "d-new", 0, inputTokens: 1)]));

        _ = Engine(reader).ProjectIncremental();
        ProjectionPassReport report = Engine().ProjectIncremental();

        Assert.Contains(Broken, report.RebuiltKeys);
        Assert.Contains("d-new", report.RebuiltKeys);
        Assert.True(Engine().IsProjectionCurrent());
    }

    [Fact]
    public void TheProblemOfADeletedSession_GoesWithIt()
    {
        store.ReplaceSource(FileOf(Broken));
        store.ReplaceSource(FileOf("c-last"));
        _ = Engine(Unreadable).ProjectIncremental();
        Assert.Single(store.ListIngestProblems());

        store.DeleteSource(store.Sources("claude-code").Single(static stored => stored.Source.Locator.Contains(Broken, StringComparison.Ordinal)).SourceId);
        _ = Engine(Unreadable).ProjectIncremental();

        Assert.Empty(store.ListIngestProblems());
    }

    /// <summary>A page request shows the other sessions, and leaves the broken one to the next pass.</summary>
    [Fact]
    public void APageRequest_SkipsABrokenSessionToo()
    {
        WriteThreeSessions();

        ProjectionPassReport report = Engine(Unreadable).ProjectIncrementalForReads();

        Assert.Equal([Broken], report.FailedKeys);
        Assert.Equal(["a-first", "c-last"], StoredSessions());
        Assert.Single(store.ListIngestProblems());
        Assert.False(Engine().IsProjectionCurrent());
    }

    /// <summary>A page request leaves a large session to a maintenance pass, which has not looked at it again yet.</summary>
    [Fact]
    public void APageRequestThatDefersTheBrokenSession_KeepsItsProblem()
    {
        WriteThreeSessions();
        WriteSession(store, Broken, [Turn("broken-2", Broken, 5, inputTokens: 7)]);
        _ = Engine(Unreadable).ProjectIncremental();

        WriteSession(store, "a-first", [Turn("first-2", "a-first", 5, inputTokens: 7)]);
        CanonSessionProjectorEngine requests = new(
            store, store, store, new FakePricingRepository(), new FakeTextTokenizer(), store, readPathSessionRecordBudget: 1);
        ProjectionPassReport report = requests.ProjectIncrementalForReads();

        Assert.Contains(Broken, report.DeferredKeys!);
        Assert.Single(store.ListIngestProblems());
    }

    /// <summary>A store that is busy, full or corrupt fails every session, so the pass ends and is not taken for complete.</summary>
    [Theory]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(13)]
    public void AnErrorOfTheStore_StillEndsThePass(int sqliteResultCode)
    {
        WriteThreeSessions();
        SqliteExecutionException failure = new("store failed", sqliteResultCode, "store failed");

        Assert.Same(failure, Assert.Throws<SqliteExecutionException>(() => Engine(failure).ProjectIncremental()));

        Assert.Equal(["a-first"], StoredSessions());
        Assert.Empty(store.ListIngestProblems());
        Assert.False(Engine().IsProjectionCurrent());
    }

    /// <summary>The store refuses a row that breaks a rule or is too large, and that concerns only its session.</summary>
    [Theory]
    [InlineData(18)]
    [InlineData(19)]
    public void ARowTheStoreRefuses_SkipsOnlyItsSession(int sqliteResultCode)
    {
        WriteThreeSessions();

        ProjectionPassReport report = Engine(new SqliteExecutionException("row refused", sqliteResultCode, "row refused")).ProjectIncremental();

        Assert.Equal([Broken], report.FailedKeys);
    }

    /// <summary>What a pass worked out is refused as a whole, so new figures never stand beside old findings.</summary>
    [Fact]
    public void ASessionWhoseResultIsRefused_KeepsItsLastVersionWhole()
    {
        WriteThreeSessions();
        _ = Engine().ProjectIncremental();
        WriteSession(store, "a-first", [Turn("first-2", "a-first", 5, inputTokens: 7)]);

        CanonSessionProjectorEngine refused = new(
            store, RefusingProjectionStore.Over(store), store, new FakePricingRepository(), new FakeTextTokenizer(), store);
        ProjectionPassReport report = refused.ProjectIncremental();

        Assert.Equal((0, 0), (report.Built, report.Findings));
        Assert.Empty(report.RebuiltKeys);
        Assert.Equal(["a-first"], report.FailedKeys);
        Assert.Equal(1, ((IProjectionStore)store).GetSessionProjection("a-first")?.SpanCount);
    }

    /// <summary>Another process can store a problem for a session this pass never looked at.</summary>
    [Fact]
    public void APass_KeepsTheProblemOfASessionItDidNotTry()
    {
        WriteThreeSessions();
        _ = Engine().ProjectIncremental();
        CollectedProblem problem = new(
            ProblemKey: "SESSION_PROJECTION_FAILED:" + Broken, Severity: "error", Code: "SESSION_PROJECTION_FAILED", Message: "broken", SessionKey: Broken);
        store.WriteProblem(problem);

        WriteSession(store, "a-first", [Turn("first-2", "a-first", 5, inputTokens: 7)]);
        _ = Engine().ProjectIncremental();

        Assert.Equal(problem.ProblemKey, Assert.Single(store.ListIngestProblems()).Problem.ProblemKey);
    }

    /// <summary>Another process can run a whole pass inside this one, and leave a session dirty that was not when this one began.</summary>
    [Fact]
    public void ASessionAnotherPassLeftDirty_StaysDirty()
    {
        WriteThreeSessions();
        _ = Engine().ProjectIncremental();
        WriteSession(store, Broken, [Turn("broken-2", Broken, 5, inputTokens: 7)]);
        long marker = store.GetWriteMarker();
        BrokenReader reader = new(
            store, Unreadable, () => store.SetProjectionDirtyState(new DirtyProjectionState(marker, marker, ["c-last"], IsWildcard: false)));

        _ = Engine(reader).ProjectIncremental();

        Assert.Equal([Broken, "c-last"], store.GetProjectionDirtyState()?.Keys?.Order(StringComparer.Ordinal));
        Assert.Equal([Broken, "c-last"], Engine().ProjectIncremental().RebuiltKeys);
    }

    [Fact]
    public void TheTotalsOfTheHarness_CountTheSessionsThatCanBeRead()
    {
        WriteThreeSessions();

        (ProjectionPassReport pass, IReadOnlyList<HarnessRollupRow> rollups) = Service(new BrokenReader(store, Unreadable)).ProjectAll();

        Assert.Equal([Broken], pass.FailedKeys);
        AssertHalfOfTheInputWasCached(Assert.Single(rollups));
    }

    /// <summary>A clean works the totals out from the start, also for the sessions of other harnesses.</summary>
    [Fact]
    public void TotalsWorkedOutFromTheStart_LeaveABrokenSessionOut()
    {
        WriteThreeSessions();

        AssertHalfOfTheInputWasCached(Assert.Single(Service(new BrokenReader(store, Unreadable)).ProjectRunsAndHarnesses()));
    }

    /// <summary>A large broken session is left to a maintenance pass, so the page request does not know yet that it is broken.</summary>
    [Fact]
    public void APageRequest_AnswersWhileTheSessionItDefersIsBroken()
    {
        WriteThreeSessions();
        WriteSession(store, Broken, [Turn("broken-2", Broken, 5, inputTokens: 7)]);
        BrokenReader reader = new(store, Unreadable);
        FakePricingRepository pricing = new();
        KyberBridgeEngine bridge = new(
            store,
            store,
            store,
            pricing,
            new CanonSessionProjectorEngine(reader, store, store, pricing, new FakeTextTokenizer(), store, readPathSessionRecordBudget: 1),
            new CanonRollupsEngine(reader, store, store, pricing));

        bridge.EnsureProjected();

        Assert.Equal(["a-first", "c-last"], StoredSessions());
        Assert.Single(((IProjectionStore)store).ListHarnessRollups());
    }

    private static void AssertHalfOfTheInputWasCached(HarnessRollupRow row) => Assert.Equal(0.5, row.CacheHitRate);

    private CanonProjectionService Service(BrokenReader reader) =>
        new(store, store, store, Engine(reader), new CanonRollupsEngine(reader, store, store, new FakePricingRepository()));

    private void WriteThreeSessions()
    {
        foreach (string key in (string[])["a-first", Broken, "c-last"])
        {
            WriteSession(store, key, [Turn(key + "-1", key, 0, inputTokens: InputOf(key), cacheRead: 100, outputTokens: 10)]);
        }
    }

    /// <summary>The healthy sessions read half their input from the cache together, and neither does so alone.</summary>
    private static long InputOf(string key) => key switch { "a-first" => 50, "c-last" => 150, _ => 9_000 };

    private string[] StoredSessions() =>
        [.. ((IProjectionStore)store).ListSessionHeaders().Select(static header => header.SessionId).Order(StringComparer.Ordinal)];

    private CanonSessionProjectorEngine Engine(Exception failure) => Engine(new BrokenReader(store, failure));

    private CanonSessionProjectorEngine Engine(IRelationalStoreReader? reader = null) =>
        new(reader ?? store, store, store, new FakePricingRepository(), new FakeTextTokenizer(), store);

    private static CollectedBatch FileOf(string sessionKey) => new(
        Source: new CollectedSource("claude-code", SourceKind.File, $"/transcripts/{sessionKey}.jsonl"),
        Sessions: [new CollectedSession(sessionKey, "claude-code", sessionKey, Workspace: null, Title: null, ReportedUsage: [])],
        Records: [Turn(sessionKey + "-1", sessionKey, 0, inputTokens: 100)],
        Problems: []);

    /// <summary>A store that refuses what a pass worked out for a session.</summary>
    public class RefusingProjectionStore : DispatchProxy
    {
        private IProjectionStore? inner;

        /// <summary>Wraps <paramref name="inner"/>.</summary>
        /// <returns>The store that refuses.</returns>
        public static IProjectionStore Over(IProjectionStore inner)
        {
            IProjectionStore store = Create<IProjectionStore, RefusingProjectionStore>();
            ((RefusingProjectionStore)store).inner = inner;
            return store;
        }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == nameof(IProjectionStore.ReplaceSessionsWithFindings)
                ? throw new DashValidationException("CONSTRAINT", "Duplicate finding_id")
                : targetMethod?.Invoke(inner, args);
    }

    /// <summary>A store in which nothing of one session can be read.</summary>
    private sealed class BrokenReader(IRelationalStoreReader inner, Exception failure, Action? beforeFailing = null)
        : DelegatingRelationalStoreReader(inner)
    {
        public override IReadOnlyList<CollectedRecord> SessionRecordsForRebuild(string sessionKey)
        {
            if (!string.Equals(sessionKey, Broken, StringComparison.Ordinal))
            {
                return base.SessionRecordsForRebuild(sessionKey);
            }

            beforeFailing?.Invoke();
            throw failure;
        }

        public override IReadOnlyList<SessionReportFigure> SessionReportFigures(IReadOnlyCollection<string> sessionKeys, IModelPricingLookup? pricing = null) =>
            sessionKeys.Contains(Broken, StringComparer.Ordinal) ? throw failure : base.SessionReportFigures(sessionKeys, pricing);
    }
}
