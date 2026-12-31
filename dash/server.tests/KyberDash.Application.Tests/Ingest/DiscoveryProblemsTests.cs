using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Contracts.Services;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;
using KyberDash.Data.Harnesses.Devin;
using KyberDash.Data.Tests.Collector;
using Xunit;

namespace KyberDash.Application.Tests.Ingest;

/// <summary>
/// A session that discovery had to skip leaves a stored problem. Once the database is listed without that problem,
/// both importers delete it, also when the session is too old to import or cannot be read.
/// </summary>
public class DiscoveryProblemsTests
{
    private const string Skipped = "DEVIN_SESSION_UNREADABLE";
    private static readonly string HomeRoot = Path.Combine(Path.GetPathRoot(Environment.CurrentDirectory) ?? "/", "discovery-problems-home");
    private static readonly string DatabasePath = Path.GetFullPath(Path.Combine(HomeRoot, ".local/share/devin/cli/sessions.db"));
    private static readonly DateTimeOffset NowUtc = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASessionOlderThanTheImportWindow_LosesItsOldProblem(bool fullReingest)
    {
        InMemoryRelationalStore store = StoreWith(Problem($"devin-session:{DatabasePath}:s1", DatabasePath));

        Import(store, Sessions(NowUtc.AddDays(-60).ToUnixTimeSeconds()), fullReingest);

        Assert.Empty(store.ListIngestProblems("devin"));
        Assert.Empty(store.ListSourceCheckpoints("devin"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AListedSessionThatCannotBeRead_KeepsOnlyTheNewReason(bool fullReingest)
    {
        InMemoryRelationalStore store = StoreWith(Problem($"devin-session:{DatabasePath}:s1", DatabasePath));

        Import(store, Sessions(NowUtc.AddDays(-1).ToUnixTimeSeconds()), fullReingest);

        Assert.Equal([TranscriptIngestionService.SourceUnreadableCode], Codes(store));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASessionThatIsStillSkipped_KeepsItsProblem(bool fullReingest)
    {
        InMemoryRelationalStore store = StoreWith(Problem($"devin-session:{DatabasePath}:s1", DatabasePath));

        Import(store, Sessions("yesterday-ish"), fullReingest);

        StoredIngestProblem kept = Assert.Single(store.ListIngestProblems("devin"));
        Assert.Contains("yesterday-ish", kept.Problem.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADatabaseThatCannotBeOpened_KeepsWhatWasKnownAboutIt(bool fullReingest)
    {
        InMemoryRelationalStore store = StoreWith(Problem($"devin-session:{DatabasePath}:s1", DatabasePath));
        InMemoryHarnessSqliteSource sqlite = Sessions(NowUtc.ToUnixTimeSeconds());
        sqlite.FailOpen(DatabasePath);

        Import(store, sqlite, fullReingest);

        Assert.Contains(Skipped, Codes(store));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProblemsOfOneImportOrAnotherDatabase_Stay(bool fullReingest)
    {
        InMemoryRelationalStore store = StoreWith(
            Problem("import-of-one-session", $"{DatabasePath}#s1"),
            Problem("other-database", DatabasePath + ".old"),
            Problem("other-harness", DatabasePath, "kilo"));

        Import(store, Sessions(NowUtc.AddDays(-60).ToUnixTimeSeconds()), fullReingest);

        Assert.Equal(
            ["import-of-one-session", "other-database", "other-harness"],
            store.ListIngestProblems().Select(static problem => problem.Problem.ProblemKey).Order(StringComparer.Ordinal));
    }

    /// <summary>One pass can list several databases of one tool, such as Cursor's workspace databases.</summary>
    [Fact]
    public void EveryListedDatabaseOfATool_LosesItsOldProblemsAndKeepsTheReportedOnes()
    {
        InMemoryRelationalStore store = StoreWith(
            Problem("first-old", "/a.db", "cursor"),
            Problem("second-old", "/b.db", "cursor"),
            Problem("second-reported", "/b.db", "cursor"),
            Problem("other-tool-old", "/c.db", "kilo"));

        DiscoveryProblems.Store(
            new SourceDiscoveryResult(
                [],
                [Problem("second-reported", "/b.db", "cursor")],
                [new ListedDatabase("cursor", "/a.db"), new ListedDatabase("cursor", "/b.db"), new ListedDatabase("kilo", "/c.db")]),
            store);

        Assert.Equal("second-reported", Assert.Single(store.ListIngestProblems()).Problem.ProblemKey);
    }

    private static void Import(InMemoryRelationalStore store, InMemoryHarnessSqliteSource sqlite, bool fullReingest)
    {
        InMemoryHarnessFileSystem files = new();
        files.AddFile(DatabasePath, "stands in for the database", NowUtc);
        HarnessSourceRegistry registry = new(sqlite);
        DashOptions options = new() { StateDirectory = Path.Combine(HomeRoot, ".kyberdash") };
        ManualTimeProvider time = new(NowUtc);
        IHarnessMapper[] mappers = [new DevinMapper()];
        if (fullReingest)
        {
            _ = new CanonRefreshEngine(store, store, store, registry, files, HomeRoot, time, mappers: mappers, options: options)
                .FullReingest();
        }
        else
        {
            _ = new TranscriptIngestionService(store, store, store, registry, files, HomeRoot, time, mappers, options)
                .RefreshHarnessSources(CanonRefreshEngine.DefaultHistoryWeeks);
        }
    }

    /// <summary>A database that lists session <c>s1</c> but holds no row for it, so reading the session fails.</summary>
    private static InMemoryHarnessSqliteSource Sessions(object lastActivityAt)
    {
        InMemoryHarnessSqliteSource sqlite = new();
        sqlite.AddDatabase(DatabasePath)
            .AddTable("sessions", "id", "working_directory", "model", "title", "created_at", "last_activity_at", "metadata")
            .AddTable("message_nodes", "row_id", "session_id", "node_id", "parent_node_id", "chat_message", "created_at")
            .AddRow("devin.conversations", new Dictionary<string, object?>
            {
                ["id"] = "s1",
                ["last_activity_at"] = lastActivityAt,
                ["node_count"] = 1L,
            });
        return sqlite;
    }

    private static InMemoryRelationalStore StoreWith(params CollectedProblem[] problems)
    {
        InMemoryRelationalStore store = new();
        foreach (CollectedProblem problem in problems)
        {
            store.WriteProblem(problem);
        }

        return store;
    }

    private static CollectedProblem Problem(string key, string location, string harnessId = "devin") =>
        new(ProblemKey: key, Severity: "warning", Code: Skipped, Message: "Skipped by an earlier pass.", Location: location, HarnessId: harnessId);

    private static IEnumerable<string> Codes(InMemoryRelationalStore store) =>
        store.ListIngestProblems("devin").Select(static problem => problem.Problem.Code);
}
