using KyberWeave.Core.Review;
using Xunit;

namespace KyberWeave.Application.Tests.Review;

public sealed class ReviewGateReportingWithoutGateIdsTests
{
    [Fact]
    public void WithoutGateIdsKeepsUnrelatedResults()
    {
        GateReport existing = new(
            GateReport.CurrentSchema,
            [
                new GateResult("csharp-lint", true, 0, "ok"),
                new GateResult("markdown-lint", true, 0, "ok"),
            ]);

        GateReport stripped = ReviewGateReporting.WithoutGateIds(existing, ["markdown-lint"]);

        Assert.Equal(["csharp-lint"], stripped.Gates.Select(gate => gate.Id));
    }

    [Fact]
    public void WithoutGateIdsStripsOnlyNamedIdsInAPartialRecheck()
    {
        GateReport existing = new(
            GateReport.CurrentSchema,
            [
                new GateResult("a", true, 0, "ok"),
                new GateResult("b", true, 0, "ok"),
                new GateResult("c", true, 0, "ok"),
            ]);

        GateReport stripped = ReviewGateReporting.WithoutGateIds(existing, ["a", "b"]);

        Assert.Equal(["c"], stripped.Gates.Select(gate => gate.Id));
    }

    [Fact]
    public void WithoutGateIdsRemovesEveryRequestedId()
    {
        GateReport existing = new(
            GateReport.CurrentSchema,
            [
                new GateResult("a", true, 0, "ok"),
                new GateResult("b", true, 0, "ok"),
            ]);

        GateReport stripped = ReviewGateReporting.WithoutGateIds(existing, ["a", "b"]);

        Assert.Empty(stripped.Gates);
    }
}
