using System.Globalization;
using System.Text.Json;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Contracts.Services;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;
using KyberDash.Data.Tests.Collector;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace KyberDash.Application.Tests.Ingest;

/// <summary>
/// Verifies <see cref="CanonRefreshEngine.FullReingest"/> runs exclusively over
/// <see cref="IRelationalStoreWriter"/>, <see cref="IRelationalStoreReader"/>, and
/// <see cref="IOperationalStore"/>, and reports per-harness session and record counts.
/// </summary>
public class FullReingestTests
{
    private static readonly string HomeRoot = Path.Combine(Path.GetPathRoot(Environment.CurrentDirectory) ?? "/", "full-reingest-home");
    private static readonly string StateRoot = Path.Combine(HomeRoot, ".kyberdash");
    private static readonly DateTimeOffset BaselineUtc = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Verifies a full re-ingest over the refresh history window commits every discovered unit
    /// and returns per-harness session and record counts.
    /// </summary>
    [Fact]
    public void FullReingest_CommitsAllUnitsAndReportsPerHarnessSessionAndRecordCounts()
    {
        InMemoryRelationalStore store = new();
        SpyRelationalStoreWriter spyWriter = new(store);
        InMemoryHarnessFileSystem fs = new();
        string commandcodePath = Combine(HomeRoot, ".commandcode/projects/repo/u1.jsonl");
        string piPath = Combine(HomeRoot, ".pi/agent/sessions/p1.jsonl");
        fs.AddFile(
            commandcodePath,
            "{\"id\":\"cc-rec-1\",\"session\":\"cc-sess-a\"}\n{\"id\":\"cc-rec-2\",\"session\":\"cc-sess-a\"}\n",
            BaselineUtc.AddMinutes(-10));
        fs.AddFile(
            piPath,
            "{\"id\":\"pi-rec-1\",\"session\":\"pi-sess-a\"}\n",
            BaselineUtc.AddMinutes(-5));

        CanonRefreshEngine engine = MakeEngine(store, spyWriter, fs, [new StubHarnessMapper("commandcode"), new StubHarnessMapper("pi")]);

        FullReingestReport report = engine.FullReingest(historyWeeks: 2);

        Assert.Equal(0, report.ExitCode);
        Assert.Equal(2, report.HistoryWeeks);
        Assert.Equal(2, report.Rows.Count);
        Assert.All(report.Rows, static row => Assert.Equal("committed", row.Status));

        HarnessReingestCounts commandcode = Assert.Single(report.Harnesses, static h => h.HarnessId == "commandcode");
        Assert.Equal(1, commandcode.Sessions);
        Assert.Equal(2, commandcode.Records);

        HarnessReingestCounts pi = Assert.Single(report.Harnesses, static h => h.HarnessId == "pi");
        Assert.Equal(1, pi.Sessions);
        Assert.Equal(1, pi.Records);

        Assert.Equal(2, store.CountRecords("commandcode"));
        Assert.Equal(1, store.CountRecords("pi"));
        Assert.Single(store.Sessions("commandcode"));
        Assert.Single(store.Sessions("pi"));

        Assert.Equal("ok", store.GetSourceCheckpoint("commandcode", commandcodePath)?.LastStatus);
        Assert.Equal("ok", store.GetSourceCheckpoint("pi", piPath)?.LastStatus);
        Assert.Single(store.ListRefreshRuns());

        Assert.Null(store.GetContentRetentionDays());
        Assert.Null(store.GetContentPurgeMarkUtc());
    }

    /// <summary>
    /// Verifies repeating a full re-ingest replaces prior source rows instead of duplicating them,
    /// keeping per-harness counts stable.
    /// </summary>
    [Fact]
    public void FullReingest_ReplacesPriorSourceRowsWithoutDuplicatingCounts()
    {
        InMemoryRelationalStore store = new();
        SpyRelationalStoreWriter spyWriter = new(store);
        InMemoryHarnessFileSystem fs = new();
        string commandcodePath = Combine(HomeRoot, ".commandcode/projects/repo/u1.jsonl");
        fs.AddFile(commandcodePath, "{\"id\":\"cc-rec-1\",\"session\":\"cc-sess-a\"}\n", BaselineUtc.AddMinutes(-10));

        CanonRefreshEngine engine = MakeEngine(store, spyWriter, fs, [new StubHarnessMapper("commandcode")]);

        FullReingestReport first = engine.FullReingest(historyWeeks: 2);
        FullReingestReport second = engine.FullReingest(historyWeeks: 2);

        Assert.Equal(0, first.ExitCode);
        Assert.Equal(0, second.ExitCode);
        Assert.Single(spyWriter.ReplaceSourceCalls);
        Assert.Equal(2, spyWriter.WriteBatchCalls.Count);
        Assert.Equal(1, store.CountRecords("commandcode"));

        HarnessReingestCounts counts = Assert.Single(second.Harnesses, static h => h.HarnessId == "commandcode");
        Assert.Equal(1, counts.Sessions);
        Assert.Equal(1, counts.Records);
    }

