using KyberWeave.Core.Review;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>When the review loop goes on, ends clean, or is stopped by a cap.</summary>
public sealed class ReviewLoopTests
{
    [Theory]
    [InlineData(new int[0])]
    [InlineData(new[] { 0 })]
    [InlineData(new[] { 3, 2, 1, 0 })]
    public void NothingLeftToFixEndsTheLoopClean(int[] counts) =>
        Assert.Equal(ReviewLoopState.Clean, ReviewLoop.Decide(counts));

    [Theory]
    [InlineData(new[] { 2 })]
    [InlineData(new[] { 3, 2 })]
    [InlineData(new[] { 3, 3 })]
    [InlineData(new[] { 3, 3, 3 })]
    [InlineData(new[] { 3, 2, 1 })]
    [InlineData(new[] { 3, 2, 1, 1 })]
    [InlineData(new[] { 4, 3, 3, 2 })]
    public void ARunningLoopContinuesAndThreeFixRoundsAreReachable(int[] counts) =>
        Assert.Equal(ReviewLoopState.Continue, ReviewLoop.Decide(counts));

    [Theory]
    [InlineData(new[] { 1, 1, 1, 1 })]
    [InlineData(new[] { 3, 3, 4, 5 })]
    [InlineData(new[] { 2, 5, 5, 6 })]
    public void ThreeCyclesInARowWithoutADropStopTheLoop(int[] counts) =>
        Assert.Equal(ReviewLoopState.NoProgress, ReviewLoop.Decide(counts));

    [Fact]
    public void TheFifthCycleWithFindingsLeftStopsTheLoop() =>
        Assert.Equal(ReviewLoopState.CycleCap, ReviewLoop.Decide([5, 4, 3, 2, 1]));

    [Fact]
    public void ACleanFifthCycleIsStillClean() =>
        Assert.Equal(ReviewLoopState.Clean, ReviewLoop.Decide([5, 4, 3, 2, 0]));

    /// <summary>
    /// An unknown count proves nothing about the cycle before or after it, so a null anywhere in the
    /// last four counts breaks the no-progress run instead of letting equal measured counts halt the loop.
    /// </summary>
    [Theory]
    [MemberData(nameof(UnknownCountInLastFour))]
    public void AnUnknownCountInTheLastFourNeverStopsTheLoopForNoProgress(int?[] counts) =>
        Assert.Equal(ReviewLoopState.Continue, ReviewLoop.Decide(counts));

    /// <summary>An unknown cycle still occupies a slot, so four priors plus the current cycle reach the cap.</summary>
    [Theory]
    [MemberData(nameof(FiveCountsWithAnUnknownCount))]
    public void FourPriorsPlusTheCurrentCycleReachTheCapWithAnUnknownCountPresent(int?[] counts) =>
        Assert.Equal(ReviewLoopState.CycleCap, ReviewLoop.Decide(counts));

    /// <summary>A trailing unknown count is not a measured zero: the loop neither ends clean nor stops for no progress.</summary>
    [Theory]
    [MemberData(nameof(TrailingUnknownCount))]
    public void ATrailingUnknownCountIsNotClean(int?[] counts) =>
        Assert.Equal(ReviewLoopState.Continue, ReviewLoop.Decide(counts));

    public static IEnumerable<object[]> UnknownCountInLastFour =>
    [
        [new int?[] { null, 2, 2, 2 }],
        [new int?[] { 2, null, 2, 2 }],
        [new int?[] { 2, 2, null, 2 }],
        [new int?[] { 2, 2, 2, null }],
        [new int?[] { 5, 5, 5, null }],
    ];

    public static IEnumerable<object[]> FiveCountsWithAnUnknownCount =>
    [
        [new int?[] { null, 1, 1, 1, 1 }],
        [new int?[] { 1, null, 1, 1, 1 }],
        [new int?[] { 1, 1, 1, 1, null }],
    ];

    public static IEnumerable<object[]> TrailingUnknownCount =>
    [
        [new int?[] { null }],
        [new int?[] { 1, null }],
        [new int?[] { 3, 2, 1, null }],
    ];
}
