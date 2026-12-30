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

    [Fact]
    public void TheReviewLineNamesAnAdvisoryFailureInsteadOfCountingItAsPassed()
    {
        KyberWeave.Core.Docs.Delivery.ReviewEvidence review = new(
            1,
            new ReviewOutcome(ReviewVerdict.Approve, RiskGrade.Low, [], [], []),
            [new GateResult("build", true, 0, "ok"), new GateResult("slop-scan", false, 1, "2 findings")]);

        Assert.Equal(
            "Review: approved after 1 round; its blocking checks passed; advisory findings: slop-scan; no open findings.",
            RunEvidence.SummarizeReview(review).Line);
    }

    [Theory]
    [InlineData(true, GateOutcome.Completed, "no blocking check ran")]
    [InlineData(false, GateOutcome.NotStarted, "no blocking check failed")]
    public void ABlockingCheckThatDidNotRunIsNeverReportedAsPassed(bool skipped, GateOutcome outcome, string expected)
    {
        GateResult blocking = skipped
            ? new GateResult("build", true, 0, "skipped", NotApplicableReason: "no files")
            : new GateResult("build", true, -1, "not started", Outcome: outcome);
        GateReport report = new(GateReport.CurrentSchema, [blocking, new GateResult("slop-scan", false, 1, "2 findings")]);

        Assert.Contains($"1 task, {expected} (", RunEvidence.SummarizeTaskGates([report]).Line, StringComparison.Ordinal);
    }

    [Fact]
    public void ACheckThatDidNotStartIsNotReportedAsPassedWithoutAdviceEither()
    {
        GateReport report = new(
            GateReport.CurrentSchema, [new GateResult("build", true, -1, "not started", Outcome: GateOutcome.NotStarted)]);

        Assert.Equal("Checks per task: 1 task, none failed (build).", RunEvidence.SummarizeTaskGates([report]).Line);
    }

    [Fact]
    public void TheReviewLineDoesNotClaimASkippedBlockingCheckPassed()
    {
        KyberWeave.Core.Docs.Delivery.ReviewEvidence review = new(
            1,
            new ReviewOutcome(ReviewVerdict.Approve, RiskGrade.Low, [], [], []),
            [new GateResult("build", true, 0, "skipped", NotApplicableReason: "no files"), new GateResult("slop-scan", false, 1, "2 findings")]);

        Assert.Equal(
            "Review: approved after 1 round; no blocking check ran; advisory findings: slop-scan; no open findings.",
            RunEvidence.SummarizeReview(review).Line);
    }

    [Fact]
    public void TheReviewLineNamesAdviceBesideAFailedBlockingCheck()
    {
        KyberWeave.Core.Docs.Delivery.ReviewEvidence review = new(
            1,
            new ReviewOutcome(ReviewVerdict.RequestChanges, RiskGrade.Low, [], [], []),
            [new GateResult("build", true, 1, "failed"), new GateResult("slop-scan", false, 1, "2 findings")]);

        Assert.Equal(
            "Review: changes still requested after 1 round; 1 of its 2 checks failed; advisory findings: slop-scan; no open findings.",
            RunEvidence.SummarizeReview(review).Line);
    }
}
