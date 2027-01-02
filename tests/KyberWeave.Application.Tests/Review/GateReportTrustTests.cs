using KyberWeave.Application.Review;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.Review;
using KyberWeave.Tests.FileSystem;
using KyberWeave.Tests.Fakes;
using Xunit;

namespace KyberWeave.Application.Tests.Review;

public sealed class GateReportTrustTests
{
    private const string Report = "/repo/out/report.json";

    private readonly InMemoryFileSystem _files;
    private readonly FakePathResolver _paths;
    private readonly FakeProcessEnvironment _environment;

    public GateReportTrustTests()
    {
        _files = new InMemoryFileSystem();
        _paths = new FakePathResolver(_files);
        _environment = new FakeProcessEnvironment("/repo", isFileSystemCaseInsensitive: false);
    }

    [Fact]
    public void ARefusedRetryAfterAFailedRewriteClearsTheSidecarWhenTheReportRewriteSucceeds()
    {
        _files.CreateDirectory("/repo/kw/task-gates");
        const string passing = "/repo/kw/task-gates/t1.pass.json";
        _files.WriteAllText(
            passing,
            ReviewJson.Write(new GateReport(GateReport.CurrentSchema, [new GateResult("probe", true, 0, "ok")])));
        string sidecar = GateReportTrust.SidecarPath(passing);
        int reportWritesSeen = 0;
        _files.FailWhen(
            operation =>
            {
                if (operation.Name != nameof(InMemoryFileSystem.WriteAllText) || operation.Path != passing)
                    return false;

                reportWritesSeen++;
                return reportWritesSeen == 1;
            },
            new IOException("blocked"));

        ReviewGatesService.UpdateOutReportForRefusal(_files, _paths, _environment, passing, [], new DiagnosticReport());

        Assert.True(_files.FileExists(sidecar));
        Assert.Contains(
            ReviewJson.ReadGates(_files.ReadAllText(passing)).Gates,
            gate => gate.Passed);

        _files.ClearFaults();
        ReviewGatesService.UpdateOutReportForRefusal(_files, _paths, _environment, passing, [], new DiagnosticReport());

        Assert.False(_files.FileExists(sidecar));
        Assert.Empty(ReviewJson.ReadGates(_files.ReadAllText(passing)).Gates);
    }

    [Fact]
    public void AFailedReportWriteLeavesTheRefusalMarkerUntilAVerifiedRewriteClearsPendingPasses()
    {
        _files.CreateDirectory("/repo/out");
        _files.WriteAllText(
            Report,
            ReviewJson.Write(new GateReport(GateReport.CurrentSchema, [new GateResult("probe", true, 0, "ok")])));

        Assert.True(GateReportTrust.TryRecordExplicitScopeRefusal(_files, _paths, _environment, Report, ["probe"]));
        string sidecar = GateReportTrust.SidecarPath(Report);
        Assert.True(_files.FileExists(sidecar));

        GateReportTrust.TryClearAfterVerifiedWrite(_files, _paths, _environment, Report, reportWriteSucceeded: false);
        Assert.True(_files.FileExists(sidecar));

        _files.WriteAllText(Report, ReviewJson.Write(new GateReport(GateReport.CurrentSchema, [])));
        GateReportTrust.TryClearAfterVerifiedWrite(_files, _paths, _environment, Report, reportWriteSucceeded: true);
        Assert.False(_files.FileExists(sidecar));
    }

    [Fact]
    public void ASubsequentRefusalMergesInvalidatedGateIdsIntoAnExistingMarker()
    {
        _files.CreateDirectory("/repo/out");
        _files.WriteAllText(Report, ReviewJson.Write(new GateReport(GateReport.CurrentSchema, [])));

        Assert.True(GateReportTrust.TryRecordExplicitScopeRefusal(_files, _paths, _environment, Report, ["a"]));
        Assert.True(GateReportTrust.TryRecordExplicitScopeRefusal(_files, _paths, _environment, Report, ["b"]));

        IReadOnlyList<string> pending = GateReportTrust.PendingInvalidatedGateIds(_files, _paths, _environment, Report);
        Assert.Equal(["a", "b"], pending.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AnUnknownSchemaSidecarIsNotTrustedForPassClaims()
    {
        _files.CreateDirectory("/repo/out");
        _files.WriteAllText(Report, ReviewJson.Write(new GateReport(GateReport.CurrentSchema, [new GateResult("x", true, 0, "ok")])));
        _files.WriteAllText(
            GateReportTrust.SidecarPath(Report),
            """{"schema":99,"explicitScopeRefusal":true,"invalidatedGateIds":[]}""");

        Assert.False(GateReportTrust.PassClaimTrusted(new InMemoryRepositoryFileStore(_files), Report));
    }

    [Fact]
    public void AnUnreadableSidecarIsNotTrustedForPassClaims()
    {
        _files.CreateDirectory("/repo/out");
        _files.WriteAllText(Report, ReviewJson.Write(new GateReport(GateReport.CurrentSchema, [new GateResult("x", true, 0, "ok")])));
        _files.WriteAllText(GateReportTrust.SidecarPath(Report), "{ not valid trust json");

        Assert.False(GateReportTrust.PassClaimTrusted(new InMemoryRepositoryFileStore(_files), Report));
    }

    [Fact]
    public void ApplyForVerdictStripsPassingRowsWhenTheSidecarIsUnreadable()
    {
        _files.CreateDirectory("/repo/out");
        _files.WriteAllText(Report, ReviewJson.Write(new GateReport(GateReport.CurrentSchema, [new GateResult("x", true, 0, "ok")])));
        _files.WriteAllText(GateReportTrust.SidecarPath(Report), "{ not valid trust json");
        GateReport gates = ReviewJson.ReadGates(_files.ReadAllText(Report));

        GateReport? filtered = GateReportTrust.ApplyForVerdict(_files, _paths, _environment, Report, gates);

        Assert.NotNull(filtered);
        Assert.Empty(filtered!.Gates);
    }

    [Fact]
    public void ApplyForVerdictDropsPendingInvalidatedPassesButKeepsOtherGates()
    {
        _files.CreateDirectory("/repo/out");
        GateReport gates = new(
            GateReport.CurrentSchema,
            [
                new GateResult("stale", true, 0, "old"),
                new GateResult("fresh", false, 1, "failed"),
            ]);
        _files.WriteAllText(Report, ReviewJson.Write(gates));
        _ = GateReportTrust.TryRecordExplicitScopeRefusal(_files, _paths, _environment, Report, ["stale"]);

        GateReport? filtered = GateReportTrust.ApplyForVerdict(_files, _paths, _environment, Report, gates);

        Assert.NotNull(filtered);
        Assert.DoesNotContain(filtered!.Gates, gate => gate.Id == "stale");
        Assert.Contains(filtered.Gates, gate => gate.Id == "fresh");
    }
}
