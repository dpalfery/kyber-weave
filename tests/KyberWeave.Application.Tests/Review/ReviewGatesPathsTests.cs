using KyberWeave.Core.Review;
using Xunit;

namespace KyberWeave.Application.Tests.Review;

public sealed class ReviewGatesPathsTests
{
    [Fact]
    public void CommaSeparatedSegmentsExpandToSeveralPaths()
    {
        List<string> refusals = [];
        IReadOnlyList<string> paths = ReviewGatesPaths.Parse(["src/A.cs,tests/ATests.cs"], refusals);

        Assert.Empty(refusals);
        Assert.Equal(["src/A.cs", "tests/ATests.cs"], paths);
    }

    [Fact]
    public void RepeatedValuesAndCommasDedupeInFirstSeenOrder()
    {
        List<string> refusals = [];
        IReadOnlyList<string> paths = ReviewGatesPaths.Parse(["src/A.cs", "src/B.cs,src/A.cs"], refusals);

        Assert.Empty(refusals);
        Assert.Equal(["src/A.cs", "src/B.cs"], paths);
    }

    [Theory]
    [InlineData("src/a.cs,,src/b.cs", "src/a.cs|src/b.cs")]
    [InlineData("src/a.cs, ,src/b.cs", "src/a.cs|src/b.cs")]
    [InlineData(",src/a.cs", "src/a.cs")]
    [InlineData("src/a.cs,", "src/a.cs")]
    public void ACommaWithoutAPathOnBothSidesIsRefused(string value, string kept)
    {
        List<string> refusals = [];

        Assert.Equal(kept.Split('|'), ReviewGatesPaths.Parse([value], refusals));
        Assert.Equal(["--paths has a comma with no path before or after it. Remove the extra comma."], refusals);
    }

    [Fact]
    public void SpacesAroundACommaAreNotPartOfAPath()
    {
        List<string> refusals = [];

        Assert.Equal(["src/a.cs", "src/b.cs"], ReviewGatesPaths.Parse([" src/a.cs , src/b.cs"], refusals));
        Assert.Empty(refusals);
    }

    [Fact]
    public void ParseRequiresARefusalList()
    {
        Assert.Throws<ArgumentNullException>(() => ReviewGatesPaths.Parse(["src/a.cs"], null!));
    }

    [Fact]
    public void AWhitespaceOnlyValueIsRefused()
    {
        List<string> refusals = [];
        IReadOnlyList<string> paths = ReviewGatesPaths.Parse(["   "], refusals);

        Assert.Empty(paths);
        Assert.Single(refusals);
    }
}
