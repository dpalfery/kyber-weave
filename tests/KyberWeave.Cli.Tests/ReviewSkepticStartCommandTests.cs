using KyberWeave.Contracts.Services;
using KyberWeave.Domain.Review.Skeptic;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Cli.Tests;

/// <summary><c>review skeptic start</c> and <c>next</c> pass what they are given to the review, and print what it hands back.</summary>
public sealed class ReviewSkepticStartCommandTests : IDisposable
{
    private const string Patch =
        """
        diff --git a/src/Rows.cs b/src/Rows.cs
        --- a/src/Rows.cs
        +++ b/src/Rows.cs
        @@ -1,0 +2,1 @@
        +record New;
        """;

    private readonly InMemoryReviewServices _services = new();

    public ReviewSkepticStartCommandTests()
    {
        _services.Write("src/Rows.cs", "record Old;\nrecord New;\n");
        _services.ScriptPatch(Patch);
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public void StartPrintsALineForEachWorkerAndTheNextCommand()
    {
        CapturedConsoleExecution<int> run = Run("start", _services.Root, "--intent", "Add a second row.");

        Assert.Equal(0, run.Result);
        Assert.Contains("start: promises | Your assignment: ", run.Output, StringComparison.Ordinal);
        Assert.Contains("start: code1 | Your assignment: ", run.Output, StringComparison.Ordinal);
        Assert.Contains("then: kyber-weave review skeptic next \"", run.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData]
    [InlineData("--intent", "Add a second row.", "--no-intent")]
    public void StartNeedsAnIntentOrTheWordThatThereIsNone(params string[] options)
    {
        CapturedConsoleExecution<int> run = Run(["start", _services.Root, .. options]);

        Assert.Equal(1, run.Result);
        Assert.StartsWith("STATUS: BLOCKED — KW-REVIEW-072", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void NextRefusesAFolderThatIsNotThere()
    {
        CapturedConsoleExecution<int> run = Run("next", "nowhere");

        Assert.NotEqual(0, run.Result);
        Assert.Contains("kyber-weave review skeptic next: error: ", run.Output, StringComparison.Ordinal);
        Assert.Contains("nowhere' is not a directory", run.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "No review was counted on this machine yet.")]
    [InlineData(true, "- `code_list_ways_out_of_method`: never used")]
    public async Task ToolsSaysWhatTheWorkersOfTheReviewsUsed(bool hasReview, string says)
    {
        if (hasReview)
        {
            _ = await _services.Get<ISkepticReviewService>().StartAsync(
                new SkepticStartRequest(new SkepticRequest(_services.Root, null, null, false), "Add a second row.", false), TestContext.Current.CancellationToken);
        }

        CapturedConsoleExecution<int> run = Run("tools");

        Assert.Equal(0, run.Result);
        Assert.Contains(says, run.Output, StringComparison.Ordinal);
    }

    private CapturedConsoleExecution<int> Run(params string[] arguments) =>
        _services.Run(CommandAppFixture.ReviewSkeptic(_services.Register, _services.Ansi), ["review", "skeptic", .. arguments]);
}
