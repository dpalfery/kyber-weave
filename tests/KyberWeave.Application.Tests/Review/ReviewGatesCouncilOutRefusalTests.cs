using KyberWeave.Core.Review;
using KyberWeave.Domain.Processes;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>Refused named-gate rechecks strip only the requested ids from an existing <c>--out</c> report.</summary>
public sealed class ReviewGatesCouncilOutRefusalTests : IDisposable
{
    private readonly InMemoryReviewServices _services = new();
    private readonly string _repo;
    private readonly string _report;

    public ReviewGatesCouncilOutRefusalTests()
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
                    new GateResult("csharp-lint", true, 0, "ok"),
                    new GateResult("markdown-lint", true, 0, "ok"),
                    new GateResult("untouched", true, 0, "ok"),
                ])));
        _services.ScriptProgram("echo", TimeSpan.Zero);
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public void APartialNamedRecheckRefusalStripsOnlyTheRequestedGateResults()
    {
        CapturedConsoleExecution<int> run = _services.Run(
            _services.ReviewGatesApp(),
            [
                "review", "gates", _repo,
                "--gate", "csharp-lint", "--gate", "markdown-lint",
                "--paths", "data/nomatch.bin",
                "--out", _report,
            ]);

        Assert.Equal(1, run.Result);
        Assert.Contains("KW-REVIEW-066", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(_services.Processes.Calls, call => call.Program == "echo");
        GateReport written = ReviewJson.ReadGates(_services.Files.ReadAllText(_report));
        Assert.Equal(["untouched"], written.Gates.Select(gate => gate.Id));
    }
}
