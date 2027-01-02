using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Skeptic;

/// <summary>The tests decide about a mistake that a worker named, and everything else stays as the worker said.</summary>
public sealed class AskedMistakesTests : IReviewChangeReader, IDeliberateMistakeRunner, IDisposable
{
    private static readonly SkepticFinding Noticed = Gap("src/A.cs:3", "`a < 3` => `a <= 3`");
    private static readonly SkepticFinding Unnoticed = Gap("src/A.cs:4", "`Save();` => nothing. No test looks");
    private static readonly SkepticFinding Undecided = Gap("src/A.cs:5-6", "`b` -> `c`");

    private static readonly SkepticFinding[] NothingToTry =
    [
        Gap("src/A.cs:7", "no test reaches it"),
        Gap("src/A.cs", "`a` => `b`"),
        Gap("tests/ATests.cs:7", "`a` => `b`"),
        new(ReviewFixLevel.Major, SkepticKind.Bug, "src/A.cs:9", "a bug") { Proof = "`a` => `b`" }
    ];

    private readonly InMemoryReviewServices _services = new();
    private IReadOnlyList<AskedMistake> _asked = [];
    private ReviewedChange _change = new("base123", []);

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task ANoticedMistakeDropsTheReportAndAnUnnoticedOneProvesIt()
    {
        SkepticReviewState state = State() with { Findings = [Noticed, .. NothingToTry], Opinions = [Unnoticed, Undecided], Notes = ["same"] };

        SkepticReviewState after = await TryAsync(state);

        Assert.Equal(
            [new AskedMistake("src/A.cs", 3, "a < 3", "a <= 3"), new AskedMistake("src/A.cs", 4, "Save();", string.Empty), new AskedMistake("src/A.cs", 5, "b", "c")],
            _asked);
        Assert.Equal("`src/A.cs:3`: a gap. `a < 3` became `a <= 3` in a copy, and a unit test failed", Assert.Single(after.Dropped));
        Assert.Equal("`Save();` was left out in a copy, and no unit test failed", Assert.Single(after.Findings, one => one.Place == "src/A.cs:4").Proof);
        Assert.Equal(NothingToTry.Length + 1, after.Findings.Count);
        Assert.Equal([Undecided], after.Opinions);
        Assert.Equal(["same", "1 of the 3 mistakes that the workers named could not be tried on the tests, so nothing decided about them."], after.Notes);
        Assert.Contains("3× `try a named mistake on the tests` (1 without an answer)", _services.Get<SkepticToolLog>().Describe(Work), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, true, "never runs code from someone else")]
    [InlineData(false, false, "turn deliberate mistakes off")]
    public async Task WithoutPermissionToRunTheTestsNothingIsTried(bool isPullRequest, bool mistakes, string says)
    {
        SkepticReviewState state = State(isPullRequest, mistakes) with { Findings = [Noticed] };

        SkepticReviewState after = await TryAsync(state);

        Assert.Empty(_asked);
        Assert.Equal([Noticed], after.Findings);
        Assert.Contains(says, Assert.Single(after.Notes), StringComparison.Ordinal);
    }

    /// <summary>"Old" can be read as the code before the change. Then the mistake is to go back to it.</summary>
    [Theory]
    [InlineData("`n = null,` => `n = a && !b,`", "n = a && !b,", "n = null,")]
    [InlineData("`n = a && !b,` => `n = null,`", "n = a && !b,", "n = null,")]
    [InlineData("`n = null,` => `n = 5,`", "n = null,", "n = 5,")]
    public async Task AMistakeIsMadeInTheCodeAsItIsNow(string proof, string now, string mistake)
    {
        _change = new("base123", [new ReviewChangedFile("src/A.cs", null, ReviewChangeKind.Modified, [new ReviewChangeHunk(4, 4, ["    n = null,"], ["    n = a && !b,"])])]);

        SkepticReviewState after = await TryAsync(State() with { Findings = [Gap("src/A.cs:4", proof)] });

        Assert.Equal([new AskedMistake("src/A.cs", 4, now, mistake)], _asked);
        Assert.Contains($"`{now}` became `{mistake}` in a copy", Assert.Single(after.Dropped), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutANamedMistakeTheReviewStaysAsItWas()
    {
        SkepticReviewState state = State() with { Findings = NothingToTry };

        Assert.Same(state, await TryAsync(state));
    }

    Task<ReviewedChange> IReviewChangeReader.ReadAsync(string root, string baseRef, CancellationToken cancellationToken) =>
        Task.FromResult(_change);

    Task<string?> IReviewChangeReader.ReadAtAsync(string root, string commit, string path, CancellationToken cancellationToken) => throw new NotSupportedException();

    Task<MistakeResult> IDeliberateMistakeRunner.RunAskedAsync(
        string root, IReadOnlyList<string> files, ReviewedChange change, IReadOnlyList<AskedMistake> asked, ReviewSkeptic settings, CancellationToken cancellationToken)
    {
        _asked = asked;
        return Task.FromResult(new MistakeResult(2, 0, [new DeliberateMistake(2, "src/A.cs", 4, "left out", "Save();")], ["same"]) { Noticed = [1] });
    }

    Task<MistakeResult> IDeliberateMistakeRunner.RunAsync(
        string root, IReadOnlyList<string> files, ReviewedChange change, IReadOnlyList<LineRange> untested, ReviewSkeptic settings, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    private string Work => Path.Combine(_services.Root, UserStatePaths.SkepticReviewsRelativeDirectory, "20260101-000000000");

    private static SkepticFinding Gap(string place, string proof) => new(ReviewFixLevel.Minor, SkepticKind.Tests, place, "a gap") { Proof = proof };

    private SkepticReviewState State(bool isPullRequest = false, bool mistakes = true) => new(
        _services.Root,
        new SkepticRequest(_services.Root, null, null, isPullRequest),
        "code",
        new ReviewSkeptic { DeliberateMistakes = mistakes },
        SkepticStage.Settling,
        [])
    {
        BaseCommit = "base123"
    };

    private Task<SkepticReviewState> TryAsync(SkepticReviewState state)
    {
        SkepticToolLog log = _services.Get<SkepticToolLog>();
        _ = log.TryOpen(Work);
        return new AskedMistakes(this, this, log).TryAsync(Work, state, [], TestContext.Current.CancellationToken);
    }
}
