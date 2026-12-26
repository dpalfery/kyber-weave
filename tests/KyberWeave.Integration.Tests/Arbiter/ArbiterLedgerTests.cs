using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KyberWeave.Core.Arbiter.Facts;
using KyberWeave.Core.Arbiter.Rules;
using Xunit;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// Contract for task 1.5: the ledger (<c>kyber-arbiter.ledger/v1</c>) and the
/// decision log (<c>kyber-arbiter.decision/v1</c>). RED:
/// <see cref="InFlightLedger"/> and <see cref="DecisionLog"/> do not exist yet.
/// Covers the schemas (fields exactly as designed), locked appends that never
/// interleave and fail closed on an unavailable lock, partial-line tolerance on
/// reads, pre/post pairing by call-id then pair-digest, the queries the rules
/// read (in-flight, concurrent, completed, <c>REPEAT</c>) and the
/// no-secrets rule (prompts and code appear only as digests).
/// </summary>
public sealed class ArbiterLedgerTests : IDisposable
{
    private static readonly FakeIdGenerator Ids = new();

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "kw-arbiter-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string ArbiterDirectory => Path.Combine(_root, "artifacts", "arbiter");

    private static DateTimeOffset At(int seconds) =>
        new DateTimeOffset(2025, 10, 1, 12, 0, 0, TimeSpan.Zero).AddSeconds(seconds);

    private static ArbiterLedgerEvent NewEvent(
        DateTimeOffset at,
        string phase,
        string? callId = null,
        string? pairDigest = null,
        string? trigger = null,
        string? target = null,
        string? caller = null,
        string? callerSource = null,
        IReadOnlyList<string>? taskFiles = null,
        ArbiterLedgerHeaders? headers = null,
        ArbiterReturnMarkers? returnsMarkers = null,
        string harness = "test-harness",
        string? session = "session-1")
        => new(
            Ids.NewSortableId(at), at, ArbiterSources.Hook, harness, session, phase)
        {
            CallId = callId,
            PairDigest = pairDigest,
            Trigger = trigger,
            Target = target,
            Caller = caller,
            CallerSource = callerSource ?? (caller is null ? null : ArbiterCallerSources.Harness),
            TaskFiles = taskFiles,
            Headers = headers,
            Returns = returnsMarkers,
        };

    private static ArbiterDecisionRecord Decision(
        DateTimeOffset at,
        string outcome,
        string[] ruleIds,
        string planFile = "docs/plans/plan.md",
        string planDigest = "plan-digest-1",
        string? task = "T3",
        string? ledgerId = null)
        => new(
            Ids.NewSortableId(at),
            at,
            ArbiterSources.Hook,
            "test-harness",
            "session-1",
            ledgerId ?? "ledger-1",
            "delegate",
            "conductor",
            ArbiterCallerSources.Harness,
            "dev-medium",
            planFile,
            planDigest,
            task,
            "ruleset-sha",
            [.. ruleIds.Select(id => new ArbiterDecisionRule(
                id, 0, "beyond-files", null, null, null, outcome, [], "one line of evidence"))],
            new ArbiterProviderRecord(
                "rules", null, null, null, null, ArbiterProviderStatuses.ShortCircuited),
            outcome,
            1,
            42);

    private static string Sha256Hex(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static void AssertKeys(JsonElement element, params string[] expected)
    {
        string[] actual = [.. element.EnumerateObject().Select(property => property.Name)];
        Assert.Equal(
            expected.OrderBy(name => name, StringComparer.Ordinal).ToArray(),
            actual.OrderBy(name => name, StringComparer.Ordinal).ToArray());
    }

    // ---- Schemas (acceptance 1) ----

    [Fact]
    public async Task LedgerSchema_FieldsExactlyAsDesigned()
    {
        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);
        DateTimeOffset at = At(0);
        ArbiterLedgerEvent ev = new ArbiterLedgerEvent(
            Ids.NewSortableId(at), at, ArbiterSources.Hook, "pi", "session-1", ArbiterLedgerPhases.Pre)
        {
            CallId = "call-1",
            PairDigest = "pair-digest",
            PreId = "pre-1",
            Caller = "conductor",
            CallerSource = ArbiterCallerSources.Harness,
            Target = "dev-medium",
            Trigger = "delegate",
            Marker = "delegate",
            Headers = new ArbiterLedgerHeaders("docs/plans/plan.md", "T3", "infra-workflow", "finding-1", "csharp"),
            TaskFiles = ["docs/plans/plan.md"],
            Snapshot = new ArbiterSnapshot(
                "head-sha", new Dictionary<string, string> { ["src/a.cs"] = "blob-1" }),
            ChangedPaths = ["src/a.cs"],
            Returns = new ArbiterReturnMarkers("PASS", "DONE", ["T3=complete"]),
            BodyNamesPlanningPath = true,
            DecisionId = "decision-1",
        };

        await ledger.AppendAsync(ev);

        string[] expectedLedgerLocation = ["arbiter", "ledger.jsonl"];
        string[] actualLedgerLocation =
            [Path.GetFileName(Path.GetDirectoryName(ledger.FilePath))!, Path.GetFileName(ledger.FilePath)];
        Assert.Equal(expectedLedgerLocation, actualLedgerLocation);
        Assert.Equal(Path.Combine(ArbiterDirectory, ".lock"), ledger.LockFilePath);

        string[] lines = await File.ReadAllLinesAsync(ledger.FilePath);
        Assert.Single(lines);
        using JsonDocument doc = JsonDocument.Parse(lines[0]);
        Assert.Equal("kyber-arbiter.ledger/v1", doc.RootElement.GetProperty("schema").GetString());
        string? atText = doc.RootElement.GetProperty("at").GetString();
        Assert.NotNull(atText);
        Assert.EndsWith("Z", atText, StringComparison.Ordinal);
        Assert.StartsWith("2025-10-01T12:00:00", atText, StringComparison.Ordinal);
        AssertKeys(
            doc.RootElement,
            "schema", "id", "at", "source", "harness", "session", "phase",
            "call-id", "pair-digest", "pre-id",
            "caller", "caller-source", "target", "trigger", "marker",
            "headers", "task-files", "snapshot", "changed-paths", "returns",
            "body-names-planning-path", "decision-id");
        AssertKeys(doc.RootElement.GetProperty("headers"), "plan-file", "task", "lens", "refute", "technology");
        AssertKeys(
            doc.RootElement.GetProperty("returns"),
            "task-review", "planner-status", "attested");
        AssertKeys(doc.RootElement.GetProperty("snapshot"), "head", "blobs");
    }

