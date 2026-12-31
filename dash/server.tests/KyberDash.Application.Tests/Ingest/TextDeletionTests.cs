using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;
using KyberDash.Data.Tests.Collector;
using KyberDash.Domain;
using Xunit;
using static KyberDash.Application.Tests.Fakes.StoreSeed;

namespace KyberDash.Application.Tests.Ingest;

/// <summary>Old captured text is deleted only while the operator has that turned on, after the days they chose.</summary>
public sealed class TextDeletionTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory directory = new();
    private readonly InMemoryRelationalStore store = new();

    /// <inheritdoc />
    public void Dispose() => directory.Dispose();

    [Fact]
    public void ANewStore_DeletesNothing()
    {
        Write("ancient", Now.AddYears(-2));

        PurgeExpiredContentResult result = Service(store).PurgeExpiredContent();

        Assert.Equal(new PurgeExpiredContentResult(0, null), result);
        Assert.Equal(1, store.CountRows("content_part_text"));
        Assert.Null(store.GetContentPurgeMarkUtc());
    }

    [Theory]
    [InlineData(1, new[] { "today" })]
    [InlineData(14, new[] { "last-week", "today" })]
    [InlineData(400, new[] { "last-week", "last-year", "today" })]
    public void OnceTurnedOn_SessionsIdleForTheChosenDaysLoseTheirText(int days, string[] kept)
    {
        ArgumentNullException.ThrowIfNull(kept);
        Write("last-year", Now.AddDays(-365));
        Write("last-week", Now.AddDays(-7));
        Write("today", Now.AddHours(-1));
        TurnOn(days);

        PurgeExpiredContentResult result = Service(store).PurgeExpiredContent();

        Assert.Equal(3 - kept.Length, result.Purged);
        Assert.Equal(kept, store.SessionsWithTextIdleSince(Now));
        Assert.Equal(3, store.CountRecords());
        Assert.Equal(days, store.GetContentRetentionDays());
        Assert.Equal(result.CutoffUtc, store.GetContentPurgeMarkUtc());
    }

    [Fact]
    public void ASessionStillInUse_KeepsItsOldTextToo()
    {
        Write("long-running", Now.AddDays(-365), Now.AddDays(-1));
        TurnOn(14);

        Assert.Equal(0, Service(store).PurgeExpiredContent().Purged);

        Assert.Equal(2, store.CountRows("content_part_text"));
    }

    [Fact]
    public void ASessionWithRecordsNotYetProjected_KeepsItsTextUntilTheyAre()
    {
        Write("projected", Now.AddDays(-30));
        WriteWithoutProjecting("late", Now.AddDays(-30));
        TurnOn(14);

        Assert.Equal(new PurgeExpiredContentResult(1, null), Service(store).PurgeExpiredContent());
        Assert.Equal(["late"], store.SessionsWithTextIdleSince(Now));
        Assert.Null(store.GetContentPurgeMarkUtc());

        Project();
        Assert.Equal(1, Service(store).PurgeExpiredContent().Purged);
        Assert.NotNull(store.GetContentPurgeMarkUtc());
    }

    [Fact]
    public void TurnedOffDuringAPass_TheRestOfTheTextStays()
    {
        WriteTwoOldSessions();
        TurnOn(14);
        ChangingStore changing = new(store, () => store.SaveSettings(store.ReadSettings() with { TextDeletionEnabled = false }));

        PurgeExpiredContentResult result = Service(changing).PurgeExpiredContent();

        Assert.Equal(new PurgeExpiredContentResult(1, null), result);
        Assert.Equal(1, store.CountRows("content_part_text"));
        Assert.Null(store.GetContentPurgeMarkUtc());
    }

    [Fact]
    public void MoreDaysChosenDuringAPass_TheRestOfTheTextStays()
    {
        WriteTwoOldSessions();
        TurnOn(14);
        ChangingStore changing = new(store, () => store.SaveSettings(store.ReadSettings() with { TextRetentionDays = 90 }));

        Assert.Null(Service(changing).PurgeExpiredContent().CutoffUtc);

        Assert.Equal(1, store.CountRows("content_part_text"));
    }

    [Fact]
    public void ASessionResumedDuringAPass_KeepsAllItsText()
    {
        WriteTwoOldSessions();
        TurnOn(14);
        ChangingStore changing = new(store, () => Write("old-2", Now.AddMinutes(-1)));

        PurgeExpiredContentResult result = Service(changing).PurgeExpiredContent();

        Assert.Equal(new PurgeExpiredContentResult(1, null), result);
        Assert.Equal(1, store.CountRows("content_part_text"));
        Assert.Equal([new StoredSessionAttribution("old-2", "claude-code", 1)], store.AttributionsOfSession("old-2"));
    }

    [Fact]
    public void ARecordStoredBetweenTheCheckAndTheDelete_KeepsTheText()
    {
        Write("old", Now.AddDays(-30));
        TurnOn(14);
        ChangingStore changing = new(store, static () => { })
        {
            Before = () => WriteSession(store, "old", [Prompted("old-late", "old", Now.AddDays(-20))]),
        };

        Assert.Equal(new PurgeExpiredContentResult(0, null), Service(changing).PurgeExpiredContent());

        Assert.Equal(2, store.CountRows("content_part_text"));
    }

    private void WriteTwoOldSessions()
    {
        Write("old-1", Now.AddDays(-30));
        Write("old-2", Now.AddDays(-30));
    }

    /// <summary>Stores a session with one prompt at each time, and projects it as a refresh does.</summary>
    private void Write(string sessionKey, params DateTimeOffset[] promptTimes)
    {
        WriteWithoutProjecting(sessionKey, promptTimes);
        Project();
    }

    private void WriteWithoutProjecting(string sessionKey, params DateTimeOffset[] promptTimes) =>
        WriteSession(store, sessionKey, [.. promptTimes.Select((time, index) => Prompted($"{sessionKey}-{index}", sessionKey, time))]);

    private void Project() =>
        _ = new CanonSessionProjectorEngine(store, store, store, new FakePricingRepository(), new FakeTextTokenizer()).ProjectIncremental();

    private void TurnOn(int days) =>
        store.SaveSettings(store.ReadSettings() with { TextDeletionEnabled = true, TextRetentionDays = days });

    private TranscriptIngestionService Service(ITextRetentionStore retention) => new(
        store,
        store,
        retention,
        new HarnessSourceRegistry(new InMemoryHarnessSqliteSource()),
        new FakeHarnessFileSystem(),
        directory.Path,
        new ManualTimeProvider(Now));

    private static CollectedRecord Prompted(string spanId, string sessionKey, DateTimeOffset startedAt) =>
        Record(spanId, sessionKey) with { StartedAt = startedAt, Parts = [TextPart(0, ContentBucket.UserPrompt, "Fix the build.")] };

    /// <summary>Changes a setting or the store after each session, as happens while a pass runs.</summary>
    private sealed class ChangingStore(ITextRetentionStore inner, Action change) : ITextRetentionStore
    {
        public IReadOnlyList<string> SessionsWithTextIdleSince(DateTimeOffset idleSince) => inner.SessionsWithTextIdleSince(idleSince);

        /// <summary>Runs before each session's text is deleted.</summary>
        public Action? Before { get; init; }

        public int DeleteSessionText(string sessionKey, DateTimeOffset idleSince, long writeMarker)
        {
            Before?.Invoke();
            int deleted = inner.DeleteSessionText(sessionKey, idleSince, writeMarker);
            change();
            return deleted;
        }

        public int DeleteTextWithoutSession(DateTimeOffset startedBefore) => inner.DeleteTextWithoutSession(startedBefore);
    }
}