    /// <summary>
    /// Verifies an unreadable unit fails its row with <c>SOURCE_UNREADABLE</c> while remaining
    /// units still commit and per-harness counts cover only committed harnesses.
    /// </summary>
    [Fact]
    public void FullReingest_UnreadableUnitFailsWithoutHaltingCommittedHarnessCounts()
    {
        InMemoryRelationalStore store = new();
        SpyRelationalStoreWriter spyWriter = new(store);
        InMemoryHarnessFileSystem fs = new();
        string goodPath = Combine(HomeRoot, ".commandcode/projects/repo/good.jsonl");
        string unreadablePath = Combine(HomeRoot, ".pi/agent/sessions/bad.jsonl");
        fs.AddFile(goodPath, "{\"id\":\"cc-rec-1\",\"session\":\"cc-sess-a\"}\n", BaselineUtc.AddMinutes(-10));
        fs.AddFile(unreadablePath, "{\"id\":\"pi-rec-1\",\"session\":\"pi-sess-a\"}\n", BaselineUtc.AddMinutes(-5));
        fs.ThrowOnRead(unreadablePath, new IOException("permission denied on file"));

        CanonRefreshEngine engine = MakeEngine(store, spyWriter, fs, [new StubHarnessMapper("commandcode"), new StubHarnessMapper("pi")]);

        FullReingestReport report = engine.FullReingest(historyWeeks: 2);

        Assert.Equal(1, report.ExitCode);
        Assert.Contains(report.Rows, r => r.SourceKey == goodPath && r.Status == "committed" && r.RecordsWritten == 1);
        Assert.Contains(report.Rows, r => r.SourceKey == unreadablePath && r.Status == "failed");

        Assert.Equal(1, store.CountRecords("commandcode"));
        Assert.Equal(0, store.CountRecords("pi"));
        Assert.Equal("SOURCE_UNREADABLE", store.GetSourceCheckpoint("pi", unreadablePath)?.LastErrorCode);
        Assert.Equal("failed", store.GetSourceCheckpoint("pi", unreadablePath)?.LastStatus);
        Assert.Equal("ok", store.GetSourceCheckpoint("commandcode", goodPath)?.LastStatus);

        HarnessReingestCounts commandcode = Assert.Single(report.Harnesses, static h => h.HarnessId == "commandcode");
        Assert.Equal(1, commandcode.Sessions);
        Assert.Equal(1, commandcode.Records);
        Assert.DoesNotContain(report.Harnesses, static h => h.HarnessId == "pi");
    }

    /// <summary>
    /// Verifies <see cref="ServiceCollectionExtensions.AddDashApplication"/> wires
    /// <see cref="CanonRefreshEngine"/> through the relational store contracts.
    /// </summary>
    [Fact]
    public void ServiceCollectionExtensions_WiresCanonRefreshEngineThroughRelationalContracts()
    {
        InMemoryRelationalStore store = new();
        InMemoryHarnessFileSystem fs = new();
        ServiceCollection services = new();
        services.AddSingleton<IRelationalStoreWriter>(store);
        services.AddSingleton<IRelationalStoreReader>(store);
        services.AddSingleton<IOperationalStore>(store);
        services.AddSingleton<ITextRetentionStore>(store);
        services.AddSingleton<IProjectionStore>(store);
        services.AddSingleton<IPricingRepository>(new FakePricingRepository());
        services.AddSingleton<IHarnessFileSystem>(fs);
        services.AddSingleton<IHarnessMapper>(new StubHarnessMapper("commandcode"));

        _ = services.AddDashApplication(new DashOptions { StateDirectory = StateRoot });

        using ServiceProvider provider = services.BuildServiceProvider();
        CanonRefreshEngine engine = provider.GetRequiredService<CanonRefreshEngine>();

        FullReingestReport report = engine.FullReingest(historyWeeks: 2);

        Assert.Equal(0, report.ExitCode);
        Assert.Empty(report.Harnesses);
    }