    [Fact]
    public async Task DecisionSchema_FieldsExactlyAsDesigned()
    {
        DecisionLog decisions = RealArbiterState.Decisions(ArbiterDirectory);
        DateTimeOffset at = At(0);
        ArbiterDecisionRule rule = new ArbiterDecisionRule(
            "KW-ARB-SCOPE-002", 1, "beyond-files", [0.86], 0.91, 0.6, RuleEffects.Escalate,
            [new ArbiterRuleFactRef("plan.task.files", "derived")],
            "delegation asks to refactor GateRunner");
        ArbiterProviderRecord provider = new ArbiterProviderRecord(
            "model", "https://api.example.com", "jev-1.13.0",
            new ArbiterProviderUsage(512, 64), 812, ArbiterProviderStatuses.Answered);
        ArbiterDecisionRecord decision = new ArbiterDecisionRecord(
            Ids.NewSortableId(at), at, ArbiterSources.Hook, "pi", "session-1",
            "ledger-1", "delegate", "conductor", ArbiterCallerSources.Harness,
            "dev-medium", "docs/plans/plan.md", "plan-digest", "T3",
            "ruleset-sha", [rule], provider, RuleEffects.Escalate, 1, 42);

        await decisions.AppendAsync(decision);

        Assert.Equal(Path.Combine(ArbiterDirectory, "decisions.jsonl"), decisions.FilePath);
        string[] lines = await File.ReadAllLinesAsync(decisions.FilePath);
        Assert.Single(lines);
        using JsonDocument doc = JsonDocument.Parse(lines[0]);
        Assert.Equal("kyber-arbiter.decision/v1", doc.RootElement.GetProperty("schema").GetString());
        AssertKeys(
            doc.RootElement,
            "schema", "id", "at", "source", "harness", "session",
            "ledger-id", "trigger", "caller", "caller-source",
            "target", "plan-file", "plan-digest", "task", "rule-set",
            "rules", "provider", "outcome", "repeat", "duration-ms");
        Assert.Single(doc.RootElement.GetProperty("rules").EnumerateArray());
        AssertKeys(
            doc.RootElement.GetProperty("rules")[0],
            "id", "step", "answer", "probabilities", "confidence", "threshold",
            "effect", "facts", "evidence");
        AssertKeys(doc.RootElement.GetProperty("rules")[0].GetProperty("facts")[0], "name", "label");
        AssertKeys(
            doc.RootElement.GetProperty("provider"),
            "kind", "endpoint-origin", "model", "usage", "latency-ms", "status");
        Assert.Equal(1, doc.RootElement.GetProperty("repeat").GetInt32());
        Assert.Equal(42, doc.RootElement.GetProperty("duration-ms").GetInt32());
    }

    [Fact]
    public async Task Append_WritesCompleteLines_WithSortableUniqueIds()
    {
        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);
        ArbiterLedgerEvent first = NewEvent(At(0), ArbiterLedgerPhases.Pre);
        ArbiterLedgerEvent second = NewEvent(At(1), ArbiterLedgerPhases.Post);

        await ledger.AppendAsync(first);
        await ledger.AppendAsync(second);

        Assert.Equal(2, (await File.ReadAllLinesAsync(ledger.FilePath)).Length);
        IReadOnlyList<ArbiterLedgerEvent> events = ledger.ReadAll();
        Assert.Equal(2, events.Count);
        Assert.Equal(first.Id, events[0].Id);
        Assert.Equal(second.Id, events[1].Id);
        Assert.True(
            string.CompareOrdinal(events[0].Id, events[1].Id) < 0,
            $"expected sortable ids but '{events[0].Id}' >= '{events[1].Id}'");

