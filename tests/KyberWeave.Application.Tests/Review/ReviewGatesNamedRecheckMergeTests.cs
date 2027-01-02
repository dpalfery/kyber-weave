using KyberWeave.Core.Review;
using KyberWeave.Domain.Processes;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>Named-gate recheck runs invalidate every requested id before merging fresh results.</summary>
public sealed class ReviewGatesNamedRecheckMergeTests : IDisposable
{
    private readonly InMemoryReviewServices _services = new();
    private readonly string _repo;
    private readonly string _report;

    public ReviewGatesNamedRecheckMergeTests()
    {
        _repo = Path.Combine(_services.Root, "repo");
        _report = Path.Combine(_repo, "out", "report.json");
        _services.Files.CreateDirectory(Path.Combine(_repo, ".kyber-weave"));
        _services.Files.CreateDirectory(Path.Combine(_repo, "src"));
        _services.Files.CreateDirectory(Path.Combine(_repo, "notes"));
        _services.Files.CreateDirectory(Path.GetDirectoryName(_report)!);
        _services.Files.WriteAllText(Path.Combine(_repo, "src/a.cs"), "x\n");
        _services.Files.WriteAllText(Path.Combine(_repo, "notes/readme.md"), "x\n");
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
        _services.ScriptProgram("echo", TimeSpan.Zero);
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public void ARunningNamedRecheckReplacesRequestedIdsAndKeepsUnrelatedResults()
    {
        CapturedConsoleExecution<int> run = _services.Run(
            _services.ReviewGatesApp(),
            [
                "review", "gates", _repo,
                "--gate", "csharp-lint", "--gate", "markdown-lint",
                "--paths", "src/a.cs",
                "--out", _report,
            ]);

        Assert.Equal(0, run.Result);
        ProcessRunRequest echo = Assert.Single(_services.Processes.Calls, call => call.Program == "echo");
        Assert.Equal(["cs"], echo.Arguments);
        GateReport written = ReviewJson.ReadGates(_services.Files.ReadAllText(_report));
        Assert.Equal(["csharp-lint", "untouched"], written.Gates.Select(gate => gate.Id).Order(StringComparer.Ordinal));
        Assert.Equal("kept", written.Gates.Single(gate => gate.Id == "untouched").Summary);
        Assert.DoesNotContain(written.Gates, gate => gate.Id == "markdown-lint");
        Assert.NotEqual("stale-cs", written.Gates.Single(gate => gate.Id == "csharp-lint").Summary);
    }
}
