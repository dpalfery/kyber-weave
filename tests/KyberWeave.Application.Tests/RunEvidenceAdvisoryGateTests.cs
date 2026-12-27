using KyberWeave.Core.Docs.Delivery;
using KyberWeave.Core.Review;
using Xunit;

namespace KyberWeave.Application.Tests;

/// <summary>The pull request's check line separates an advisory finding from a failed check.</summary>
public sealed class RunEvidenceAdvisoryGateTests
{
    [Fact]
    public void AnAdvisoryFailureIsNamedAsAdviceAndNotAsAFailure()
    {
        GateReport report = new(
            GateReport.CurrentSchema, [new GateResult("build", true, 0, "ok"), new GateResult("slop-scan", false, 1, "2 findings")]);

        (string? line, IReadOnlyList<string> notVerified) = RunEvidence.SummarizeTaskGates([report]);

        Assert.Equal("Checks per task: 1 task, all blocking checks passed (build, slop-scan); advisory findings: slop-scan.", line);
        Assert.Empty(notVerified);
    }
}
