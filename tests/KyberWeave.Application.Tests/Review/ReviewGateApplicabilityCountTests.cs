using KyberWeave.Core.Configuration;
using KyberWeave.Core.Review;
using Xunit;

namespace KyberWeave.Application.Tests.Review;

public sealed class ReviewGateApplicabilityCountTests
{
    [Fact]
    public void CountWouldExecuteExcludesGatesWhoseAppliesWhenDoesNotMatch()
    {
        ReviewGate gate = new(
            "dash-gate",
            ["git", "--version"],
            AppliesWhen: new ReviewGateAppliesWhen(["dash/**"]));

        int count = ReviewGateApplicability.CountWouldExecute([gate], ["src/A.cs"]);

        Assert.Equal(0, count);
    }

    [Fact]
    public void CountWouldExecuteIncludesAMatchingGate()
    {
        ReviewGate gate = new(
            "dash-gate",
            ["git", "--version"],
            AppliesWhen: new ReviewGateAppliesWhen(["dash/**"]));

        int count = ReviewGateApplicability.CountWouldExecute([gate], ["dash/x.ts"]);

        Assert.Equal(1, count);
    }
}
