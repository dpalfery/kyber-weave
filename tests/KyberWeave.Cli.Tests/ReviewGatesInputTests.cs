using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// The <c>review gates</c> operands that name nothing: a path, <c>--config</c>, <c>--out</c> or <c>--agent</c> given an empty or
/// blank value. Each is refused as bad input (KW-REVIEW-028, exit 2) naming the option, before any gate runs.
/// </summary>
public sealed class ReviewGatesInputTests : IDisposable
{
    private const string InvalidInput = "KW-REVIEW-028";
    private const int ClientInputExitCode = 2;
    private const string Marker = "ran.marker";

    private readonly InMemoryReviewServices _services = new();
    private readonly string _repo;

    public ReviewGatesInputTests()
    {
        _repo = Path.Combine(_services.Root, "repo");
        _services.Files.CreateDirectory(Path.Combine(_repo, ".kyber-weave"));

        // The gate writes a marker when it runs, so a refusal that comes too late is visible as the marker's existence.
        _services.Files.WriteAllText(
            Path.Combine(_repo, ".kyber-weave", "kyber-weave.yml"),
            "review:\n  gates:\n    - id: probe\n      run: [touch, " + Marker + "]\n");
    }

    /// <summary>Releases the services.</summary>
    public void Dispose()
    {
        _services.Dispose();
    }

    [Theory]
    [InlineData("[path]", "")]
    [InlineData("[path]", "   ")]
    [InlineData("--config", "")]
    [InlineData("--config", "   ")]
    [InlineData("--out", "")]
    [InlineData("--out", "   ")]
    [InlineData("--agent", "")]
    [InlineData("--agent", "   ")]
    [InlineData("--technology", "")]
    [InlineData("--technology", "   ")]
    [InlineData("--paths", "")]
    [InlineData("--paths", "   ")]
    [InlineData("--paths", "src/a.cs,,notes/b.md")]
    public void AnEmptyOperandIsRefusedNamingTheOptionBeforeAnyGateRuns(string option, string value)
    {
        string[] arguments = option == "[path]"
            ? ["review", "gates", value, "--format", "json"]
            : ["review", "gates", _repo, option, value, "--format", "json"];

        _services.ScriptProgram("touch", TimeSpan.Zero);

        CapturedConsoleExecution<int> run = _services.Run(_services.ReviewGatesApp(), arguments);

        Assert.Equal(ClientInputExitCode, run.Result);
        Assert.Contains(InvalidInput, run.Output, StringComparison.Ordinal);
        Assert.Contains(option, run.Output, StringComparison.Ordinal);
        Assert.Empty(_services.Processes.Calls);
    }

    [Fact]
    public void ATechnologyWithoutAnAgentIsRefused()
    {
        CapturedConsoleExecution<int> run = _services.Run(
            _services.ReviewGatesApp(), ["review", "gates", _repo, "--technology", "csharp", "--format", "json"]);

        Assert.Equal(ClientInputExitCode, run.Result);
        Assert.Contains("--technology", run.Output, StringComparison.Ordinal);
        Assert.Empty(_services.Processes.Calls);
    }

    /// <summary>The option reaches the gate runner: only the named technology's gate runs for a change in no plan.</summary>
    [Fact]
    public void ANamedTechnologyRunsThatTechnologysGate()
    {
        _services.Files.WriteAllText(
            Path.Combine(_repo, ".kyber-weave", "kyber-weave.yml"),
            "review:\n  technology-gates:\n    csharp:\n      - id: probe\n        run: [touch, " + Marker + "]\n");
        _services.ScriptProgram("touch", TimeSpan.Zero);

        CapturedConsoleExecution<int> run = _services.Run(
            _services.ReviewGatesApp(),
            ["review", "gates", _repo, "--agent", "dev-easy", "--technology", "csharp", "--paths", "a.cs", "--format", "json"]);

        Assert.Equal(0, run.Result);
        Assert.Contains(_services.Processes.Calls, call => call.ToString().Contains("touch", StringComparison.Ordinal));
    }
}
