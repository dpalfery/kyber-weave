using KyberWeave.Domain.Processes;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>Comma expansion in one <c>--paths</c> value must reach gate argv as separate arguments.</summary>
public sealed class ReviewGatesCommaPathsArgvTests : IDisposable
{
    private readonly InMemoryReviewServices _services = new();
    private readonly string _repo;

    public ReviewGatesCommaPathsArgvTests()
    {
        _repo = Path.Combine(_services.Root, "repo");
        _services.Files.CreateDirectory(Path.Combine(_repo, ".kyber-weave"));
        _services.Files.CreateDirectory(Path.Combine(_repo, "src"));
        _services.Files.WriteAllText(Path.Combine(_repo, "src/a.cs"), "x\n");
        _services.Files.WriteAllText(Path.Combine(_repo, "src/b.cs"), "x\n");
        _services.Files.WriteAllText(
            Path.Combine(_repo, ".kyber-weave", "kyber-weave.yml"),
            """
            review:
              task-gates:
                csharp-dev:
                  - id: argv-probe
                    include: ["**/*.cs"]
                    run: [echo, "{changed}"]
            """);
        _services.ScriptProgram("echo", TimeSpan.Zero);
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public void CommaSeparatedPathsExpandToTwoObservedGateArguments()
    {
        CapturedConsoleExecution<int> run = _services.Run(
            _services.ReviewGatesApp(),
            ["review", "gates", _repo, "--agent", "csharp-dev", "--task", "t1", "--paths", "src/a.cs,src/b.cs"]);

        Assert.Equal(0, run.Result);
        ProcessRunRequest? echo = _services.Processes.Calls.FirstOrDefault(call => call.Program == "echo");
        Assert.NotNull(echo);
        Assert.Equal(["src/a.cs", "src/b.cs"], echo!.Arguments);
    }
}