    /// <summary>
    /// A projection pass already running when a re-ingest finishes began before the re-ingest wrote, so the
    /// re-ingest totals what it wrote itself.
    /// </summary>
    [Fact]
    public void FullReingest_WhileAProjectionPassRuns_StillTotalsWhatItWrote()
    {
        InMemoryRelationalStore store = new();
        InMemoryHarnessFileSystem fs = new();
        fs.AddFile(
            Combine(HomeRoot, ".commandcode/projects/repo/u1.jsonl"),
            "{\"id\":\"cc-rec-1\",\"session\":\"cc-sess-a\"}\n",
            BaselineUtc.AddMinutes(-10));
        FakePricingRepository pricing = new();
        DuringPassReader reader = new(store);
        CanonSessionProjectorEngine projector = new(reader, store, store, pricing, new FakeTextTokenizer(), store);
        CanonRefreshEngine engine = MakeEngine(
            store, store, fs, [new StubHarnessMapper("commandcode")], projector, new CanonRollupsEngine(store, store, store, pricing));
        IReadOnlyList<StoredHarnessRollup> rollups = [];
        reader.DuringPass = () =>
        {
            _ = engine.FullReingest(historyWeeks: 2);
            rollups = ((IProjectionStore)store).ListHarnessRollups();
        };

        _ = projector.ProjectIncremental();

        Assert.Equal(["commandcode"], rollups.Select(static rollup => rollup.HarnessId));
    }

    /// <summary>The stored summary of an import says that sessions were skipped, though every source was read.</summary>
    [Fact]
    public void FullReingest_SaysHowManySessionsItCouldNotUpdate()
    {
        InMemoryRelationalStore store = new();
        InMemoryHarnessFileSystem fs = new();
        fs.AddFile(
            Combine(HomeRoot, ".commandcode/projects/repo/u1.jsonl"),
            "{\"id\":\"cc-rec-1\",\"session\":\"cc-sess-a\"}\n",
            BaselineUtc.AddMinutes(-10));
        CanonSessionProjectorEngine projector = new(
            new UnreadableSessionReader(store), store, store, new FakePricingRepository(), new FakeTextTokenizer(), store);

        FullReingestReport report = MakeEngine(store, store, fs, [new StubHarnessMapper("commandcode")], projector).FullReingest(historyWeeks: 2);

        Assert.Equal(0, report.ExitCode);
        Assert.EndsWith("; 1 session(s) could not be updated, see Problems", Assert.Single(store.ListRefreshRuns()).Summary, StringComparison.Ordinal);
    }

    private sealed class UnreadableSessionReader(IRelationalStoreReader inner) : DelegatingRelationalStoreReader(inner)
    {
        public override IReadOnlyList<CollectedRecord> SessionRecordsForRebuild(string sessionKey) => throw new KeyNotFoundException(sessionKey);
    }

    private sealed class DuringPassReader(IRelationalStoreReader inner) : DelegatingRelationalStoreReader(inner)
    {
        public Action? DuringPass { get; set; }

        public override IReadOnlyList<StoredSessionAttribution> SessionAttributions()
        {
            Action? during = DuringPass;
            DuringPass = null;
            during?.Invoke();
            return base.SessionAttributions();
        }
    }

    private static CanonRefreshEngine MakeEngine(
        InMemoryRelationalStore store,
        IRelationalStoreWriter writer,
        InMemoryHarnessFileSystem fs,
        IReadOnlyList<IHarnessMapper> mappers,
        CanonSessionProjectorEngine? projector = null,
        CanonRollupsEngine? rollups = null) =>
        new(
            writer,
            store,
            store,
            new HarnessSourceRegistry(new InMemoryHarnessSqliteSource()),
            fs,
            HomeRoot,
            new ManualTimeProvider(BaselineUtc),
            mappers: mappers,
            projector: projector,
            rollups: rollups,
            options: new DashOptions { StateDirectory = StateRoot });

    private static string Combine(string root, string relative) =>
        Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

