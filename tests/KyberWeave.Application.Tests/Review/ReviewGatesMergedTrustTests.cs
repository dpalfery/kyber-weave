using KyberWeave.Application.Review;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Review;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Application.Tests.Review;

public sealed class ReviewGatesMergedTrustTests
{
    [Fact]
    public void MergedWithExistingStripsPendingInvalidatedIdsBeforeMergingFreshResults()
    {
        InMemoryFileSystem files = new();
        FakePathResolver paths = new(files);
        FakeProcessEnvironment environment = new("/work", isFileSystemCaseInsensitive: false);
        const string report = "/work/repo/out/report.json";
        files.CreateDirectory("/work/repo/out");
        files.WriteAllText(
            report,
            ReviewJson.Write(new GateReport(
                GateReport.CurrentSchema,
                [
                    new GateResult("csharp-lint", true, 0, "stale-cs"),
                    new GateResult("markdown-lint", true, 0, "stale-md"),
                    new GateResult("untouched", true, 0, "kept"),
                ])));
        Assert.True(GateReportTrust.TryRecordExplicitScopeRefusal(files, paths, environment, report, ["markdown-lint"]));

        IReadOnlyList<ReviewGate> declared =
        [
            new ReviewGate("csharp-lint", ["echo"]),
            new ReviewGate("markdown-lint", ["echo"]),
            new ReviewGate("untouched", ["echo"]),
        ];
        GateReport ran = new(GateReport.CurrentSchema, [new GateResult("csharp-lint", true, 0, "fresh")]);

        GateReport merged = ReviewGatesService.MergedWithExisting(
            files,
            paths,
            environment,
            declared,
            ran,
            report,
            ["csharp-lint"]);

        Assert.DoesNotContain(merged.Gates, gate => gate.Id == "markdown-lint");
        Assert.Equal("fresh", merged.Gates.Single(gate => gate.Id == "csharp-lint").Summary);
        Assert.Equal("kept", merged.Gates.Single(gate => gate.Id == "untouched").Summary);
    }
}
