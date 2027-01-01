using KyberWeave.Contracts.Host;
using KyberWeave.Contracts.Services;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Rules;

/// <summary>The rules made from the review guidance: made again only when it changed, and never from a made-up sentence.</summary>
public sealed class GuidanceRuleTests : IDisposable
{
    private const string Guidance = "# Review guidance\n\n- Contracts hold\n  only interfaces.\n- Names are clear.\n";

    private const string Answer =
        """
        ```json
        { "rules": [{ "id": "contracts", "why": "Contracts hold interfaces", "quote": "Contracts hold only interfaces.",
                      "in": ["src/Contracts/**"], "typesAllowed": ["interface"] }],
          "judgment": [{ "quote": "Names are clear.", "reason": "taste" }] }
        ```
        """;

    private readonly InMemoryReviewServices _services = new();

    public GuidanceRuleTests()
    {
        _services.Write("src/Contracts/Orders/IOrders.cs", "interface IOrders;");
        _services.ScriptPatch(string.Empty);
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task AnUnchangedGuidanceKeepsItsRulesAndAnEditAsksForNewOnes()
    {
        _services.Write("REVIEW.md", Guidance);
        Assert.True((await LoadAsync()).IsOutOfDate);

        Assert.Null(Maker.Accept(_services.Root, Answer));
        ReviewRuleSet saved = await LoadAsync();
        Assert.False(saved.IsOutOfDate);
        Assert.Equal("contracts", Assert.Single(saved.Rules).Id);
        Assert.Equal("Names are clear.", Assert.Single(saved.Judgment).Quote);

        _services.Write("REVIEW.md", Guidance.ReplaceLineEndings("\r\n"));
        Assert.False((await LoadAsync()).IsOutOfDate);

        _services.Write("REVIEW.md", Guidance + "- One more.\n");
        Assert.True((await LoadAsync()).IsOutOfDate);
    }

    [Theory]
    [InlineData("Contracts hold only interfaces.", "Contracts hold no classes.", "not in the guidance")]
    [InlineData("typesAllowed", "typesAlowed", "typesAlowed")]
    [InlineData("\"quote\": \"Contracts hold only interfaces.\",", "", "does not quote")]
    public void AnAnswerThatDoesNotCheckOutChangesNothing(string from, string to, string reason)
    {
        _services.Write("REVIEW.md", Guidance);

        string? problem = Maker.Accept(_services.Root, Answer.Replace(from, to, StringComparison.Ordinal));

        Assert.Contains(reason, problem, StringComparison.Ordinal);
        Assert.False(_services.Files.FileExists(Path.Combine(_services.Root, ReviewRuleSet.GeneratedFile)));
    }

    [Fact]
    public async Task ARuleCountsOnceItsFileIsCommitted()
    {
        _services.Write("REVIEW.md", Guidance);
        Assert.Null(Maker.Accept(_services.Root, Answer));
        Assert.Contains("contracts", (await LoadAsync()).Unconfirmed);

        _services.WriteAt("HEAD", ReviewRuleSet.GeneratedFile, _services.Files.ReadAllText(Path.Combine(_services.Root, ReviewRuleSet.GeneratedFile)));
        Assert.Empty((await LoadAsync()).Unconfirmed);
    }

    [Fact]
    public async Task AWrittenRuleWinsOverAGeneratedOneWithItsName()
    {
        _services.Write("REVIEW.md", Guidance);
        _services.Write(ReviewRuleSet.WrittenFile, """{ "rules": [{ "id": "contracts", "why": "Mine", "in": ["a/**"], "typesAllowed": ["enum"] }] }""");
        Assert.Null(Maker.Accept(_services.Root, Answer));

        Assert.Equal("Mine", Assert.Single((await LoadAsync()).Rules).Why);
    }

    [Fact]
    public async Task TheAssignmentHoldsTheGuidanceTheFieldsAndTheFolders()
    {
        _services.Write("REVIEW.md", Guidance);
        _services.Write("AGENTS.md", "Tests live in tests/.");
        _services.Write(ReviewRuleSet.WrittenFile, """{ "rules": [{ "id": "mine" }] }""");
        _services.Write("src/Contracts/Orders/notes.md", "no code");
        _services.Write("Program.cs", "class Program;");

        string? assignment = await Maker.AssignmentAsync(_services.Root, TestContext.Current.CancellationToken);

        Assert.Contains("Names are clear.", assignment, StringComparison.Ordinal);
        Assert.Contains("usesForbidden", assignment, StringComparison.Ordinal);
        Assert.Contains("# The folders with code\n\n- `src/Contracts/Orders` (1 code files)\n\n---", assignment, StringComparison.Ordinal);
        Assert.Contains("\"id\": \"mine\"", assignment, StringComparison.Ordinal);
        Assert.Contains("Tests live in tests/.", assignment, StringComparison.Ordinal);
        Assert.StartsWith(_services.Get<IEmbeddedResources>().ReadAllText("Skeptic.rules.md").Trim(), assignment, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProjectWithoutGuidanceAsksForNothing()
    {

        Assert.Null(await Maker.AssignmentAsync(_services.Root, TestContext.Current.CancellationToken));
        Assert.False((await LoadAsync()).IsOutOfDate);
    }

    private IGuidanceRuleMaker Maker => _services.Get<IGuidanceRuleMaker>();

    private Task<ReviewRuleSet> LoadAsync() =>
        _services.Get<IReviewRuleSource>().LoadAsync(_services.Root, null, TestContext.Current.CancellationToken);
}
