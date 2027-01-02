using System.Text.Json;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Processes;
using KyberWeave.Domain.Review.Skeptic;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Cli.Tests;

/// <summary><c>review skeptic check</c> reports what code alone finds, and a change from someone else cannot lower its own review.</summary>
public sealed class ReviewSkepticCheckCommandTests : IDisposable
{
    private const string Rules =
        """{ "rules": [{ "id": "only-interfaces", "why": "Contracts hold interfaces", "in": ["src/Contracts/**"], "typesAllowed": ["interface"] }] }""";

    private const string OneLineAdded =
        """
        diff --git a/src/Contracts/Rows.cs b/src/Contracts/Rows.cs
        --- a/src/Contracts/Rows.cs
        +++ b/src/Contracts/Rows.cs
        @@ -1,0 +2,2 @@
        +record New;
        +record Newer;
        """;

    private readonly InMemoryReviewServices _services = new();

    public ReviewSkepticCheckCommandTests()
    {
        _services.Write(".kyber-weave/review-rules.json", Rules);
        _services.Write("src/Contracts/Rows.cs", "record Old;\nrecord New;\nrecord Newer;");
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public void OneBrokenRuleIsOneFindingWithItsPlaces()
    {
        _services.ScriptPatch(OneLineAdded);

        CapturedConsoleExecution<int> run = Run();

        Assert.Equal(1, run.Result);
        Assert.StartsWith("STATUS: COMPLETE", run.Output, StringComparison.Ordinal);
        Assert.Contains("FINDINGS: 0 critical, 1 major, 0 minor, 0 nitpick", run.Output, StringComparison.Ordinal);
        Assert.Contains("- **Major** — structure — `src/Contracts/Rows.cs:2`: 2 places break a rule of this project: Contracts hold interfaces.", run.Output, StringComparison.Ordinal);
        Assert.Contains("`src/Contracts/Rows.cs:3`: `Newer`", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("`Old`", run.Output, StringComparison.Ordinal);
        Assert.Contains("This project has no tests.", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutAReceiptTheReportShowsHowToGetOne()
    {
        _services.Write("tests/RowTests.cs", "class RowTests;");
        _services.ScriptPatch(OneLineAdded);

        Assert.Contains("No test run is on record. Run `kyber-weave review test-proof . -- <the test command>`.", Run().Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void APullRequestIsJudgedByTheSettingsAndRulesOfItsBase(bool isPullRequest, int majors)
    {
        _services.Write(".kyber-weave/review-rules.json", """{ "rules": [] }""");
        _services.Write(".kyber-weave/kyber-weave.yml", "review:\n  skeptic:\n    minimum-severity: critical\n");
        _services.ScriptPatch(OneLineAdded);
        _services.WriteAt("base123", ".kyber-weave/review-rules.json", Rules);

        string output = Run(isPullRequest ? ["--pull-request"] : []).Output;

        Assert.Contains($"{majors} major", output, StringComparison.Ordinal);
    }

    [Fact]
    public void AHigherSensitivityLeavesOutWhatItDoesNotReport()
    {
        _services.Write(".kyber-weave/kyber-weave.yml", "review:\n  skeptic:\n    minimum-severity: critical\n");
        _services.ScriptPatch(OneLineAdded);

        CapturedConsoleExecution<int> run = Run();

        Assert.Equal(0, run.Result);
        Assert.Contains("No findings.", run.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("minor", true)]
    [InlineData("critical", false)]
    public void MethodsThatLookAlikeAreListedUnlessOnlyTheWorstCounts(string severity, bool isListed)
    {
        const string Body = "{ decimal sum = 0; foreach (Line line in lines) { if (line.Count > 0) sum += Math.Round(line.Price * line.Count, 2); } return sum; }";
        _services.Write(".kyber-weave/kyber-weave.yml", $"review:\n  skeptic:\n    minimum-severity: {severity}\n");
        _services.Write("src/Cart.cs", $"class Cart {{ decimal Total(List<Line> lines) {Body} }}");
        _services.Write("src/Basket.cs", $"class Basket {{ decimal Sum(List<Line> lines) {Body} }}");
        _services.ScriptPatch(string.Empty, "src/Basket.cs");

        string output = Run().Output;

        Assert.Equal(isListed, output.Contains("LOOKS ALIKE, for you to judge: 1", StringComparison.Ordinal));
        Assert.Equal(isListed, output.Contains("`Sum` at `src/Basket.cs:1` and `Total` at `src/Cart.cs:1`", StringComparison.Ordinal));
    }

    [Fact]
    public void ARefusedRuleFileMakesTheReviewIncomplete()
    {
        _services.Write(".kyber-weave/review-rules.json", """{ "rules": [{ "id": "x", "whi": "y" }] }""");
        _services.ScriptPatch(OneLineAdded);

        CapturedConsoleExecution<int> run = Run();

        Assert.Equal(1, run.Result);
        Assert.StartsWith("STATUS: INCOMPLETE — KW-REVIEW-073", run.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, 1, "STATUS: INCOMPLETE — KW-REVIEW-073: not checked with `lint`, because the program 'lint' was not found")]
    [InlineData(true, 0, "- Not checked with `lint`, because an analysis tool can run the code of the change")]
    public void AnAnalysisToolThatDidNotRunIsNeverAPass(bool isPullRequest, int exitCode, string says)
    {
        const string Settings = "review:\n  skeptic:\n    tools:\n      - id: lint\n        run: [lint, \"{report}\"]\n";
        _services.Write(".kyber-weave/review-rules.json", """{ "rules": [] }""");
        _services.Write(".kyber-weave/kyber-weave.yml", Settings);
        _services.ScriptPatch(OneLineAdded);
        _services.WriteAt("base123", ".kyber-weave/kyber-weave.yml", Settings);
        _services.Processes.WithMissingProgram("lint");

        CapturedConsoleExecution<int> run = Run(isPullRequest ? ["--pull-request"] : []);

        Assert.Equal(exitCode, run.Result);
        Assert.Contains(says, run.Output, StringComparison.Ordinal);
        Assert.Equal(isPullRequest, !_services.Processes.Calls.Any(call => call.Program == "lint"));
    }

    [Fact]
    public void AnAnalysisToolReportsWhatIsNew()
    {
        _services.Write(".kyber-weave/review-rules.json", """{ "rules": [] }""");
        _services.Write(".kyber-weave/kyber-weave.yml", "review:\n  skeptic:\n    tools:\n      - id: lint\n        run: [lint, \"{report}\"]\n        findings: [Dead]\n");
        _services.Processes
            .Script("git", new ProcessRunResult(0, "/repo/.git\n", false), "rev-parse", "--absolute-git-dir")
            .Script("git", new ProcessRunResult(0, string.Empty, false), "read-tree", "base123:./")
            .Script("git", new ProcessRunResult(0, string.Empty, false), "checkout-index", "--all", "--quiet")
            .Script("lint", request =>
            {
                const string one = """{"ruleId":"Dead","message":{"text":"`New` is not used"},"locations":[{"physicalLocation":{"artifactLocation":{"uri":"src/Contracts/Rows.cs"},"region":{"startLine":2}}}]}""";
                string results = request.WorkingDirectory!.EndsWith("after", StringComparison.Ordinal) ? one : string.Empty;
                _services.Files.WriteAllText(request.Arguments[0], """{"version":"2.1.0","runs":[{"tool":{"driver":{"name":"Lint"}},"results":[RESULTS]}]}""".Replace("RESULTS", results, StringComparison.Ordinal));
                return new ProcessRunResult(0, string.Empty, false);
            });
        _services.ScriptPatch(OneLineAdded);

        CapturedConsoleExecution<int> run = Run();

        Assert.StartsWith("STATUS: COMPLETE", run.Output, StringComparison.Ordinal);
        Assert.Contains("FINDINGS: 0 critical, 0 major, 1 minor, 0 nitpick", run.Output, StringComparison.Ordinal);
        Assert.Contains("- **Minor** — analysis tool — `src/Contracts/Rows.cs:2`: `New` is not used. Proof: rule `Dead` of `lint`", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutAChangeNothingIsReviewed()
    {
        _services.ScriptPatch(string.Empty);

        CapturedConsoleExecution<int> run = Run();

        Assert.Equal(1, run.Result);
        Assert.StartsWith("STATUS: BLOCKED — KW-REVIEW-072: Nothing changed since 'origin/HEAD'.", run.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("artifacts/a.xml", 1)]
    [InlineData("elsewhere/a.xml", 0)]
    public void UntestedLinesAreOneFindingAndAMissingReportIsSaid(string report, int minors)
    {
        _services.Write(".kyber-weave/review-rules.json", """{ "rules": [] }""");
        _services.Write(".kyber-weave/kyber-weave.yml", "review:\n  skeptic:\n    coverage: true\n    test-command: [make]\n");
        _services.Write("tests/RowTests.cs", "class RowTests;");
        _services.Write(report, """<coverage><class filename="src/Contracts/Rows.cs"><line number="2" hits="0" /><line number="3" hits="0" /></class></coverage>""");
        _services.ScriptPatch(OneLineAdded);
        WriteReceipt();

        string output = Run().Output;

        Assert.Contains($"{minors} minor", output, StringComparison.Ordinal);
        Assert.Contains(minors == 1 ? "No test runs `src/Contracts/Rows.cs`, line 2 to 3." : "wrote no coverage report", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("base123", "The tests noticed 2 of 3 mistakes made on purpose.", 1)]
    [InlineData("other", "were made in another change", 0)]
    [InlineData(null, "No mistake was made on purpose in this code", 0)]
    public async Task UnnoticedMistakesOfTheLastTestRunAreReported(string? madeSince, string note, int minors)
    {
        _services.Write(".kyber-weave/review-rules.json", """{ "rules": [] }""");
        _services.Write(".kyber-weave/kyber-weave.yml", "review:\n  skeptic:\n    deliberate-mistakes: true\n    test-command: [make]\n");
        _services.Write("tests/RowTests.cs", "class RowTests;");
        _services.ScriptPatch(OneLineAdded);
        CodeFingerprint code = await _services.Get<ICodeFingerprinter>().ReadAsync(_services.Root, TestContext.Current.CancellationToken);
        TestProof proof = new(code.Id, "make", 2, _services.Time.GetUtcNow())
        {
            Mistakes = madeSince is null ? null : new MistakeProof(madeSince, new MistakeResult(3, 0, [new DeliberateMistake(1, "src/Contracts/Rows.cs", 2, "`<` became `<=`", "a < b")], []))
        };
        _services.Write(".kyber-weave/cache/test-proof.json", JsonSerializer.Serialize(proof));

        string output = Run().Output;

        Assert.Contains(note, output, StringComparison.Ordinal);
        Assert.Contains($"{minors} minor", output, StringComparison.Ordinal);
    }

    /// <summary>Saves the receipt of a run on exactly this code, the way the command does.</summary>
    private void WriteReceipt()
    {
        _services.Processes.Script("make", new ProcessRunResult(0, "  total: 2\n  failed: 0\n", false));
        ReviewCommandResult saved = _services.Get<ITestProofService>()
            .RunAsync(new TestProofRequest(_services.Root, null, []), TestContext.Current.CancellationToken)
            .GetAwaiter().GetResult();
        Assert.Equal(0, saved.ExitCode);
    }

    private CapturedConsoleExecution<int> Run(params string[] options) =>
        _services.Run(CommandAppFixture.ReviewSkeptic(_services.Register, _services.Ansi), ["review", "skeptic", "check", _services.Root, .. options]);
}
