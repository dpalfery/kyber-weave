using KyberWeave.Core.Configuration;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.Docs.Closeout;
using KyberWeave.Core.Docs.Delivery;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Application.Tests.Docs.Delivery;

/// <summary>
/// What delivery says when no review evidence was recorded depends on whether the review council ran: with it off,
/// the pull request's own reviewers are the review and the description says so.
/// </summary>
public sealed class RunDeliveryEvidenceCouncilTests
{
    private const string NoReviewRecorded = "No code review result was recorded for this branch.";

    private const string CouncilOff =
        "The review council is off (`review.council.enabled: false`), so the pull request's own reviewers are the code review.";

    [Fact]
    public async Task WithTheCouncilOffAndNoReviewEvidence_TheDescriptionSaysThePullRequestReviewersAreTheReview()
    {
        List<string> notVerified = await DeliverAsync(councilEnabled: false);

        Assert.Contains(CouncilOff, notVerified);
        Assert.DoesNotContain(NoReviewRecorded, notVerified);
    }

    [Fact]
    public async Task WithTheCouncilOnAndNoReviewEvidence_TheDescriptionStillSaysNoReviewWasRecorded()
    {
        List<string> notVerified = await DeliverAsync(councilEnabled: true);

        Assert.Contains(NoReviewRecorded, notVerified);
        Assert.DoesNotContain(CouncilOff, notVerified);
    }

    private static async Task<List<string>> DeliverAsync(bool councilEnabled)
    {
        InMemoryFileSystem disk = new();
        InMemoryRepositoryFileStore store = new(disk);
        KyberWeaveConfig config = new()
        {
            Arbiter = KyberWeaveConfigDefaults.Product.Arbiter,
            Review = new ReviewConfig { CouncilEnabled = councilEnabled }
        };
        RunDeliveryEvidence evidence = new(
            "/kw/work/repo",
            config,
            "/kw/home",
            new ActivePlanFiles("/kw/work/repo", config, store, null!),
            store,
            null!,
            TimeProvider.System,
            (_, _) => throw new NotSupportedException("No scratch folder exists, so delivery never runs git here."));

        List<string> validation = [];
        List<string> notVerified = [];
        await evidence.CollectValidationAsync(
            validation,
            notVerified,
            "claude/fix/x",
            "abc123",
            new DiagnosticReport(),
            CancellationToken.None);

        return notVerified;
    }
}
