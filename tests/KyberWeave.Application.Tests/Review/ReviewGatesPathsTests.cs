using KyberWeave.Core.Review;
using Xunit;

namespace KyberWeave.Application.Tests.Review;

public sealed class ReviewGatesPathsTests
{
    [Fact]
    public void CommaSeparatedSegmentsExpandToSeveralPaths()
    {
        IReadOnlyList<string> paths = ReviewGatesPaths.Parse(["src/A.cs,tests/ATests.cs"]);

        Assert.Equal(["src/A.cs", "tests/ATests.cs"], paths);
    }

    [Fact]
    public void RepeatedValuesAndCommasDedupeInFirstSeenOrder()
    {
        IReadOnlyList<string> paths = ReviewGatesPaths.Parse(["src/A.cs", "src/B.cs,src/A.cs"]);

        Assert.Equal(["src/A.cs", "src/B.cs"], paths);
    }

    [Fact]
    public void AnEmptyCommaSegmentIsRefused()
    {
        List<string> refusals = [];
        IReadOnlyList<string> paths = ReviewGatesPaths.Parse(["src/a.cs,,notes/todo.md"], refusals);

        Assert.Equal(["src/a.cs", "notes/todo.md"], paths);
        Assert.Single(refusals);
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
