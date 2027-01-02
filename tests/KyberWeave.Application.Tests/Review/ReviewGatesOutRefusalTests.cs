using KyberWeave.Application.Review;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.Review;
using KyberWeave.Tests.FileSystem;
using KyberWeave.Tests.Fakes;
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
            ["markdown-lint"],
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
            _files, _paths, _environment, "out/report.json", [], report);

        GateReport written = ReviewJson.ReadGates(_files.ReadAllText("/work/out/report.json"));
        Assert.Empty(written.Gates);
    }
}
