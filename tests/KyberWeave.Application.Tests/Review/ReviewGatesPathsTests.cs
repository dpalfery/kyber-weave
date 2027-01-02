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

    [Fact]
    public void AnEmptyCommaSegmentIsRefused()
    {
        List<string> refusals = [];
        ReviewGatesPaths.Parse(["src/a.cs,,notes/todo.md"], refusals);

        Assert.Single(refusals);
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
