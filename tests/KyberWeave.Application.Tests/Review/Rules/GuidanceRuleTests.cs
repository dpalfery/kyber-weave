using KyberWeave.Contracts.Host;
using KyberWeave.Contracts.Services;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Rules;

/// <summary>The rules made from what a project wrote down: one for each statement, made again only for a file that changed.</summary>
public sealed class GuidanceRuleTests : IDisposable
{
    private const string Review = "REVIEW.md";
    private const string Standard = "docs/standards/csharp/csharp.rules.md";
    private const string Rule = "docs/rules/layers.md";
    private const string Config = ".kyber-weave/kyber-weave.yml";
    private const string Guidance = "# Review guidance\n\n- Contracts hold\n  only interfaces.\n- Names are clear.\n";
    private const string Contracts = """{ "id": "contracts", "why": "Contracts hold interfaces", "from": [{ "quote": "Contracts hold only interfaces." }], "in": ["src/Contracts/**"], "typesAllowed": ["interface"] }""";

    private readonly InMemoryReviewServices _services = new();

    public GuidanceRuleTests()
    {
        _services.Write(Config, "ontology:\n  docs-root: docs\n");
        _services.Write("src/Contracts/Orders/IOrders.cs", "interface IOrders;");
        _services.Write("src/App/Orders.cs", "class Orders;");
        _services.ScriptPatch(string.Empty);
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task UnchangedGuidanceKeepsItsRulesAndAnEditAsksForNewOnes()
    {
        _services.Write(Review, Guidance);
        Assert.Equal([Review], (await LoadAsync()).Changed);

        Assert.Null(await AcceptAsync($$"""```json{{"\n"}}{ "rules": [{{Contracts}}], "judgment": [{ "quote": "Names are clear.", "reason": "taste" }] }{{"\n"}}```""", Review));
        ReviewRuleSet saved = await LoadAsync();
        Assert.Empty(saved.Changed);
        Assert.Equal("contracts", Assert.Single(saved.Rules).Id);
        Assert.Equal(Review, Assert.Single(saved.Judgment).File);

        _services.Write(Review, Guidance.ReplaceLineEndings("\r\n"));
        Assert.Empty((await LoadAsync()).Changed);

        _services.Write(Review, Guidance + "- One more.\n");
        Assert.Equal([Review], (await LoadAsync()).Changed);
    }

    [Theory]
    [InlineData("Contracts hold only interfaces.", "Contracts hold no classes.", "not in the guidance")]
    [InlineData("typesAllowed", "typesAlowed", "typesAlowed")]
    [InlineData("""{ "quote": "Contracts hold only interfaces." }""", "", "does not quote")]
    [InlineData("src/Contracts/**", "src/Contract/**", "covers no file")]
    public async Task AnAnswerThatDoesNotCheckOutChangesNothing(string from, string to, string reason)
    {
        _services.Write(Review, Guidance);

        string? problem = await AcceptAsync(Rules(Contracts.Replace(from, to, StringComparison.Ordinal)), Review);

        Assert.Contains(reason, problem, StringComparison.Ordinal);
        Assert.False(_services.Files.FileExists(Path.Combine(_services.Root, ReviewRuleSet.GeneratedFile)));
    }

    [Fact]
    public async Task AStatementInThreeFilesIsOneRuleThatNamesThemAll()
    {
        _services.Write(Review, Guidance);
        _services.Write(Standard, "- Contracts hold only interfaces.\n");
        _services.Write(Rule, "No class or record lives in the contracts project.\n");
        string said = Contracts.Replace("""interfaces." }""", """interfaces." }, { "quote": "No class or record lives in the contracts project." }""", StringComparison.Ordinal);

        Assert.Null(await AcceptAsync(Rules(said), Review, Standard, Rule));

        Assert.Equal([Review, Standard, Rule], Assert.Single((await LoadAsync()).Rules).From.Select(origin => origin.File));
    }

    [Fact]
    public async Task TheSameCheckFromAnotherWorkerJoinsTheRuleThatIsThere()
    {
        _services.Write(Review, "No console in the application.\n");
        _services.Write(Standard, "Never write to the console. Orders may.\n");
        Assert.Null(await AcceptAsync(Rules(Forbids("no-console", "No console in the application.", "src/**", "major", "Console.*")), Review));

        string again = Forbids("quiet", "Never write to the console. Orders may.", "src/App/**", "minor", "Console.Write")
            .Replace("\"in\"", "\"except\": [{ \"name\": \"Orders\", \"why\": \"It may\" }], \"in\"", StringComparison.Ordinal);
        Assert.Null(await AcceptAsync(Rules(again), Standard));

        ReviewRule one = Assert.Single((await LoadAsync()).Rules);
        Assert.Equal(("no-console", "major", "Orders"), (one.Id, one.Severity, Assert.Single(one.Except).Name));
        Assert.Equal([Review, Standard], one.From.Select(origin => origin.File));
    }

    [Fact]
    public async Task OnlyWhatNoRuleChecksYetBecomesANewOne()
    {
        _services.Write(Review, "No console in the application.\n");
        _services.Write(Standard, "No console and no clock.\n");
        Assert.Null(await AcceptAsync(Rules(Forbids("resources", "No console in the application.", "src/App/**", "major", "Console.*")), Review));

        Assert.Null(await AcceptAsync(Rules(Forbids("resources", "No console and no clock.", "src/App/**", "major", "Console.Write", "DateTime.Now")), Standard));

        IReadOnlyList<ReviewRule> rules = (await LoadAsync()).Rules;
        Assert.Equal(["resources", "resources-2"], rules.Select(rule => rule.Id));
        Assert.Equal(["DateTime.Now"], rules[1].UsesForbidden);
    }

    [Fact]
    public async Task ARuleThatOverlapsAnotherOnlyInPartLeavesItAsItIs()
    {
        _services.Write(Review, "No files and no console.\n");
        _services.Write(Standard, "No files.\n");
        Assert.Null(await AcceptAsync(Rules(Forbids("both", "No files and no console.", "src/App/**", "major", "File.Exists", "Console.Write")), Review));

        Assert.Null(await AcceptAsync(Rules(Forbids("files", "No files.", "src/**", "minor", "File.*")), Standard));

        IReadOnlyList<ReviewRule> rules = (await LoadAsync()).Rules;
        Assert.Equal(["both", "files"], rules.Select(rule => rule.Id));
        Assert.Equal(["File.Exists", "Console.Write"], rules[0].UsesForbidden);
        Assert.Equal("major", rules[0].Severity);
    }

    [Theory]
    [InlineData("src/**", "critical", "again")]
    [InlineData("src/App/**", "critical", "first,again")]
    [InlineData("src/**", "minor", "first")]
    public async Task AMoreSeriousRuleIsNotLostInALessSeriousOne(string folder, string severity, string left)
    {
        _services.Write(Review, "No console in the application.\n");
        _services.Write(Standard, "No console anywhere.\n");
        Assert.Null(await AcceptAsync(Rules(Forbids("first", "No console in the application.", "src/**", "major", "Console.*")), Review));

        Assert.Null(await AcceptAsync(Rules(Forbids("again", "No console anywhere.", folder, severity, "Console.*")), Standard));

        Assert.Equal(left.Split(','), (await LoadAsync()).Rules.Select(rule => rule.Id).OrderDescending(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ARuleThatStandsInForAPartOfAnotherOneOutlivesItsOwnSentence()
    {
        _services.Write(Review, "No console.\n");
        _services.Write(Standard, "No console and no clock.\n");
        Assert.Null(await AcceptAsync(Rules(Forbids("console", "No console.", "src/**", "major", "Console.*")), Review));
        Assert.Null(await AcceptAsync(Rules(Forbids("both", "No console and no clock.", "src/App/**", "major", "Console.Write", "DateTime.Now")), Standard));

        _services.Files.DeleteFile(Path.Combine(_services.Root, Review));

        Assert.Equal(["console", "both"], (await LoadAsync()).Rules.Select(rule => rule.Id));
    }

    [Fact]
    public async Task AWiderRuleTakesThePlaceOfANarrowOne()
    {
        _services.Write(Review, "No console in the application.\n");
        _services.Write(Standard, "No console anywhere.\n");
        Assert.Null(await AcceptAsync(Rules(Forbids("narrow", "No console in the application.", "src/App/**", "major", "Console.Write")), Review));

        Assert.Null(await AcceptAsync(Rules(Forbids("wide", "No console anywhere.", "src/**", "major", "Console.*")), Standard));

        ReviewRule one = Assert.Single((await LoadAsync()).Rules);
        Assert.Equal("wide", one.Id);
        Assert.Equal(2, one.From.Count);
    }

    [Fact]
    public async Task ARuleAPersonWroteIsNotRepeated()
    {
        _services.Write(ReviewRuleSet.WrittenFile, """{ "rules": [{ "id": "mine", "why": "Mine", "in": ["src/Contracts/**"], "typesAllowed": ["interface"] }] }""");
        _services.Write(Review, Guidance);

        Assert.Null(await AcceptAsync(Rules(Contracts), Review));

        ReviewRuleSet rules = await LoadAsync();
        Assert.Equal("mine", Assert.Single(rules.Rules).Id);
        Assert.Contains("'mine'", Assert.Single(rules.Judgment).Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("contracts", null)]
    [InlineData("nobody", "no such rule")]
    public async Task AWorkerCanNameTheRuleThatAlreadyCoversASentence(string id, string? refused)
    {
        _services.Write(Review, Guidance);
        _services.Write(Standard, "An interface project has no classes.\n");
        Assert.Null(await AcceptAsync(Rules(Contracts), Review));

        string? problem = await AcceptAsync($$"""{ "rules": [], "covered": [{ "id": "{{id}}", "from": [{ "quote": "An interface project has no classes." }] }] }""", Standard);

        Assert.Equal(refused is null, problem is null);
        Assert.Contains(refused ?? string.Empty, problem ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(refused is null ? 2 : 1, Assert.Single((await LoadAsync()).Rules).From.Count);
    }

    [Fact]
    public async Task AFileThatChangedOrIsGoneTakesOnlyItsOwnRulesWithIt()
    {
        _services.Write(Review, Guidance);
        _services.Write(Standard, "Contracts hold only interfaces.\nNo console.\n");
        Assert.Null(await AcceptAsync(Rules(Contracts, Forbids("no-console", "No console.", "src/**", "major", "Console.*")), Review, Standard));

        _services.Write(Standard, "Nothing.\n");
        Assert.Null(await AcceptAsync(Rules(), Standard));
        ReviewRule left = Assert.Single((await LoadAsync()).Rules);
        Assert.Equal(Review, Assert.Single(left.From).File);

        _services.Files.DeleteFile(Path.Combine(_services.Root, Review));
        Assert.Empty((await LoadAsync()).Rules);
    }

    [Fact]
    public async Task ARuleCountsOnceItsFileIsCommittedAndOneMoreSourceDoesNotChangeThat()
    {
        _services.Write(Review, Guidance);
        Assert.Null(await AcceptAsync(Rules(Contracts), Review));
        Assert.Contains("contracts", (await LoadAsync()).Unconfirmed);

        _services.WriteAt("HEAD", ReviewRuleSet.GeneratedFile, _services.Files.ReadAllText(Path.Combine(_services.Root, ReviewRuleSet.GeneratedFile)));
        _services.Write(Standard, "Contracts hold only interfaces.\n");
        Assert.Null(await AcceptAsync(Rules(Contracts), Standard));

        ReviewRuleSet rules = await LoadAsync();
        Assert.Empty(rules.Unconfirmed);
        Assert.Equal(2, Assert.Single(rules.Rules).From.Count);
    }

    [Fact]
    public async Task AWrittenRuleWinsOverAGeneratedOneWithItsName()
    {
        _services.Write(Review, Guidance);
        _services.Write(ReviewRuleSet.WrittenFile, """{ "rules": [{ "id": "contracts", "why": "Mine", "in": ["a/**"], "typesAllowed": ["enum"] }] }""");
        Assert.Null(await AcceptAsync(Rules(Contracts), Review));

        Assert.Equal("Mine", Assert.Single((await LoadAsync()).Rules).Why);
    }

    [Fact]
    public async Task TheUsualPlacesAreTheReviewGuidanceTheStandardsAndTheRules()
    {
        foreach (string path in new[] { Rule, Standard, Review, "docs/standards/README.md", "docs/standards/skills/a/SKILL.md", "docs/standards/csharp/csharp.skills.yml", "docs/plans/a.md" })
            _services.Write(path, $"About {path}.");

        Assert.Equal([Review, Standard, Rule], (await LoadAsync()).Guidance);
    }

    [Fact]
    public async Task AProjectNamesItsOwnPlacesAndHearsOfOneThatIsEmpty()
    {
        _services.Write(Config, "review:\n  skeptic:\n    rule-sources: [team/handbook/, \"!team/handbook/old\", .cursor/rules/*.mdc, team/Typo.md]\n");
        foreach (string path in new[] { Review, Standard, "team/handbook/code/style.md", "team/handbook/old/style.md", "team/handbook/logo.png", ".cursor/rules/a.mdc" })
            _services.Write(path, "Text.");

        ReviewRuleSet rules = await LoadAsync();

        Assert.Equal(["team/handbook/code/style.md", ".cursor/rules/a.mdc"], rules.Guidance);
        Assert.Equal(["team/Typo.md"], rules.WithoutFiles);
    }

    [Fact]
    public async Task GuidanceThatCannotBeReadIsReportedAndKeepsTheRulesMadeFromIt()
    {
        _services.Write(Review, Guidance);
        Assert.Null(await AcceptAsync(Rules(Contracts), Review));
        _services.Files.FailWhen(one => one.Name == "ReadAllText" && one.Path!.EndsWith(Review, StringComparison.Ordinal));

        ReviewRuleSet rules = await LoadAsync();

        Assert.Equal(Review, Assert.Single(rules.Problems).File);
        Assert.Equal("contracts", Assert.Single(rules.Rules).Id);
    }

    [Fact]
    public async Task SomeoneElsesChangeIsHeldAgainstTheGuidanceOfTheBaseBranch()
    {
        _services.Write(Review, Guidance);
        Assert.Null(await AcceptAsync(Rules(Contracts), Review));
        string path = Path.Combine(_services.Root, ReviewRuleSet.GeneratedFile);
        _services.WriteAt("base123", ReviewRuleSet.GeneratedFile, _services.Files.ReadAllText(path));
        _services.WriteAt("base123", Review, Guidance);

        _services.Files.DeleteFile(Path.Combine(_services.Root, Review));
        _services.Files.DeleteFile(path);

        Assert.Equal("contracts", Assert.Single((await LoadAsync("base123")).Rules).Id);
    }

    [Fact]
    public async Task AnAssignmentHoldsTheGuidanceTheFieldsTheFoldersAndTheRulesThereAre()
    {
        _services.Write(Review, Guidance);
        Assert.Null(await AcceptAsync(Rules(Contracts), Review));
        _services.Write(Standard, "Prefer records.");
        _services.Write("AGENTS.md", "Tests live in tests/.");
        _services.Write(ReviewRuleSet.WrittenFile, """{ "rules": [{ "id": "mine" }] }""");
        _services.Write("src/Contracts/Orders/notes.md", "no code");
        _services.Write("Program.cs", "class Program;");

        RuleAssignment one = Assert.Single(await Maker.AssignmentsAsync(_services.Root, null, TestContext.Current.CancellationToken));

        Assert.Equal([Standard], one.Files);
        Assert.StartsWith(_services.Get<IEmbeddedResources>().ReadAllText("Skeptic.rules.md").Trim(), one.Text, StringComparison.Ordinal);
        Assert.Contains("usesForbidden", one.Text, StringComparison.Ordinal);
        Assert.Contains("# The folders with code\n\n- `src/App` (1 code files)\n- `src/Contracts/Orders` (1 code files)\n\n---", one.Text, StringComparison.Ordinal);
        Assert.Contains("\"id\": \"mine\"", one.Text, StringComparison.Ordinal);
        Assert.Contains("Tests live in tests/.", one.Text, StringComparison.Ordinal);
        Assert.Contains($"# Guidance: {Standard}\n\nPrefer records.", one.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Names are clear.", one.Text, StringComparison.Ordinal);
        Assert.InRange(one.Text.IndexOf("\"id\": \"contracts\"", StringComparison.Ordinal), one.Text.IndexOf("# The rules made from other files", StringComparison.Ordinal), one.Text.IndexOf("# The rules made from an earlier text", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LongGuidanceIsSharedOutWithoutCuttingAFile()
    {
        _services.Write(Review, new string('a', 70_000));
        _services.Write(Standard, new string('b', 70_000));
        _services.Write(Rule, new string('c', 30_000));

        IReadOnlyList<RuleAssignment> parts = await Maker.AssignmentsAsync(_services.Root, null, TestContext.Current.CancellationToken);

        Assert.Equal([[Review], [Standard, Rule]], parts.Select(part => part.Files));
    }

    [Fact]
    public async Task AProjectWithoutGuidanceAsksForNothing()
    {
        Assert.Empty(await Maker.AssignmentsAsync(_services.Root, null, TestContext.Current.CancellationToken));
        Assert.Empty((await LoadAsync()).Changed);
    }

    private static string Rules(params string[] rules) => $$"""{ "rules": [{{string.Join(", ", rules)}}] }""";

    private static string Forbids(string id, string quote, string folder, string severity, params string[] uses) =>
        $$"""{ "id": "{{id}}", "why": "Quiet", "from": [{ "quote": "{{quote}}" }], "in": ["{{folder}}"], "severity": "{{severity}}", "usesForbidden": [{{string.Join(", ", uses.Select(use => $"\"{use}\""))}}] }""";

    private IGuidanceRuleMaker Maker => _services.Get<IGuidanceRuleMaker>();

    private Task<string?> AcceptAsync(string answer, params string[] about) =>
        Maker.AcceptAsync(_services.Root, null, about, answer, TestContext.Current.CancellationToken);

    private Task<ReviewRuleSet> LoadAsync(string? commit = null) =>
        _services.Get<IReviewRuleSource>().LoadAsync(_services.Root, commit, null, TestContext.Current.CancellationToken);
}
