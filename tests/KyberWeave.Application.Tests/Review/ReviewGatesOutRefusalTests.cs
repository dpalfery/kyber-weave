using KyberWeave.Application.Review;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.Review;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Application.Tests.Review;

public sealed class ReviewGatesOutRefusalTests
{
    private readonly InMemoryFileSystem _files = new();
    private readonly FakePathResolver _paths;
    private readonly FakeProcessEnvironment _environment;

    public ReviewGatesOutRefusalTests()
    {
        _files.CreateDirectory("/work/out");
        _paths = new FakePathResolver(_files);
        _environment = new FakeProcessEnvironment(currentDirectory: "/work");
    }

    [Fact]
    public void RefusalStripsOnlyRequestedGatesFromARelativeOutReport()
    {
        _files.WriteAllText(
            "/work/out/report.json",
            ReviewJson.Write(new GateReport(
                GateReport.CurrentSchema,
                [
                    new GateResult("csharp-lint", true, 0, "ok"),
                    new GateResult("markdown-lint", true, 0, "ok"),
                ])));
        DiagnosticReport report = new();

        ReviewGatesService.UpdateOutReportForRefusal(
            _files,
            _paths,
            _environment,
            "out/report.json",
            InvalidatedGates.Of(["markdown-lint"]),
            report);

        GateReport written = ReviewJson.ReadGates(_files.ReadAllText("/work/out/report.json"));
        Assert.Equal(["csharp-lint"], written.Gates.Select(gate => gate.Id));
        Assert.Empty(report.Items);
    }

    [Fact]
    public void EmptyCatalogRefusalWithOutWritesAnEmptyReport()
    {
        _files.WriteAllText(
            "/work/out/report.json",
            ReviewJson.Write(new GateReport(
                GateReport.CurrentSchema,
                [new GateResult("probe", true, 0, "ok")])));
        DiagnosticReport report = new();

        ReviewGatesService.UpdateOutReportForRefusal(
            _files, _paths, _environment, "out/report.json", InvalidatedGates.All, report);

        GateReport written = ReviewJson.ReadGates(_files.ReadAllText("/work/out/report.json"));
        Assert.Empty(written.Gates);
    }

    /// <summary>Otherwise the pass the first refusal could not drop is reported again by every later one.</summary>
    [Fact]
    public void ARefusalAlsoDropsWhatAnEarlierOneCouldNot()
    {
        _files.WriteAllText(
            "/work/out/report.json",
            ReviewJson.Write(new GateReport(
                GateReport.CurrentSchema,
                [new GateResult("first", true, 0, "ok"), new GateResult("second", true, 0, "ok"), new GateResult("other", true, 0, "ok")])));
        Assert.True(GateReportTrust.TryRecordExplicitScopeRefusal(
            _files, _paths, _environment, "out/report.json", InvalidatedGates.Of(["first"])));
        DiagnosticReport report = new();

        ReviewGatesService.UpdateOutReportForRefusal(
            _files, _paths, _environment, "out/report.json", InvalidatedGates.Of(["second"]), report);

        Assert.Equal(["other"], ReviewJson.ReadGates(_files.ReadAllText("/work/out/report.json")).Gates.Select(gate => gate.Id));
        Assert.Empty(report.Items);
        Assert.False(_files.FileExists(GateReportTrust.SidecarPath("/work/out/report.json")));
    }

    /// <summary>The sidecar stands in for a report that still shows a pass. Once the report is rewritten, nothing needs it.</summary>
    [Theory]
    [InlineData(".trust.json", false)]
    [InlineData("report.json", true)]
    public void OnlyAStalePassThatStaysIsReported(string unwritable, bool isReported)
    {
        _files.WriteAllText(
            "/work/out/report.json",
            ReviewJson.Write(new GateReport(GateReport.CurrentSchema, [new GateResult("probe", true, 0, "ok")])));
        _files.FailWhen(
            one => one.Name == nameof(InMemoryFileSystem.WriteAllText) && one.Path?.EndsWith(unwritable, StringComparison.Ordinal) == true,
            new IOException("blocked"));
        DiagnosticReport report = new();

        ReviewGatesService.UpdateOutReportForRefusal(
            _files, _paths, _environment, "out/report.json", InvalidatedGates.Of(["probe"]), report);

        Assert.Equal(isReported, report.Items.Any(one => one.Code == ReviewGateReporting.StaleTaskGateEvidenceNotCleared));
    }

    [Theory]
    [InlineData("a", "b", "a")]
    [InlineData("", "b,c", "b,c")]
    [InlineData("", "", null)]
    public void ARefusalCoversTheNamedGatesElseTheAdmittedOnesElseAll(string named, string admitted, string? expected)
    {
        ReviewGatesRequest request = new(
            "repo", null, null, null, null, [], Split(named), false, false, false, false, false, null, false, false, false, false);

        InvalidatedGates refused = ReviewGatesCouncilPlan.RequestedBy(request, [.. Split(admitted).Select(id => new ReviewGate(id, ["echo"]))]);

        Assert.Equal(expected is null ? null : Split(expected), refused.Ids);

        static string[] Split(string ids) => ids.Split(',', StringSplitOptions.RemoveEmptyEntries);
    }
}
