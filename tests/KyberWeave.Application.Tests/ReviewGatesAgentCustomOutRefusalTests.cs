using KyberWeave.Application.Review;
using KyberWeave.Core.Arbiter.Facts;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Processes;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>Agent <c>KW-REVIEW-066</c> must invalidate every report path it owns, not only the canonical task file.</summary>
public sealed class ReviewGatesAgentCustomOutRefusalTests : IDisposable
{
    private readonly InMemoryReviewServices _services = new();
    private readonly string _repo;

    public ReviewGatesAgentCustomOutRefusalTests()
    {
        _repo = Path.Combine(_services.Root, "repo");
        _services.Files.CreateDirectory(Path.Combine(_repo, ".kyber-weave"));
        _services.Files.CreateDirectory(Path.Combine(_repo, "src"));
        _services.Files.CreateDirectory(Path.Combine(_repo, "notes"));
        _services.Files.WriteAllText(Path.Combine(_repo, "src/A.cs"), "x\n");
        _services.Files.WriteAllText(Path.Combine(_repo, "notes/todo.md"), "x\n");
        _services.Files.WriteAllText(
            Path.Combine(_repo, ".kyber-weave", "kyber-weave.yml"),
            """
            review:
              task-gates:
                csharp-dev:
                  - id: probe
                    include: ["**/*.cs"]
                    run: [verify]
            """);
        _services.ScriptProgram("verify", TimeSpan.Zero);
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public void ARefusedAgentRunWithoutTaskClearsStalePassingEvidenceAtCustomOut()
    {
        string custom = Path.Combine(_repo, "artifacts", "custom-gates.json");
        _services.Files.CreateDirectory(Path.GetDirectoryName(custom)!);
        _services.Files.WriteAllText(
            custom,
            ReviewJson.Write(new GateReport(GateReport.CurrentSchema, [new GateResult("probe", true, 0, "ok")])));

        CapturedConsoleExecution<int> run = Gates(
            "--agent", "csharp-dev", "--paths", "notes/todo.md", "--out", custom);

        Assert.Equal(1, run.Result);
        Assert.Contains("KW-REVIEW-066", run.Output, StringComparison.Ordinal);
        Assert.Empty(ReviewJson.ReadGates(_services.Files.ReadAllText(custom)).Gates);
        Assert.False(AcceptsPassAt(custom));
        Assert.False(_services.Files.FileExists(custom + GateReportTrust.SidecarSuffix));
    }

    [Fact]
    public void ARefusedAgentRunWithTaskAndDistinctOutClearsBothReports()
    {
        string custom = Path.Combine(_repo, "artifacts", "custom-gates.json");
        string canonical = Path.Combine(_repo, TaskGateNextStep.PassingReportPath("t1"));
        _services.Files.CreateDirectory(Path.GetDirectoryName(custom)!);
        _services.Files.CreateDirectory(Path.GetDirectoryName(canonical)!);
        GateReport passing = new(GateReport.CurrentSchema, [new GateResult("probe", true, 0, "ok")]);
        _services.Files.WriteAllText(custom, ReviewJson.Write(passing));
        _services.Files.WriteAllText(canonical, ReviewJson.Write(passing));

        CapturedConsoleExecution<int> run = Gates(
            "--agent", "csharp-dev", "--task", "t1",
            "--paths", "notes/todo.md", "--out", custom);

        Assert.Equal(1, run.Result);
        Assert.Contains("KW-REVIEW-066", run.Output, StringComparison.Ordinal);
        Assert.Empty(ReviewJson.ReadGates(_services.Files.ReadAllText(custom)).Gates);
        Assert.Empty(ReviewJson.ReadGates(_services.Files.ReadAllText(canonical)).Gates);
        Assert.False(AcceptsPassAt(TaskGateNextStep.PassingReportPath("t1")));
        Assert.False(_services.Files.FileExists(custom + GateReportTrust.SidecarSuffix));
        Assert.False(_services.Files.FileExists(canonical + GateReportTrust.SidecarSuffix));
    }

    [Fact]
    public void ARefusedAgentRunWithTaskAndDefaultOutTouchesTheCanonicalReportOnce()
    {
        string canonical = Path.Combine(_repo, TaskGateNextStep.PassingReportPath("t1"));
        _services.Files.CreateDirectory(Path.GetDirectoryName(canonical)!);
        _services.Files.WriteAllText(
            canonical,
            ReviewJson.Write(new GateReport(GateReport.CurrentSchema, [new GateResult("probe", true, 0, "ok")])));
        int reportWrites = 0;
        _services.Files.FailWhen(
            operation =>
            {
                if (operation.Name != nameof(InMemoryFileSystem.WriteAllText) || operation.Path != canonical)
                    return false;

                reportWrites++;
                return false;
            });

        CapturedConsoleExecution<int> run = Gates(
            "--agent", "csharp-dev", "--task", "t1", "--paths", "notes/todo.md");

        Assert.Equal(1, run.Result);
        Assert.Equal(1, reportWrites);
        Assert.False(_services.Files.FileExists(canonical + GateReportTrust.SidecarSuffix));
    }

    private bool AcceptsPassAt(string absoluteReportPath)
    {
        GateReportFacts facts = new(
            new InMemoryRepositoryFileStore(_services.Files),
            _services.Paths,
            _services.Environment);
        string relative = Path.GetRelativePath(_repo, absoluteReportPath);
        return facts.Agrees($"TASK_GATE: PASS report={relative}", "repo") == true;
    }

    private CapturedConsoleExecution<int> Gates(params string[] options) =>
        _services.Run(_services.ReviewGatesApp(), ["review", "gates", _repo, .. options]);
}
