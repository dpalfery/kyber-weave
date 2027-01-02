using KyberWeave.Application.Review;
using KyberWeave.Core.Review;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>Named recheck merges must drop every pending invalidated id, not only the gates named on the CLI.</summary>
public sealed class ReviewGatesPendingInvalidationRecheckTests : IDisposable
{
    private readonly InMemoryReviewServices _services = new();
    private readonly string _repo;
    private readonly string _report;

    public ReviewGatesPendingInvalidationRecheckTests()
    {
        _repo = Path.Combine(_services.Root, "repo");
        _report = Path.Combine(_repo, "out", "report.json");
        _services.Files.CreateDirectory(Path.Combine(_repo, ".kyber-weave"));
        _services.Files.CreateDirectory(Path.Combine(_repo, "src"));
        _services.Files.CreateDirectory(Path.GetDirectoryName(_report)!);
        _services.Files.WriteAllText(Path.Combine(_repo, "src/a.cs"), "x\n");
        _services.Files.WriteAllText(
            Path.Combine(_repo, ".kyber-weave", "kyber-weave.yml"),
            """
            review:
              gates:
                - id: csharp-lint
                  include: ["**/*.cs"]
                  run: [echo, cs]
                - id: markdown-lint
                  include: ["**/*.md"]
                  run: [echo, md]
                - id: untouched
                  include: ["**/*"]
                  run: [echo, all]
            """);
        _services.Files.WriteAllText(
            _report,
            ReviewJson.Write(new GateReport(
                GateReport.CurrentSchema,
                [
                    new GateResult("csharp-lint", true, 0, "stale-cs"),
                    new GateResult("markdown-lint", true, 0, "stale-md"),
                    new GateResult("untouched", true, 0, "kept"),
                ])));
        _ = GateReportTrust.TryRecordExplicitScopeRefusal(
            _services.Files,
            _services.Paths,
            _services.Environment,
            _report,
            InvalidatedGates.Of(["markdown-lint"]));
        _services.ScriptProgram("echo", TimeSpan.Zero);
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public void ANamedRecheckStripsPendingInvalidatedIdsAsWellAsTheGatesNamedOnTheCommandLine()
    {
        CapturedConsoleExecution<int> run = _services.Run(
            _services.ReviewGatesApp(),
            [
                "review", "gates", _repo,
                "--gate", "csharp-lint",
                "--paths", "src/a.cs",
                "--out", _report,
            ]);

        Assert.Equal(0, run.Result);
        GateReport written = ReviewJson.ReadGates(_services.Files.ReadAllText(_report));
        Assert.DoesNotContain(written.Gates, gate => gate.Id == "markdown-lint" || gate.Summary == "stale-md");
        Assert.NotEqual("stale-cs", written.Gates.Single(gate => gate.Id == "csharp-lint").Summary);
        Assert.Equal("kept", written.Gates.Single(gate => gate.Id == "untouched").Summary);
        Assert.False(_services.Files.FileExists(_report + GateReportTrust.SidecarSuffix));
    }

    /// <summary>Running the refused gate again is how a person recovers, so its fresh pass counts and the sidecar goes.</summary>
    [Fact]
    public void RunningTheRefusedGateAgainClearsTheSidecar()
    {
        _services.Files.WriteAllText(Path.Combine(_repo, "src/a.md"), "x\n");

        CapturedConsoleExecution<int> run = _services.Run(
            _services.ReviewGatesApp(),
            ["review", "gates", _repo, "--gate", "markdown-lint", "--paths", "src/a.md", "--out", _report]);

        Assert.Equal(0, run.Result);
        GateReport written = ReviewJson.ReadGates(_services.Files.ReadAllText(_report));
        Assert.NotEqual("stale-md", written.Gates.Single(gate => gate.Id == "markdown-lint").Summary);
        Assert.Equal("kept", written.Gates.Single(gate => gate.Id == "untouched").Summary);
        Assert.False(_services.Files.FileExists(_report + GateReportTrust.SidecarSuffix));
    }
}