    private sealed class SpyRelationalStoreWriter(IRelationalStoreWriter inner) : IRelationalStoreWriter
    {
        public List<CollectedBatch> WriteBatchCalls { get; } = [];

        public List<string> DeleteSourceCalls { get; } = [];

        public List<CollectedBatch> ReplaceSourceCalls { get; } = [];

        public void WriteBatch(CollectedBatch batch)
        {
            WriteBatchCalls.Add(batch);
            inner.WriteBatch(batch);
        }

        public void ReplaceSource(CollectedBatch batch)
        {
            WriteBatchCalls.Add(batch);
            ReplaceSourceCalls.Add(batch);
            inner.ReplaceSource(batch);
        }

        public void DeleteSource(string sourceId)
        {
            DeleteSourceCalls.Add(sourceId);
            inner.DeleteSource(sourceId);
        }

        public void AssignSessionsToRemainingHarness(string harnessId) => inner.AssignSessionsToRemainingHarness(harnessId);

        public void ClearEstimatedRecordTokens(string harnessId, string sourceLocator, EstimatedRecordTokens estimated) =>
            inner.ClearEstimatedRecordTokens(harnessId, sourceLocator, estimated);

        public void WriteProblem(CollectedProblem problem) => inner.WriteProblem(problem);

        public void DeleteProblem(string problemKey) => inner.DeleteProblem(problemKey);

        public void DeleteProblemsNotReported(string harnessId, IReadOnlyCollection<string> locations, IReadOnlyCollection<string> reportedProblemKeys) =>
            inner.DeleteProblemsNotReported(harnessId, locations, reportedProblemKeys);

        public void DeleteSettledSessionProblems(string code, IReadOnlyCollection<string> settledSessionKeys) =>
            inner.DeleteSettledSessionProblems(code, settledSessionKeys);
    }

    private sealed class StubHarnessMapper(string harnessId) : IHarnessMapper
    {
        public string HarnessId { get; } = harnessId;

        public CollectedBatch Map(NativeSourceUnit unit, DateTimeOffset importedAtUtc)
        {
            ArgumentNullException.ThrowIfNull(unit);

            string rawText = unit.RawText ?? string.Empty;
            List<CollectedRecord> records = [];
            foreach (string line in rawText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                using JsonDocument document = JsonDocument.Parse(line);
                JsonElement root = document.RootElement;
                string id = root.TryGetProperty("id", out JsonElement idEl) && idEl.ValueKind == JsonValueKind.String
                    ? idEl.GetString() ?? throw new InvalidDataException("Record id must be a string.")
                    : throw new InvalidDataException("Record is missing string id.");
                string session = root.TryGetProperty("session", out JsonElement sessionEl) && sessionEl.ValueKind == JsonValueKind.String
                    ? sessionEl.GetString() ?? "sess-default"
                    : "sess-default";

                records.Add(new CollectedRecord(
                    RecordId: id,
                    HarnessId: HarnessId,
                    Op: RecordOp.LlmInvoke,
                    Kind: RecordKind.Client,
                    Name: string.Create(CultureInfo.InvariantCulture, $"{HarnessId}.turn"),
                    StartedAt: importedAtUtc,
                    Status: RecordStatus.Ok,
                    SessionKey: session,
                    ParentRecordId: null,
                    TraceId: null,
                    Model: "test-model",
                    EndedAt: null,
                    ReportedDurationMs: null,
                    Tokens: [new CollectedTokenCount(TokenClass.Input, 10), new CollectedTokenCount(TokenClass.Output, 5)],
                    ReportedCost: null,
                    Parts: [],
                    Tool: null,
                    Agent: null,
                    SkillsInvoked: [],
                    AgentInstanceId: null,
                    ToolDefinitions: [],
                    Signals: new CollectedRecordSignals(null, null, null, null)));
            }

            List<CollectedSession> sessions = [.. records
                .Select(static r => r.SessionKey)
                .Where(static key => !string.IsNullOrWhiteSpace(key))
                .Distinct(StringComparer.Ordinal)
                .Select(key => new CollectedSession(key!, HarnessId, key!, null, null, []))];

            return new CollectedBatch(
                Source: new CollectedSource(HarnessId, SourceKind.File, unit.Unit.SourceKey),
                Sessions: sessions,
                Records: records,
                Problems: []);
        }
    }
}
