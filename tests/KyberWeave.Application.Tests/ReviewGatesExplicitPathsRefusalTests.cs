using KyberWeave.Application.Review;
using KyberWeave.Core.Arbiter.Facts;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Processes;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>Explicit <c>--paths</c> refusals must not leave a passing task-gate report delivery can read.</summary>
public sealed class ReviewGatesExplicitPathsRefusalTests : IDisposable
{
    private const string TaskFile = "src/A.cs";

    private readonly InMemoryReviewServices _services = new();
    private readonly string _repo;

    public ReviewGatesExplicitPathsRefusalTests()
    {
        _repo = Path.Combine(_services.Root, "repo");
        _services.Files.CreateDirectory(Path.Combine(_repo, ".kyber-weave"));
        _services.Files.CreateDirectory(Path.Combine(_repo, "src"));
        _services.Files.CreateDirectory(Path.Combine(_repo, "notes"));
        _services.Files.WriteAllText(Path.Combine(_repo, TaskFile), "x\n");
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
    public void ARefusedExplicitPathsRetryDropsAPriorPassingTaskGateReport()
    {
        string passing = Path.Combine(_repo, TaskGateNextStep.PassingReportPath("t1"));
        _services.Files.CreateDirectory(Path.GetDirectoryName(passing)!);
        _services.Files.WriteAllText(
            passing,
            ReviewJson.Write(new GateReport(GateReport.CurrentSchema, [new GateResult("probe", true, 0, "ok")])));

        CapturedConsoleExecution<int> run = Gates(
            "--agent", "csharp-dev", "--task", "t1", "--paths", "notes/todo.md");

        Assert.Equal(1, run.Result);
        Assert.Contains("KW-REVIEW-066", run.Output, StringComparison.Ordinal);
        Assert.True(_services.Files.FileExists(passing));
        GateReport remaining = ReviewJson.ReadGates(_services.Files.ReadAllText(passing));
        Assert.Empty(remaining.Gates);
        Assert.False(DeliveryAcceptsPass(TaskGateNextStep.PassingReportPath("t1")));
    }


    [Fact]
    public void ARefusedRunReportsWhenStalePassingEvidenceCannotBeReplaced()
    {
        string passing = Path.Combine(_repo, TaskGateNextStep.PassingReportPath("t1"));
        _services.Files.CreateDirectory(Path.GetDirectoryName(passing)!);
        _services.Files.WriteAllText(
            passing,
            ReviewJson.Write(new GateReport(GateReport.CurrentSchema, [new GateResult("probe", true, 0, "ok")])));
        _services.Files.FailWhen(
            operation => operation.Name == nameof(InMemoryFileSystem.WriteAllText)
                         && operation.Path == passing,
            new IOException("blocked"));

        CapturedConsoleExecution<int> run = Gates(
            "--agent", "csharp-dev", "--task", "t1", "--paths", "notes/todo.md");

        Assert.Equal(1, run.Result);
        Assert.Contains("KW-REVIEW-066", run.Output, StringComparison.Ordinal);
        Assert.Contains("KW-REVIEW-067", run.Output, StringComparison.Ordinal);
        GateReport remaining = ReviewJson.ReadGates(_services.Files.ReadAllText(passing));
        Assert.Contains(remaining.Gates, gate => gate.Passed);
        Assert.False(DeliveryAcceptsPass(TaskGateNextStep.PassingReportPath("t1")));
    }

    private bool DeliveryAcceptsPass(string relativeReportPath)
    {
        GateReportFacts facts = new(
            new InMemoryRepositoryFileStore(_services.Files),
            _services.Paths,
            _services.Environment);
        return facts.Agrees($"TASK_GATE: PASS report={relativeReportPath}", "repo") == true;
    }

    private CapturedConsoleExecution<int> Gates(params string[] options) =>
        _services.Run(_services.ReviewGatesApp(), ["review", "gates", _repo, .. options]);
}
