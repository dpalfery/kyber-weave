using KyberWeave.Contracts.Services;
using KyberWeave.Domain.Processes;
using KyberWeave.Domain.Review.Skeptic;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Cli.Tests;

/// <summary><c>review test-proof</c> keeps a receipt only for tests that ran, passed and ran on the code as it is.</summary>
public sealed class ReviewTestProofCommandTests : IDisposable
{
    private const string Passed = "  total: 12\n  failed: 0\n";

    private readonly InMemoryReviewServices _services = new();

    public ReviewTestProofCommandTests()
    {
        _services.Write("src/Cart.cs", "class Cart;");
        _services.Write("tests/CartTests.cs", "class CartTests;");
        _services.ScriptPatch(string.Empty);
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task APassingRunProvesThisCodeAndNoOther()
    {
        _services.Processes.Script("make", new ProcessRunResult(0, Passed, false), "test");

        CapturedConsoleExecution<int> run = Run("--", "make", "test");

        Assert.Equal(0, run.Result);
        Assert.Contains("PROVEN — none of 12 tests failed", run.Output, StringComparison.Ordinal);
        Assert.Equal("make test", (await ReadAsync()).Proof?.Command);

        _services.Write("src/Cart.cs", "class Cart { }");
        TestProofState changed = await ReadAsync();
        Assert.Null(changed.Proof);
        Assert.Equal("The code changed since the tests passed.", changed.Problem);
    }

    [Theory]
    [InlineData(1, "  total: 12\n  failed: 1\n", "the tests did not pass")]
    [InlineData(0, "  total: 12\n  failed: 1\n", "the tests did not pass")]
    [InlineData(0, "done", "printed no test count")]
    [InlineData(0, "  total: 0\n  failed: 0\n", "ran no tests")]
    public async Task ARunThatProvesNothingAlsoRemovesTheOldReceipt(int exitCode, string output, string reason)
    {
        _services.Write(".kyber-weave/cache/test-proof.json", """{"Code":"old","Command":"make test","Tests":1,"StartedAt":"2026-01-01T00:00:00+00:00"}""");
        _services.Processes.Script("make", new ProcessRunResult(exitCode, output, false), "test");

        CapturedConsoleExecution<int> run = Run("--", "make", "test");

        Assert.Equal(1, run.Result);
        Assert.Contains("KW-REVIEW-071", run.Output, StringComparison.Ordinal);
        Assert.Contains(reason, run.Output, StringComparison.Ordinal);
        Assert.Equal("No test run is on record.", (await ReadAsync()).Problem);
    }

    [Fact]
    public async Task ADamagedReceiptProvesNothing()
    {
        _services.Write(".kyber-weave/cache/test-proof.json", "{ half");

        Assert.Equal("The record of the last test run cannot be read.", (await ReadAsync()).Problem);
    }

    [Fact]
    public void CodeThatChangesDuringTheRunIsNotProven()
    {
        _services.Processes.Script("make", _ =>
        {
            _services.Write("src/Cart.cs", "class Cart { }");
            return new ProcessRunResult(0, Passed, false);
        });

        CapturedConsoleExecution<int> run = Run("--", "make", "test");

        Assert.Equal(1, run.Result);
        Assert.Contains("files changed while the tests ran: src/Cart.cs.", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void TheConfiguredCommandRunsWhenNoneIsGiven()
    {
        _services.Write(".kyber-weave/kyber-weave.yml", "review:\n  skeptic:\n    test-command: [make, check]\n");
        _services.Processes.Script("make", new ProcessRunResult(0, Passed, false), "check");

        Assert.Contains("with: make check", Run().Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "MISTAKES — No mistake could be tried on purpose in this change.")]
    [InlineData(true, null)]
    public async Task MistakesAreMadeAfterAPassingRunWhenTheProjectAsksForThem(bool isSkipped, string? line)
    {
        _services.Write(".kyber-weave/kyber-weave.yml", "review:\n  skeptic:\n    deliberate-mistakes: true\n");
        _services.Processes.Script("make", new ProcessRunResult(0, Passed, false), "test");

        string[] options = isSkipped ? ["--skip-mistakes"] : [];
        string output = Run([.. options, "--", "make", "test"]).Output;

        Assert.Equal(line is not null, output.Contains(line ?? "MISTAKES", StringComparison.Ordinal));
        Assert.Equal(line is not null, (await ReadAsync()).Proof?.Mistakes is not null);
    }

    [Theory]
    [InlineData("name the test command after '--'")]
    [InlineData("leave out '--no-build'", "--", "dotnet", "test", "--no-build")]
    [InlineData("the program 'gone' was not found", "--", "gone")]
    public void ACommandThatCannotProveAnythingIsRefused(string reason, params string[] arguments)
    {
        _services.Processes.WithMissingProgram("gone");

        CapturedConsoleExecution<int> run = Run(arguments);

        Assert.Equal(2, run.Result);
        Assert.Contains(reason, run.Output, StringComparison.Ordinal);
    }

    private async Task<TestProofState> ReadAsync() => _services.Get<ITestProofService>().Read(
        _services.Root,
        await _services.Get<ICodeFingerprinter>().ReadAsync(_services.Root, TestContext.Current.CancellationToken));

    private CapturedConsoleExecution<int> Run(params string[] arguments) =>
        _services.Run(CommandAppFixture.ReviewSkeptic(_services.Register, _services.Ansi), ["review", "test-proof", _services.Root, .. arguments]);
}
