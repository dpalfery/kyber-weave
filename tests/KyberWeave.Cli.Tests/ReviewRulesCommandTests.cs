using KyberWeave.Domain.Processes;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Cli.Tests;

/// <summary><c>review rules</c> blames a change only for what it adds, and never passes when it could not check.</summary>
public sealed class ReviewRulesCommandTests : IDisposable
{
    private const string OnlyInterfaces =
        """{ "rules": [{ "id": "only-interfaces", "why": "Contracts hold interfaces", "in": ["src/Contracts/**"], "typesAllowed": ["interface"] }] }""";

    private const string OneLineAdded =
        """
        diff --git a/src/Contracts/Rows.cs b/src/Contracts/Rows.cs
        --- a/src/Contracts/Rows.cs
        +++ b/src/Contracts/Rows.cs
        @@ -1,0 +2 @@
        +record New;
        """;

    private readonly InMemoryReviewServices _services = new();

    public void Dispose() => _services.Dispose();

    [Fact]
    public void OnlyTheBreachTheChangeAddsFailsTheRun()
    {
        _services.Write(".kyber-weave/review-rules.json", OnlyInterfaces);
        _services.Write("src/Contracts/Rows.cs", "record Old;\nrecord New;");
        _services.ScriptPatch(OneLineAdded);

        CapturedConsoleExecution<int> run = Run();

        Assert.Equal(1, run.Result);
        Assert.Contains("src/Contracts/Rows.cs:2: `New`", run.Output, StringComparison.Ordinal);
        Assert.Contains("KW-REVIEW-074", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("`Old`", run.Output, StringComparison.Ordinal);
        Assert.Contains("metric rules: 1\nmetric files: 1\nmetric breaches: 1\n", run.Output.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.DoesNotContain("has no structure rules", run.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--all")]
    [InlineData("--all", "--pull-request")]
    public void AllListsOldBreachesTooAndPasses(params string[] options)
    {
        _services.Write(".kyber-weave/review-rules.json", OnlyInterfaces);
        _services.Write("src/Contracts/Rows.cs", "record Old;\nrecord New;");
        _services.ScriptPatch(OneLineAdded);

        _services.WriteAt("base123", ".kyber-weave/review-rules.json", OnlyInterfaces);

        CapturedConsoleExecution<int> run = Run(options);

        Assert.Equal(0, run.Result);
        Assert.Contains("`Old`", run.Output, StringComparison.Ordinal);
        Assert.Contains("`New`", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void AFileNobodyAddedToGitYetIsPartOfTheChange()
    {
        _services.Write(".kyber-weave/review-rules.json", OnlyInterfaces);
        _services.Write("src/Contracts/Made.cs", "record Made;");
        _services.ScriptPatch(string.Empty, "src/Contracts/Made.cs");

        Assert.Contains("`Made`", Run().Output, StringComparison.Ordinal);
    }

    [Fact]
    public void AMoveIntoACoveredFolderIsABreachAndAMoveInsideItIsNot()
    {
        _services.Write(".kyber-weave/review-rules.json", OnlyInterfaces);
        _services.Write("src/Contracts/FromDomain.cs", "record FromDomain;");
        _services.Write("src/Contracts/Inside.cs", "record Inside;");
        _services.ScriptPatch(
            """
            diff --git a/src/Domain/FromDomain.cs b/src/Contracts/FromDomain.cs
            similarity index 100%
            rename from src/Domain/FromDomain.cs
            rename to src/Contracts/FromDomain.cs
            diff --git a/src/Contracts/Before.cs b/src/Contracts/Inside.cs
            similarity index 100%
            rename from src/Contracts/Before.cs
            rename to src/Contracts/Inside.cs
            """);

        CapturedConsoleExecution<int> run = Run();

        Assert.Contains("`FromDomain`", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("`Inside`", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void AReferenceInAProjectFileIsCheckedToo()
    {
        _services.Write(
            ".kyber-weave/review-rules.json",
            """{ "rules": [{ "id": "no-data", "why": "An entry point skips data", "in": ["src/App/**"], "referencesForbidden": ["Data"] }] }""");
        _services.Write("src/App/App.csproj", """<Project><ItemGroup><ProjectReference Include="../Data/Data.csproj" /></ItemGroup></Project>""");
        _services.ScriptPatch(string.Empty, "src/App/App.csproj");

        CapturedConsoleExecution<int> run = Run();

        Assert.Equal(1, run.Result);
        Assert.Contains("src/App/App.csproj:1: `Data`", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void AMisspelledRuleFailsTheRunAndNamesTheField()
    {
        _services.Write(".kyber-weave/review-rules.json", OnlyInterfaces.Replace("typesAllowed", "typesAlowed", StringComparison.Ordinal));
        _services.ScriptPatch(string.Empty);

        CapturedConsoleExecution<int> run = Run();

        Assert.Equal(1, run.Result);
        Assert.Contains("KW-REVIEW-075", run.Output, StringComparison.Ordinal);
        Assert.Contains("typesAlowed", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void APullRequestIsJudgedByTheRulesOfItsBaseBranchAndItsEditOfThemIsSaid()
    {
        _services.Write(".kyber-weave/review-rules.json", """{ "rules": [] }""");
        _services.Write("src/Contracts/Rows.cs", "record Old;\nrecord New;");
        _services.ScriptPatch(
            $$"""
            {{OneLineAdded}}
            diff --git a/.kyber-weave/review-rules.json b/.kyber-weave/review-rules.json
            --- a/.kyber-weave/review-rules.json
            +++ b/.kyber-weave/review-rules.json
            @@ -1 +1 @@
            -{ }
            +{ "rules": [] }
            """);
        _services.WriteAt("base123", ".kyber-weave/review-rules.json", OnlyInterfaces);

        CapturedConsoleExecution<int> run = Run("--pull-request");

        Assert.Equal(1, run.Result);
        Assert.Contains("`New`", run.Output, StringComparison.Ordinal);
        Assert.Contains("KW-REVIEW-069", run.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, 0, "INFO KW-REVIEW-074")]
    [InlineData(true, 1, "ERROR KW-REVIEW-074")]
    public void ANewRuleFromTheGuidanceIsANoteUntilItsFileIsCommitted(bool isCommitted, int exitCode, string shown)
    {
        string generated = $$"""{ "sources": { "REVIEW.md": "x" }, "judgment": [], {{OnlyInterfaces.TrimStart('{', ' ').Replace("\"why\"", "\"from\": [{ \"quote\": \"q\", \"file\": \"REVIEW.md\" }], \"why\"", StringComparison.Ordinal)}}""";
        _services.Write("REVIEW.md", "q");
        _services.Write(".kyber-weave/review-rules.generated.json", generated);
        _services.Write("src/Contracts/Rows.cs", "record Old;\nrecord New;");
        _services.ScriptPatch(OneLineAdded);

        if (isCommitted)
            _services.WriteAt("HEAD", ".kyber-weave/review-rules.generated.json", generated);

        CapturedConsoleExecution<int> run = Run();

        Assert.Equal(exitCode, run.Result);
        Assert.Contains(shown, run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void AnotherConfigurationFileSaysWhereTheGuidanceIs()
    {
        _services.Write("team/style.md", "Be quiet.");
        _services.Write("other.yml", "review:\n  skeptic:\n    rule-sources: [team, nowhere]\n");
        _services.ScriptPatch(string.Empty);

        CapturedConsoleExecution<int> run = Run("--config", Path.Combine(_services.Root, "other.yml"));

        Assert.Equal(0, run.Result);
        Assert.Contains("names 'nowhere', and no file is there", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void AProjectWithoutRulesPassesAndSaysWhereTheyGo()
    {
        _services.ScriptPatch(string.Empty);

        CapturedConsoleExecution<int> run = Run();

        Assert.Equal(0, run.Result);
        Assert.Contains(".kyber-weave/review-rules.json", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void AChangeGitCannotReadFailsTheRun()
    {
        _services.Write(".kyber-weave/review-rules.json", OnlyInterfaces);
        _ = _services.Processes.Script(
            "git", new ProcessRunResult(128, "fatal: no such ref", false), "merge-base", "origin/HEAD", "HEAD");

        CapturedConsoleExecution<int> run = Run();

        Assert.Equal(1, run.Result);
        Assert.Contains("KW-REVIEW-070", run.Output, StringComparison.Ordinal);
    }

    private CapturedConsoleExecution<int> Run(params string[] options) =>
        _services.Run(
            CommandAppFixture.ReviewRules(_services.Register, _services.Ansi),
            ["review", "rules", _services.Root, "--format", "lines", .. options]);
}