        // Same timestamp: the random suffix keeps ids unique.
        Assert.NotEqual(Ids.NewSortableId(At(2)), Ids.NewSortableId(At(2)));
    }

    [Fact]
    public async Task Append_WhenLockUnavailable_FailsClosedAndWritesNothing()
    {
        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);
        Directory.CreateDirectory(ArbiterDirectory);

        // Another process (or handle) holding .lock with FileShare.None is the
        // contention the design names; the append must fail closed, not wait.
        long started;
        IOException failure;
        using (File.Open(ledger.LockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            started = Stopwatch.GetTimestamp();
            failure = await Assert.ThrowsAnyAsync<IOException>(() =>
                ledger.AppendAsync(NewEvent(At(0), ArbiterLedgerPhases.Pre)));
        }

        TimeSpan waited = Stopwatch.GetElapsedTime(started);

        Assert.Contains(".lock", failure.Message, StringComparison.Ordinal);
        Assert.InRange(waited.TotalMilliseconds, 450, 10_000);
        Assert.False(File.Exists(ledger.FilePath), "a failed append must not have written a line");
    }

    // ---- Concurrency (acceptance 2 and 6) ----

    [Fact]
    public async Task ConcurrentAppenders_NeverInterleaveLines()
    {
        // Four concurrent hook-like writers, eight appends each. The sizing is
        // deliberate: every append serializes on .lock, and a writer that waits
        // past the 500 ms hook budget fails closed by design, so the test keeps
        // the serialized work far below that budget even under a loaded runner.
        const int Writers = 4;
        const int AppendsPerWriter = 8;

        DateTimeOffset baseAt = At(0);
        List<Task> writers = [];
        for (int writer = 0; writer < Writers; writer++)
        {
            // One InFlightLedger instance per writer: the mutual exclusion under
            // test is the OS-level lock on .lock (FileShare.None), not any shared
            // in-process state, exactly as it would be between hook processes.
            InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);
            string harness = $"harness-{writer}";
            writers.Add(Task.Run(async () =>
            {
                for (int append = 0; append < AppendsPerWriter; append++)
                {
                    await ledger.AppendAsync(NewEvent(
                        baseAt.AddSeconds((writer * AppendsPerWriter) + append),
                        ArbiterLedgerPhases.Pre,
                        harness: harness,
                        session: null));
                }
            }));
        }

        await Task.WhenAll(writers);

        IReadOnlyList<ArbiterLedgerEvent> events = RealArbiterState.Ledger(ArbiterDirectory).ReadAll();
        Assert.Equal(Writers * AppendsPerWriter, events.Count);
        Assert.Equal(Writers * AppendsPerWriter, events.Select(e => e.Id).Distinct().Count());
        Assert.All(events, e =>
        {
            Assert.Equal("kyber-arbiter.ledger/v1", e.Schema);
            Assert.Matches(@"^harness-\d+$", e.Harness);
        });
    }

    [Fact]
    public async Task TwentyConcurrentHookSizedAppends_FinishWellUnderFiveSeconds_AndLoseNoRow()
    {
        // One project ledger, already as long as a busy run's (the read window's worth of realistic rows), and the
        // burst a fan-out produces: twelve to twenty hooks in the same second. An append that held the lock across
        // its pairing read made the later writers miss the 500 ms lock budget, so their rows were lost - and a lost
        // post row leaves its dispatch in flight for the rest of the run. The critical section is the append alone
        // now, so every row lands, quickly.
        Directory.CreateDirectory(ArbiterDirectory);
        InFlightLedger seeded = RealArbiterState.Ledger(ArbiterDirectory);
        List<ArbiterLedgerEvent> seed = [];
        for (int index = 0; index < 4000; index++)
        {
            string suffix = index.ToString(CultureInfo.InvariantCulture);
            seed.Add(NewEvent(
                At(index),
                ArbiterLedgerPhases.Pre,
                callId: index < 20 ? $"hook-call-{suffix}" : null,
                pairDigest: "seed-digest-" + suffix,
                trigger: "delegate",
                target: "dev-easy",
                caller: "conductor",
                taskFiles:
                [
                    "3-Domain/HotshotLogistics.Contracts/Services/IJobService.cs",
                    "2-Application/HotshotLogistics.Application/Services/JobService.cs",
                    "1-Presentation/HotshotLogistics.Api/Models/JobStatusSummaryResponse.cs",
                    "1-Presentation/HotshotLogistics.Api/Controllers/JobController.cs",
                    "5-Test/tests/HotshotLogistics.IntegrationTests/JobControllerIntegrationTests.cs",
                ],
                headers: new ArbiterLedgerHeaders(PlanFile: "6-Docs/plans/2026-11-20-dashboard-job-status-cards.md", Task: "T" + suffix)));
        }

        await File.WriteAllLinesAsync(
            seeded.FilePath,
            seed.Select(record => JsonSerializer.Serialize(record)).ToArray(),
            TestContext.Current.CancellationToken);

        const int Hooks = 20;
        long started = Stopwatch.GetTimestamp();
        Task[] appends =
        [
            .. Enumerable.Range(0, Hooks).Select(index => Task.Run(() => seeded.AppendAsync(NewEvent(
                At(5000 + index),
                ArbiterLedgerPhases.Post,
                callId: $"hook-call-{index.ToString(CultureInfo.InvariantCulture)}",
                trigger: "delegate",
                target: "dev-easy",
                caller: "conductor",
                headers: new ArbiterLedgerHeaders(PlanFile: "6-Docs/plans/2026-11-20-dashboard-job-status-cards.md", Task: "T" + index.ToString(CultureInfo.InvariantCulture)))))),
        ];
        await Task.WhenAll(appends);
        TimeSpan elapsed = Stopwatch.GetElapsedTime(started);

        Assert.True(elapsed < TimeSpan.FromSeconds(5), $"20 concurrent appends took {elapsed.TotalSeconds:F2}s");
        IReadOnlyList<ArbiterLedgerEvent> events = RealArbiterState.Ledger(ArbiterDirectory).ReadAll();
        Assert.Equal(4000 + Hooks, events.Count);
        string[] claims =
        [
            .. events.Where(e => e.Phase == ArbiterLedgerPhases.Post && e.PreId is not null).Select(e => e.PreId!),
        ];
        Assert.Equal(Hooks, claims.Length);
        Assert.Equal(Hooks, claims.Distinct(StringComparer.Ordinal).Count());
    }

    // ---- Reads (acceptance 3) ----

    [Fact]
    public async Task Read_IgnoresFinalLineWithoutNewline()
    {
        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);
        await ledger.AppendAsync(NewEvent(At(0), ArbiterLedgerPhases.Pre));
        await ledger.AppendAsync(NewEvent(At(1), ArbiterLedgerPhases.Post));

        // A crashed writer leaves a torn final line; readers must ignore it.
        await File.AppendAllTextAsync(ledger.FilePath, "{\"schema\":\"kyber-arbiter.ledger/v1");

        Assert.Equal(2, ledger.ReadAll().Count);
    }

    [Fact]
    public async Task ConcurrentPostAppends_EachPreIsClaimedAtMostOnce()
    {
        // MatchPre reads the file with no lock and the append takes it afterwards, so
        // posts racing each other all saw the same unpaired pre and every one of them
        // claimed it. Pairing has to happen under the same lock as the write.
        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);
        const string digest = "shared-pair-digest";
        List<string> preIds = [];
        for (int index = 0; index < 3; index++)
        {
            ArbiterLedgerEvent pre = NewEvent(At(index), ArbiterLedgerPhases.Pre, pairDigest: digest);
            preIds.Add(pre.Id);
            await ledger.AppendAsync(pre);
        }

        const int posts = 8;

        // Task.Run, not bare calls: an uncontended append completes synchronously, so
        // plain calls would serialise on one thread and never overlap the read with the
        // write. Real hook processes race here, so the test has to as well.
        Task[] appends = [.. Enumerable.Range(0, posts).Select(index => Task.Run(() =>
            ledger.AppendAsync(NewEvent(At(100 + index), ArbiterLedgerPhases.Post, pairDigest: digest))))];
        await Task.WhenAll(appends);

        List<string> claims = [.. ledger.ReadAll()
            .Where(e => e.Phase == ArbiterLedgerPhases.Post && e.PreId is not null)
            .Select(e => e.PreId!)];
        Assert.Equal(claims.Count, claims.Distinct(StringComparer.Ordinal).Count());
        Assert.All(claims, claim => Assert.Contains(claim, preIds));
    }

    // ---- Pairing (acceptance 4) ----

    [Fact]
    public async Task Pairing_ByCallId()
    {
        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);
        ArbiterLedgerEvent pre = NewEvent(At(0), ArbiterLedgerPhases.Pre, callId: "call-1", pairDigest: "digest-a");
        await ledger.AppendAsync(pre);
        ArbiterLedgerEvent post = NewEvent(At(1), ArbiterLedgerPhases.Post, callId: "call-1", pairDigest: "digest-b");
        await ledger.AppendAsync(post);

        IReadOnlyList<ArbiterLedgerEvent> events = ledger.ReadAll();
        Assert.Equal(pre.Id, events[1].PreId);
        Assert.Equal(pre.Id, ledger.MatchPre(post));
    }

    [Fact]
    public async Task Pairing_ByDigest_OldestUnpairedFirst_CallIdWinsWhenPresent()
    {
        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);
        ArbiterLedgerEvent pre1 = NewEvent(At(0), ArbiterLedgerPhases.Pre, pairDigest: "digest-same");
        ArbiterLedgerEvent pre2 = NewEvent(At(1), ArbiterLedgerPhases.Pre, pairDigest: "digest-same");
        ArbiterLedgerEvent pre3 = NewEvent(At(2), ArbiterLedgerPhases.Pre, callId: "call-9", pairDigest: "digest-x");
        await ledger.AppendAsync(pre1);
        await ledger.AppendAsync(pre2);
        await ledger.AppendAsync(pre3);

        ArbiterLedgerEvent post1 = NewEvent(At(3), ArbiterLedgerPhases.Post, pairDigest: "digest-same");
        await ledger.AppendAsync(post1);
        ArbiterLedgerEvent post2 = NewEvent(At(4), ArbiterLedgerPhases.Post, pairDigest: "digest-same");
        await ledger.AppendAsync(post2);
        ArbiterLedgerEvent post3 = NewEvent(At(5), ArbiterLedgerPhases.Post, callId: "call-9", pairDigest: "digest-other");
        await ledger.AppendAsync(post3);

        IReadOnlyList<ArbiterLedgerEvent> events = ledger.ReadAll();
        Assert.Equal(pre1.Id, events[3].PreId);
        Assert.Equal(pre2.Id, events[4].PreId);
        Assert.Equal(pre3.Id, events[5].PreId);

        Assert.Null(ledger.MatchPre(NewEvent(At(6), ArbiterLedgerPhases.Post, pairDigest: "digest-unknown")));
    }

    // ---- Queries (acceptance 5) ----

    [Fact]
    public async Task InFlightPaths_ReturnsTaskFilesOfOtherUnpairedDelegatePreEvents()
    {
        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);
        ArbiterLedgerEvent a = NewEvent(At(0), ArbiterLedgerPhases.Pre, trigger: "delegate", taskFiles: ["docs/plans/a.md"]);
        ArbiterLedgerEvent b = NewEvent(At(1), ArbiterLedgerPhases.Pre, trigger: "delegate", taskFiles: ["docs/plans/b.md"]);
        ArbiterLedgerEvent c = NewEvent(At(2), ArbiterLedgerPhases.Pre, callId: "call-c", trigger: "delegate", taskFiles: ["docs/plans/c.md"]);
        ArbiterLedgerEvent lens = NewEvent(At(3), ArbiterLedgerPhases.Pre, trigger: "lens.spawn", taskFiles: ["docs/plans/lens.md"]);
        await ledger.AppendAsync(a);
        await ledger.AppendAsync(b);
        await ledger.AppendAsync(c);
        await ledger.AppendAsync(lens);
        await ledger.AppendAsync(NewEvent(At(4), ArbiterLedgerPhases.Post, callId: "call-c"));

        string[] allUnpaired = ["docs/plans/a.md", "docs/plans/b.md"];
        string[] excludingA = ["docs/plans/b.md"];
        Assert.Equal(allUnpaired, ledger.InFlightPaths());
        Assert.Equal(excludingA, ledger.InFlightPaths(excludeEventId: a.Id));
    }

    /// <summary>
    /// A second attempt at the same task is not a concurrent writer of its own files when the first was an advisory
    /// evaluation. The second end-to-end tiered run asked the Arbiter about task 1.2, was allowed, then spent the turn
    /// on another task's escalation and never dispatched it; every later attempt at 1.2 saw that unpaired earlier
    /// evaluation as work in flight and answered <c>overlaps-in-flight</c> (KW-ARB-READY-001), so the task was refused
    /// three times and never delivered.
    /// </summary>
    [Fact]
    public async Task InFlightPaths_DoesNotCountAnEarlierServedAttemptAtTheSameTask()
    {
        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);
        const string plan = "docs/plans/2026-11-17-slug-and-shape-helpers.md";
        ArbiterLedgerHeaders task12 = new(plan, "1.2");
        ArbiterLedgerHeaders task13 = new(plan, "1.3");
        ArbiterLedgerEvent firstAttempt = NewEvent(At(0), ArbiterLedgerPhases.Pre,
            trigger: "delegate", taskFiles: ["src/WordCount.cs"], headers: task12, harness: "serve");
        ArbiterLedgerEvent otherTask = NewEvent(At(1), ArbiterLedgerPhases.Pre,
            trigger: "delegate", taskFiles: ["src/Truncate.cs"], headers: task13, harness: "serve");
        ArbiterLedgerEvent retry = NewEvent(At(2), ArbiterLedgerPhases.Pre,
            trigger: "delegate", taskFiles: ["src/WordCount.cs"], headers: task12, harness: "serve");
        await ledger.AppendAsync(firstAttempt);
        await ledger.AppendAsync(otherTask);
        await ledger.AppendAsync(retry);

        // Only the other task's files are in flight for the retry; the earlier attempt at the same task is not.
        Assert.Equal(["src/Truncate.cs"], ledger.InFlightPaths(excludeEventId: retry.Id));
        // The other task still sees this task's unpaired attempts: they are a different task's work.
        Assert.Equal(["src/WordCount.cs"], ledger.InFlightPaths(excludeEventId: otherTask.Id));
    }

    /// <summary>
    /// A hook event is a dispatch the harness itself reported, so it keeps holding its files for the whole run: a
    /// retry of the same task is refused while that dispatch has no return.
    /// </summary>
    [Fact]
    public async Task InFlightPaths_AHookDispatchOfTheSameTaskStillHoldsItsFiles()
    {
        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);
        const string plan = "docs/plans/2026-11-17-slug-and-shape-helpers.md";
        ArbiterLedgerHeaders task12 = new(plan, "1.2");
        ArbiterLedgerEvent dispatch = NewEvent(At(0), ArbiterLedgerPhases.Pre,
            trigger: "delegate", taskFiles: ["src/WordCount.cs"], headers: task12, harness: "copilot-cli");
        ArbiterLedgerEvent retry = NewEvent(At(1), ArbiterLedgerPhases.Pre,
            trigger: "delegate", taskFiles: ["src/WordCount.cs"], headers: task12, harness: "copilot-cli");
        await ledger.AppendAsync(dispatch);
        await ledger.AppendAsync(retry);

        Assert.Equal(["src/WordCount.cs"], ledger.InFlightPaths(excludeEventId: retry.Id));
    }

    /// <summary>
    /// The distinction is the earlier event's, not the retry's: a hook dispatch is a worker the harness started, so a
    /// served retry of the same task must still see it as overlap. Keying on the retry's harness would let a serve
    /// evaluation hide a real concurrent writer and dispatch a second one to the same files.
    /// </summary>
    [Fact]
    public async Task InFlightPaths_AServedRetryStillSeesAHookDispatchOfTheSameTask()
    {
        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);
        const string plan = "docs/plans/2026-11-17-slug-and-shape-helpers.md";
        ArbiterLedgerHeaders task12 = new(plan, "1.2");
        ArbiterLedgerEvent dispatch = NewEvent(At(0), ArbiterLedgerPhases.Pre,
            trigger: "delegate", taskFiles: ["src/WordCount.cs"], headers: task12, harness: "copilot-cli");
        ArbiterLedgerEvent retry = NewEvent(At(1), ArbiterLedgerPhases.Pre,
            trigger: "delegate", taskFiles: ["src/WordCount.cs"], headers: task12, harness: "serve");
        await ledger.AppendAsync(dispatch);
        await ledger.AppendAsync(retry);

        Assert.Equal(["src/WordCount.cs"], ledger.InFlightPaths(excludeEventId: retry.Id));
    }

    /// <summary>
    /// A served evaluation that never ran a worker does not hold a file against a hook retry of the same task either:
    /// the exclusion follows the earlier event, so a harness whose dispatch runs through its own hook is not blocked by
    /// a served ghost from the same task.
    /// </summary>
    [Fact]
    public async Task InFlightPaths_AServedEvaluationDoesNotHoldAFileAgainstAHookRetryOfTheSameTask()
    {
        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);
        const string plan = "docs/plans/2026-11-17-slug-and-shape-helpers.md";
        ArbiterLedgerHeaders task12 = new(plan, "1.2");
        ArbiterLedgerEvent ghost = NewEvent(At(0), ArbiterLedgerPhases.Pre,
            trigger: "delegate", taskFiles: ["src/WordCount.cs"], headers: task12, harness: "serve");
        ArbiterLedgerEvent retry = NewEvent(At(1), ArbiterLedgerPhases.Pre,
            trigger: "delegate", taskFiles: ["src/WordCount.cs"], headers: task12, harness: "copilot-cli");
        await ledger.AppendAsync(ghost);
        await ledger.AppendAsync(retry);

        Assert.Empty(ledger.InFlightPaths(excludeEventId: retry.Id));
    }

    [Fact]
    public async Task ConcurrentWriters_ReturnsTaskFilesOfOverlappingWriterDispatches()
    {
        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);
        ArbiterLedgerEvent pre1 = NewEvent(At(0), ArbiterLedgerPhases.Pre, callId: "c1", trigger: "delegate", taskFiles: ["src/f1.cs"]);
        ArbiterLedgerEvent pre2 = NewEvent(At(1), ArbiterLedgerPhases.Pre, callId: "c2", trigger: "delegate", taskFiles: ["src/f2.cs"]);
        ArbiterLedgerEvent pre3 = NewEvent(At(5), ArbiterLedgerPhases.Pre, callId: "c3", trigger: "delegate", taskFiles: ["src/f3.cs"]);
        ArbiterLedgerEvent pre4 = NewEvent(At(1), ArbiterLedgerPhases.Pre, callId: "c4", trigger: "delegate", taskFiles: ["src/f4.cs"]);
        ArbiterLedgerEvent explore = NewEvent(At(1), ArbiterLedgerPhases.Pre, callId: "c5", trigger: "investigate");
        await ledger.AppendAsync(pre1);
        await ledger.AppendAsync(pre2);
        await ledger.AppendAsync(pre3);
        await ledger.AppendAsync(pre4);
        await ledger.AppendAsync(explore);
        await ledger.AppendAsync(NewEvent(At(2), ArbiterLedgerPhases.Post, callId: "c1"));
        await ledger.AppendAsync(NewEvent(At(3), ArbiterLedgerPhases.Post, callId: "c2"));
        await ledger.AppendAsync(NewEvent(At(6), ArbiterLedgerPhases.Post, callId: "c3"));

        // [t0,t2] overlaps pre2's [t1,t3] and unpaired pre4 (in flight since t1), not pre3's [t5,t6]. The read-only
        // dispatch writes nothing, so it neither adds paths nor makes the window unattributable.
        ConcurrentDispatches withPre1 = ledger.ConcurrentWriters(pre1.Id, ledger.ReadAll().First(e => e.PreId == pre1.Id).Id)!;
        Assert.Equal(["src/f2.cs", "src/f4.cs"], withPre1.Paths);
        Assert.False(withPre1.AnyWithoutFiles);

        // An unpaired pre event stays in flight, so pre4 also overlaps pre3's later window; pre1 and pre2 do not.
        ConcurrentDispatches withPre3 = ledger.ConcurrentWriters(pre3.Id, ledger.ReadAll().First(e => e.PreId == pre3.Id).Id)!;
        Assert.Equal(["src/f4.cs"], withPre3.Paths);
    }

    [Fact]
    public async Task ConcurrentWriters_FlagsASiblingWithNoFiles_AndSkipsRefusedAndStaleDispatches()
    {
        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);
        ArbiterLedgerEvent stale = NewEvent(At(-5 * 3600), ArbiterLedgerPhases.Pre, callId: "old", trigger: "delegate");
        ArbiterLedgerEvent refused = NewEvent(At(0), ArbiterLedgerPhases.Pre, callId: "r", trigger: "delegate");
        ArbiterLedgerEvent mine = NewEvent(At(1), ArbiterLedgerPhases.Pre, callId: "m", trigger: "delegate", taskFiles: ["src/m.cs"]);
        await ledger.AppendAsync(stale);
        await ledger.AppendAsync(refused);
        await ledger.AppendAsync(mine);
        await ledger.AppendAsync(NewEvent(At(9), ArbiterLedgerPhases.Post, callId: "m"));
        string post = ledger.ReadAll().First(e => e.PreId == mine.Id).Id;

        ConcurrentDispatches clean = ledger.ConcurrentWriters(mine.Id, post, new HashSet<string> { refused.Id })!;
        Assert.Empty(clean.Paths);
        Assert.False(clean.AnyWithoutFiles);

        ConcurrentDispatches unknown = ledger.ConcurrentWriters(mine.Id, post)!;
        Assert.True(unknown.AnyWithoutFiles);
        Assert.Null(ledger.ConcurrentWriters("missing", post));
    }

    [Fact]
    public async Task CompletedTasks_CountsPassResultsAndCompleteAttestations()
    {
        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);
        await ledger.AppendAsync(NewEvent(
            At(0), ArbiterLedgerPhases.Post,
            headers: new ArbiterLedgerHeaders(Task: "T3"),
            returnsMarkers: new ArbiterReturnMarkers(TaskReview: "PASS")));
        await ledger.AppendAsync(NewEvent(
            At(1), ArbiterLedgerPhases.Post,
            headers: new ArbiterLedgerHeaders(Task: "T7"),
            returnsMarkers: new ArbiterReturnMarkers(TaskReview: "FAIL")));
        await ledger.AppendAsync(NewEvent(
            At(2), ArbiterLedgerPhases.Post,
            returnsMarkers: new ArbiterReturnMarkers(Attested: ["T4=complete", "T1=red"])));
        await ledger.AppendAsync(NewEvent(
            At(3), ArbiterLedgerPhases.Post,
            headers: new ArbiterLedgerHeaders(Task: "T9"),
            returnsMarkers: new ArbiterReturnMarkers(Attested: ["T9=red"])));

        string[] completed = ["T3", "T4"];
        Assert.Equal(completed, ledger.CompletedTasks());
    }

    /// <summary>A ledger written before test-first moved to one worker still carries red-evidence; it reads as before.</summary>
    [Fact]
    public void ALedgerLineWithTheRetiredRedEvidenceMarkerStillReads()
    {
        Directory.CreateDirectory(ArbiterDirectory);
        string line = ArbiterJson.Serialize(NewEvent(
            At(0), ArbiterLedgerPhases.Post,
            headers: new ArbiterLedgerHeaders(Task: "T2"),
            returnsMarkers: new ArbiterReturnMarkers(TaskReview: "PASS")));
        string old = line.Replace("\"task-review\":", "\"red-evidence\":\"3 failing tests\",\"task-review\":", StringComparison.Ordinal);
        Assert.Contains("red-evidence", old, StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(ArbiterDirectory, InFlightLedger.FileName), old + "\n");

        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);

        Assert.Single(ledger.ReadAll());
        Assert.Equal(["T2"], ledger.CompletedTasks());
    }

    [Fact]
    public void Reads_IgnoreNullDecisionLines_InsteadOfThrowing()
    {
        Directory.CreateDirectory(ArbiterDirectory);
        File.WriteAllText(
            Path.Combine(ArbiterDirectory, DecisionLog.FileName),
            "null\ninvalid-json{\n[]\n" + ArbiterJson.Serialize(Decision(At(0), RuleEffects.Escalate, ["KW-ARB-TEST-001"])) + "\n");

        DecisionLog log = RealArbiterState.Decisions(ArbiterDirectory);

        Assert.Single(log.ReadAll());
        Assert.Equal(2, log.Repeat("KW-ARB-TEST-001", "docs/plans/plan.md", "plan-digest-1", "T3"));
    }

    [Fact]
    public void Reads_IgnoreNullLedgerLines_InsteadOfThrowing()
    {
        Directory.CreateDirectory(ArbiterDirectory);
        File.WriteAllText(
            Path.Combine(ArbiterDirectory, InFlightLedger.FileName),
            "null\ninvalid-json{\n[]\n" + ArbiterJson.Serialize(NewEvent(At(0), ArbiterLedgerPhases.Pre)) + "\n");

        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);

        Assert.Single(ledger.ReadAll());
        Assert.Empty(ledger.InFlightPaths());
        Assert.Empty(ledger.CompletedTasks());
    }

    [Fact]
    public async Task DecisionLog_Repeat_CountsPriorEscalationsMatchingRuleAndPlanKey()
    {
        DecisionLog decisions = RealArbiterState.Decisions(ArbiterDirectory);
        const string rule = "KW-ARB-SCOPE-002";

        Assert.Equal(1, decisions.Repeat(rule, "docs/plans/plan.md", "plan-digest-1", "T3"));

        await decisions.AppendAsync(Decision(
            At(0), RuleEffects.Escalate, [rule]));
        Assert.Equal(2, decisions.Repeat(rule, "docs/plans/plan.md", "plan-digest-1", "T3"));

        await decisions.AppendAsync(Decision(
            At(1), RuleEffects.Escalate, [rule, "KW-ARB-SCOPE-001"]));
        Assert.Equal(3, decisions.Repeat(rule, "docs/plans/plan.md", "plan-digest-1", "T3"));
        Assert.Equal(2, decisions.Repeat("KW-ARB-SCOPE-001", "docs/plans/plan.md", "plan-digest-1", "T3"));

        // A Draft amendment changes the digest and resets the count (R8).
        await decisions.AppendAsync(Decision(
            At(2), RuleEffects.Escalate, [rule], planDigest: "plan-digest-2"));
        Assert.Equal(2, decisions.Repeat(rule, "docs/plans/plan.md", "plan-digest-2", "T3"));
        Assert.Equal(3, decisions.Repeat(rule, "docs/plans/plan.md", "plan-digest-1", "T3"));

        // Only escalations count, and the key is the full (plan, digest, task).
        await decisions.AppendAsync(Decision(
            At(3), RuleEffects.Allow, [rule]));
        await decisions.AppendAsync(Decision(
            At(4), RuleEffects.Escalate, [rule], task: "T4"));
        Assert.Equal(3, decisions.Repeat(rule, "docs/plans/plan.md", "plan-digest-1", "T3"));
        Assert.Equal(2, decisions.Repeat(rule, "docs/plans/plan.md", "plan-digest-1", "T4"));
    }

    // ---- No secrets (acceptance 7) ----

    [Fact]
    public async Task NoSecrets_SentinelSecretNeverAppearsInEitherFile()
    {
        const string secret = "KW-TEST-SENTINEL-SECRET-do-not-log-9f2c";
        string promptBody = $"PLAN_FILE header\nTASK body mentioning {secret}\ncode: var x = \"{secret}\";";
        string digest = Sha256Hex(promptBody);

        InFlightLedger ledger = RealArbiterState.Ledger(ArbiterDirectory);
        DecisionLog decisions = RealArbiterState.Decisions(ArbiterDirectory);
        ArbiterLedgerEvent pre = NewEvent(At(0), ArbiterLedgerPhases.Pre, trigger: "delegate", target: "dev-medium", pairDigest: digest);
        await ledger.AppendAsync(pre);

        ArbiterDecisionRecord decision = Decision(
            At(1), RuleEffects.Escalate, ["KW-ARB-SCOPE-002"], ledgerId: pre.Id) with
        {
            PlanDigest = digest,
        };
        await decisions.AppendAsync(decision);

        string ledgerText = await File.ReadAllTextAsync(ledger.FilePath);
        string decisionsText = await File.ReadAllTextAsync(decisions.FilePath);
        Assert.DoesNotContain(secret, ledgerText, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, decisionsText, StringComparison.Ordinal);
        Assert.DoesNotContain("var x =", ledgerText, StringComparison.Ordinal);
        Assert.Contains(digest, ledgerText, StringComparison.Ordinal);
        Assert.Contains(digest, decisionsText, StringComparison.Ordinal);
    }
}
