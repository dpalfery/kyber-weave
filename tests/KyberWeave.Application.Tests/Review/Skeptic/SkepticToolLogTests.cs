using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.FileSystem;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Skeptic;

/// <summary>A lookup counts for the review under way, and for none when there is none.</summary>
public sealed class SkepticToolLogTests : IDisposable
{
    private readonly InMemoryReviewServices _services = new();

    private SkepticToolLog Log => _services.Get<SkepticToolLog>();

    public void Dispose() => _services.Dispose();

    [Fact]
    public void ACallCountsForTheNewestReviewThatHasNoReport()
    {
        string first = Start();
        _services.Time.Advance(TimeSpan.FromMinutes(1));
        string second = Start();

        Assert.True(Log.Record(_services.Root, "code_read_symbol_source", failed: false));
        _services.Files.WriteAllText(Path.Combine(second, SkepticToolLog.ReportFile), "done");
        Assert.True(Log.Record(_services.Root, "code_read_symbol_source", failed: true));

        Assert.Contains("Lookups of the workers: 1× `code_read_symbol_source` (1 without an answer).", Log.Describe(first), StringComparison.Ordinal);
        Assert.Contains("Lookups of the workers: 1× `code_read_symbol_source`. Nobody used `code_find_symbol_definition`", Log.Describe(second), StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutAReviewUnderWayNothingIsWritten()
    {
        Assert.False(Log.Record(_services.Root, "code_read_symbol_source", failed: false));

        string work = Start();
        Assert.StartsWith("No lookup of the workers was counted.", Log.Describe(work), StringComparison.Ordinal);
        _services.Time.Advance(TimeSpan.FromHours(25));
        Assert.False(Log.Record(_services.Root, "code_read_symbol_source", failed: false));
        Assert.StartsWith("No lookup of the workers was counted.", Log.Describe(work), StringComparison.Ordinal);
    }

    /// <summary>The docs server answers even when its count cannot be written.</summary>
    [Fact]
    public void ACountThatCannotBeWrittenStopsNothing()
    {
        _ = Start();
        _services.Files.FailWhen(operation => operation.Path?.EndsWith(".tools.jsonl", StringComparison.Ordinal) == true, new IOException("full"));

        Assert.False(Log.Record(_services.Root, "code_read_symbol_source", failed: false));
    }

    [Fact]
    public void TheReportCountsEveryReviewAndNamesWhatNobodyUses()
    {
        ISkepticToolReportService report = _services.Get<ISkepticToolReportService>();
        Assert.Equal(["No review was counted on this machine yet."], report.Report().Epilogue!);

        for (int review = 0; review < 2; review++)
        {
            string work = Start();
            Log.Add(work, "code_list_callers_of_symbol", failed: false);
            Log.Add(work, "code_list_callers_of_symbol", failed: review == 1);
            _services.Time.Advance(TimeSpan.FromMinutes(1));
        }

        string file = _services.Files.EnumerateFiles(UserStatePaths.SkepticStatesDirectory(_services.Environment.HomeDirectory), "*.tools.jsonl", recursive: false).First();
        _services.Files.WriteAllText(file, _services.Files.ReadAllText(file) + "{ \"half a li\n");

        IReadOnlyList<string> lines = report.Report().Epilogue!;
        Assert.Equal("REVIEWS: 2", lines[0]);
        Assert.Equal("- `code_list_callers_of_symbol`: 4× in 2 of 2, 1 without an answer", lines[2]);
        Assert.Contains("- `code_list_ways_out_of_method`: never used", lines);
        Assert.Contains("- `try a named mistake on the tests`: never used", lines);
    }

    [Fact]
    public void AnOldCountIsRemovedWhenAReviewStarts()
    {
        _ = Start();
        _services.Time.Advance(TimeSpan.FromDays(181));
        _ = Start();

        Assert.Equal(1, Log.All().Reviews);
    }

    /// <summary>A start that was stopped half way leaves a folder and no state, and the review before it is still the one under way.</summary>
    [Fact]
    public void AFolderWithoutAStateTakesNoCalls()
    {
        string work = Start();
        _services.Time.Advance(TimeSpan.FromMinutes(1));
        string orphan = Folder.Create(_services.Root);

        Assert.True(Log.Record(_services.Root, "code_read_symbol_source", failed: false));

        Assert.StartsWith("No lookup of the workers was counted.", Log.Describe(orphan), StringComparison.Ordinal);
        Assert.Contains("1× `code_read_symbol_source`", Log.Describe(work), StringComparison.Ordinal);
    }

    [Fact]
    public void ReviewsThatStartInTheSameMomentGetTheirOwnFolders()
    {
        string other = Path.Combine(_services.Files.Root, "other");

        string[] names = [.. new[] { _services.Root, _services.Root, other }.Select(root => Path.GetFileName(Folder.Create(root)))];

        Assert.Equal(["20260101-000000000", "20260101-000000001", "20260101-000000002"], names);
    }

    [Fact]
    public void AWorkerThatCallsAToolInALoopStopsBeingCounted()
    {
        _ = Start();
        string file = Assert.Single(_services.Files.EnumerateFiles(UserStatePaths.SkepticStatesDirectory(_services.Environment.HomeDirectory), "*.tools.jsonl", recursive: false));
        _services.Files.WriteAllText(file, new string('\n', 1024 * 1024));

        Assert.False(Log.Record(_services.Root, "code_read_symbol_source", failed: false));
    }

    private SkepticWorkFolder Folder => _services.Get<SkepticWorkFolder>();

    private string Start()
    {
        string work = Folder.Create(_services.Root);
        Folder.Save(work, SkepticTestData.Reading(_services.Root));
        return work;
    }
}
