using KyberWeave.Application.Review;
using KyberWeave.Core;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.Docs.Closeout;
using KyberWeave.Core.Docs.Delivery;
using KyberWeave.Core.Processes;
using KyberWeave.Core.Review;
using KyberWeave.Tests;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Application.Tests.Docs.Delivery;

public sealed class RunDeliveryTaskGateTrustTests
{
    [Fact]
    public async Task ATaskGateReportMarkedRefusedIsExcludedFromValidation()
    {
        using InMemoryReviewServices review = new();
        InMemoryRepositoryFileStore store = new(review.Files);
        string repo = Path.Combine(review.Root, "repo");
        string taskDir = Path.Combine(repo, ScratchLayout.Root, "t1");
        string report = Path.Combine(taskDir, ScratchLayout.TaskGateFileName);
        review.Files.CreateDirectory(taskDir);
        review.Files.WriteAllText(
            report,
            ReviewJson.Write(new GateReport(
                GateReport.CurrentSchema,
                [new GateResult("probe", true, 0, "ok")])));
        _ = GateReportTrust.TryRecordExplicitScopeRefusal(
            review.Files,
            review.Paths,
            review.Environment,
            report,
            InvalidatedGates.Of(["probe"]));

        RunDeliveryEvidence evidence = new(
            repo,
            KyberWeaveConfigDefaults.Product,
            Path.Combine(review.Files.Root, "home"),
            new ActivePlanFiles(repo, KyberWeaveConfigDefaults.Product, store, review.Processes),
            store,
            review.Paths,
            review.Cycles,
            TimeProvider.System,
            (_, _) => Task.FromResult(new ProcessResult(0, "base\n", string.Empty)));

        List<string> validation = [];
        List<string> notVerified = [];
        await evidence.CollectValidationAsync(
            validation,
            notVerified,
            "branch",
            "base",
            new DiagnosticReport(),
            CancellationToken.None);

        Assert.Empty(validation);
        Assert.Contains(
            notVerified,
            line => line.Contains("explicit-scope refusal", StringComparison.Ordinal));
    }
}
