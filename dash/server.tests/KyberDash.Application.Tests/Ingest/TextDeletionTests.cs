using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;
using KyberDash.Data.Tests.Collector;
using KyberDash.Domain;
using Moq;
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

    /// <summary>What a session shows cannot be worked out once its text is gone, so a broken one keeps it. The others do not wait.</summary>
    [Fact]
    public void ASessionThatCannotBeProjected_KeepsItsTextWhileOthersLoseTheirs()
    {
        WriteWithoutProjecting("broken", Now.AddDays(-30));
        WriteWithoutProjecting("fine", Now.AddDays(-30));
        TurnOn(14);
        Project(new BrokenReader(store, "broken"));

        Assert.Equal(new PurgeExpiredContentResult(1, null), Service(store).PurgeExpiredContent());
        Assert.Equal(["broken"], store.SessionsWithTextIdleSince(Now));

        Project();
        Assert.Equal(1, Service(store).PurgeExpiredContent().Purged);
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
    public void TurnedOffDuringTheLastDelete_RecordsNoCutoff()
    {
        Write("old", Now.AddDays(-30));
        TurnOn(14);
        ChangingStore changing = new(store, () => store.SaveSettings(store.ReadSettings() with { TextDeletionEnabled = false }));

        Assert.Equal(new PurgeExpiredContentResult(1, null), Service(changing).PurgeExpiredContent());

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

        Assert.Equal(1, result.Purged);
        Assert.NotNull(result.CutoffUtc);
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

    /// <summary>A pass that breaks off can leave a range that starts after its records, so it does not name them.</summary>
    [Fact]
    public void AfterAPassThatBrokeOff_ASessionItDidNotProjectKeepsItsText()
    {
        Write("projected", Now.AddDays(-30));
        WriteWithoutProjecting("missed", Now.AddDays(-30));
        store.ClearProjectionDirtyState();
        WriteWithoutProjecting("later", Now.AddHours(-1));
        TurnOn(14);

        Assert.Equal(new PurgeExpiredContentResult(0, null), Service(store).PurgeExpiredContent());

        Assert.Equal(3, store.CountRows("content_part_text"));
    }

    [Fact]
    public void AStoreNeverProjected_KeepsItsText()
    {
        WriteWithoutProjecting("old", Now.AddDays(-30));
        store.ClearProjectionDirtyState();
        TurnOn(14);

        Assert.Equal(new PurgeExpiredContentResult(0, null), Service(store).PurgeExpiredContent());

        Assert.Equal(1, store.CountRows("content_part_text"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-14)]
    [InlineData(3651)]
    public void AStoredNumberOfDaysOutOfRange_DeletesNothing(int days)
    {
        Write("old", Now.AddYears(-20));
        Mock<IOperationalStore> damaged = new(MockBehavior.Strict);
        damaged.Setup(static settings => settings.ReadSettings()).Returns(store.ReadSettings() with { TextDeletionEnabled = true, TextRetentionDays = days });

        Assert.Equal(new PurgeExpiredContentResult(0, null), Service(store, damaged.Object).PurgeExpiredContent());

        Assert.Equal(1, store.CountRows("content_part_text"));
    }

    [Fact]
    public void ManyRecordsOutsideAnySession_LoseTheirTextInGroups()
    {
        WriteLoose(501);
        TurnOn(14);
        int writes = 0;

        PurgeExpiredContentResult result = Service(new ChangingStore(store, static () => { }) { BeforeLoose = () => writes++ }).PurgeExpiredContent();

        Assert.Equal(501, result.Purged);
        Assert.NotNull(result.CutoffUtc);
        Assert.Equal(2, writes);
        Assert.Equal(0, store.CountRows("content_part_text"));
    }

    [Fact]
    public void TurningDeletionOffBetweenGroups_StopsThePass()
    {
        WriteLoose(501);
        TurnOn(14);
        ChangingStore changing = new(store, static () => { })
        {
            BeforeLoose = () => store.SaveSettings(store.ReadSettings() with { TextDeletionEnabled = false }),
        };

        Assert.Equal(new PurgeExpiredContentResult(500, null), Service(changing).PurgeExpiredContent());

        Assert.Equal(1, store.CountRows("content_part_text"));
        Assert.Null(store.GetContentPurgeMarkUtc());
    }

    [Fact]
    public void ARecordStoredWhileTextOutsideSessionsIsDeleted_LeavesThePassUnfinished()
    {
        WriteLoose(1);
        TurnOn(14);
        ChangingStore changing = new(store, static () => { }) { BeforeLoose = () => WriteWithoutProjecting("new", Now) };

        Assert.Equal(new PurgeExpiredContentResult(0, null), Service(changing).PurgeExpiredContent());

        Assert.Equal(2, store.CountRows("content_part_text"));
        Assert.Null(store.GetContentPurgeMarkUtc());
    }

    /// <summary>The other record of the group still loses its text, so a count of deleted texts does not show it.</summary>
    [Fact]
    public void ARecordThatJoinsASessionAfterItWasListed_LeavesThePassUnfinished()
    {
        WriteLoose(2);
        TurnOn(14);
        ChangingStore changing = new(store, static () => { })
        {
            AfterLooseListed = () => WriteSession(store, "joined", [Prompted("loose-0", "joined", Now.AddDays(-30))]),
        };

        Assert.Equal(new PurgeExpiredContentResult(1, null), Service(changing).PurgeExpiredContent());

        Assert.Equal(["joined"], store.SessionsWithTextIdleSince(Now));
        Assert.Null(store.GetContentPurgeMarkUtc());
    }

    /// <summary>The pass lists the records outside sessions once to delete them and once to see what is left.</summary>
    [Fact]
    public void OldTextStoredBetweenTheLastChecks_LeavesThePassUnfinished()
    {
        TurnOn(14);
        int listings = 0;
        ChangingStore changing = new(store, static () => { })
        {
            AfterLooseListed = () =>
            {
                if (++listings == 2)
                {
                    WriteSession(store, "any", [Prompted("late", null, Now.AddDays(-30))]);
                }
            },
        };

        Assert.Null(Service(changing).PurgeExpiredContent().CutoffUtc);

        Assert.Equal(["late"], store.RecordsWithTextOutsideSessions(Now));
        Assert.Null(store.GetContentPurgeMarkUtc());
    }

    /// <summary>The setting changes after the last look at it, just before the cutoff is recorded.</summary>
    [Theory]
    [InlineData(false, 14)]
    [InlineData(true, 90)]
    public void ASettingChangedJustBeforeTheCutoffIsRecorded_RecordsNoCutoff(bool enabled, int days)
    {
        Write("old", Now.AddDays(-30));
        TurnOn(14);
        ChangingStore changing = new(store, static () => { })
        {
            BeforeRecording = () => store.SaveSettings(store.ReadSettings() with { TextDeletionEnabled = enabled, TextRetentionDays = days }),
        };

        Assert.Equal(new PurgeExpiredContentResult(1, null), Service(changing).PurgeExpiredContent());

        Assert.Null(store.GetContentPurgeMarkUtc());
        Assert.Null(store.GetContentRetentionDays());
    }

    [Fact]
    public void OldTextStoredJustBeforeTheCutoffIsRecorded_RecordsNoCutoff()
    {
        TurnOn(14);
        ChangingStore changing = new(store, static () => { })
        {
            BeforeRecording = () => WriteSession(store, "any", [Prompted("late", null, Now.AddDays(-30))]),
        };

        Assert.Equal(new PurgeExpiredContentResult(0, null), Service(changing).PurgeExpiredContent());

        Assert.Equal(["late"], store.RecordsWithTextOutsideSessions(Now));
        Assert.Null(store.GetContentPurgeMarkUtc());
    }

    /// <summary>A write of new text says nothing about old text, so the pass checks again, but not without end.</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void OtherWritesBetweenTheLastChecks_AreWaitedForAFewTimes(int writes, bool finished)
    {
        TurnOn(14);
        int listings = 0;
        ChangingStore changing = new(store, static () => { })
        {
            AfterLooseListed = () =>
            {
                if (++listings > 1 && listings <= writes + 1)
                {
                    WriteWithoutProjecting($"new-{listings}", Now);
                }
            },
        };

        Assert.Equal(finished, Service(changing).PurgeExpiredContent().CutoffUtc is not null);

        Assert.Equal(finished, store.GetContentPurgeMarkUtc() is not null);
        Assert.Equal(4, listings);
    }

    private void WriteLoose(int count)
    {
        WriteSession(store, "any", [.. Enumerable.Range(0, count).Select(static index => Prompted($"loose-{index}", null, Now.AddDays(-30)))]);
        Project();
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

    private void Project(IRelationalStoreReader? reader = null) =>
        _ = new CanonSessionProjectorEngine(reader ?? store, store, store, new FakePricingRepository(), new FakeTextTokenizer(), store).ProjectIncremental();

    private void TurnOn(int days) =>
        store.SaveSettings(store.ReadSettings() with { TextDeletionEnabled = true, TextRetentionDays = days });

    private TranscriptIngestionService Service(ITextRetentionStore retention, IOperationalStore? operational = null) => new(
        store,
        operational ?? store,
        retention,
        new HarnessSourceRegistry(new InMemoryHarnessSqliteSource()),
        new FakeHarnessFileSystem(),
        directory.Path,
        new ManualTimeProvider(Now));

    private static CollectedRecord Prompted(string spanId, string? sessionKey, DateTimeOffset startedAt) =>
        Record(spanId, sessionKey) with { StartedAt = startedAt, Parts = [TextPart(0, ContentBucket.UserPrompt, "Fix the build.")] };

    private sealed class BrokenReader(IRelationalStoreReader inner, string brokenKey) : DelegatingRelationalStoreReader(inner)
    {
        public override IReadOnlyList<CollectedRecord> SessionRecordsForRebuild(string sessionKey) =>
            sessionKey == brokenKey ? throw new KeyNotFoundException("broken") : base.SessionRecordsForRebuild(sessionKey);
    }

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

        /// <summary>Runs after each listing of the records outside any session.</summary>
        public Action? AfterLooseListed { get; init; }

        public IReadOnlyList<string> RecordsWithTextOutsideSessions(DateTimeOffset startedBefore)
        {
            IReadOnlyList<string> listed = inner.RecordsWithTextOutsideSessions(startedBefore);
            AfterLooseListed?.Invoke();
            return listed;
        }

        /// <summary>Runs before each group of records outside any session.</summary>
        public Action? BeforeLoose { get; init; }

        public int DeleteTextOutsideSessions(IReadOnlyList<string> recordIds, DateTimeOffset startedBefore, long writeMarker)
        {
            BeforeLoose?.Invoke();
            return inner.DeleteTextOutsideSessions(recordIds, startedBefore, writeMarker);
        }

        /// <summary>Runs before the cutoff is recorded.</summary>
        public Action? BeforeRecording { get; init; }

        public bool RecordTextDeleted(int days, string cutoffUtc, long writeMarker)
        {
            BeforeRecording?.Invoke();
            return inner.RecordTextDeleted(days, cutoffUtc, writeMarker);
        }
    }
}
