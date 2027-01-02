using KyberWeave.Application.Review;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.Review;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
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

        ReviewGatesService.UpdateOutReportForRefusal(_files, _paths, _environment, passing, InvalidatedGates.All, new DiagnosticReport());

        Assert.True(_files.FileExists(sidecar));
        Assert.Contains(
            ReviewJson.ReadGates(_files.ReadAllText(passing)).Gates,
            gate => gate.Passed);

        _files.ClearFaults();
        ReviewGatesService.UpdateOutReportForRefusal(_files, _paths, _environment, passing, InvalidatedGates.All, new DiagnosticReport());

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

        Assert.True(GateReportTrust.TryRecordExplicitScopeRefusal(_files, _paths, _environment, Report, InvalidatedGates.Of(["probe"])));
        string sidecar = GateReportTrust.SidecarPath(Report);
        Assert.True(_files.FileExists(sidecar));

        GateReportTrust.TryClearAfterVerifiedWrite(_files, _paths, _environment, Report, reportWriteSucceeded: false, fresh: []);
        Assert.True(_files.FileExists(sidecar));

        _files.WriteAllText(Report, ReviewJson.Write(new GateReport(GateReport.CurrentSchema, [])));
        GateReportTrust.TryClearAfterVerifiedWrite(_files, _paths, _environment, Report, reportWriteSucceeded: true, fresh: []);
        Assert.False(_files.FileExists(sidecar));
    }

    [Fact]
    public void ASubsequentRefusalMergesInvalidatedGateIdsIntoAnExistingMarker()
    {
        _files.CreateDirectory("/repo/out");
        _files.WriteAllText(Report, ReviewJson.Write(new GateReport(GateReport.CurrentSchema, [])));

        Assert.True(GateReportTrust.TryRecordExplicitScopeRefusal(_files, _paths, _environment, Report, InvalidatedGates.Of(["a"])));
        Assert.True(GateReportTrust.TryRecordExplicitScopeRefusal(_files, _paths, _environment, Report, InvalidatedGates.Of(["b"])));

        InvalidatedGates? pending = GateReportTrust.Pending(_files, _paths, _environment, Report);
        Assert.Equal(["a", "b"], pending?.Ids?.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AnUnknownSchemaSidecarIsNotTrustedForPassClaims()
    {
        _files.CreateDirectory("/repo/out");
        _files.WriteAllText(Report, ReviewJson.Write(new GateReport(GateReport.CurrentSchema, [new GateResult("x", true, 0, "ok")])));
        _files.WriteAllText(
            GateReportTrust.SidecarPath(Report),
            """{"schema":99,"explicitScopeRefusal":true,"invalidatedGateIds":[]}""");

        Assert.False(GateReportTrust.PassClaimTrusted(new InMemoryRepositoryFileStore(_files), _paths, Report));
    }

    /// <summary>Only a refusal is ever written, so a sidecar that says anything else was damaged and covers every gate.</summary>
    [Theory]
    [InlineData("{ not valid trust json")]
    [InlineData("null")]
    [InlineData("""{"schema":1}""")]
    [InlineData("""{"schema":1,"explicitScopeRefusal":false,"invalidatedGateIds":["x"]}""")]
    [InlineData("""{"schema":1,"explicitScopeRefusal":true}""")]
    [InlineData("""{"schema":1,"explicitScopeRefusal":true,"invalidatedGateIds":null}""")]
    [InlineData("""{"schema":1,"explicitScopeRefusal":true,"invalidatedGateIds":[null]}""")]
    public void AnUnreadableSidecarIsNeverTrustedAndNeverRemoved(string sidecar)
    {
        GateReport gates = WritePassing("x");
        _files.WriteAllText(GateReportTrust.SidecarPath(Report), sidecar);

        Assert.False(GateReportTrust.PassClaimTrusted(new InMemoryRepositoryFileStore(_files), _paths, Report));
        Assert.Empty(GateReportTrust.ApplyForVerdict(_files, _paths, _environment, Report, gates)!.Gates);
        GateReportTrust.TryClearAfterVerifiedWrite(_files, _paths, _environment, Report, reportWriteSucceeded: true, gates.Gates);
        Assert.True(_files.FileExists(GateReportTrust.SidecarPath(Report)));
    }

    [Fact]
    public void ASidecarThatIsTooLargeToReadIsNotTrusted()
    {
        _ = WritePassing("x");
        _files.WriteAllText(GateReportTrust.SidecarPath(Report), new string(' ', (8 * 1024 * 1024) + 1));

        Assert.False(GateReportTrust.PassClaimTrusted(new InMemoryRepositoryFileStore(_files), _paths, Report));
    }

    [Fact]
    public void ARefusalOfEveryGateLeavesTheVerdictNoPassAndKeepsTheFailure()
    {
        GateReport gates = new(GateReport.CurrentSchema, [new GateResult("a", true, 0, "old"), new GateResult("b", false, 1, "failed")]);
        _files.CreateDirectory("/repo/out");
        _files.WriteAllText(Report, ReviewJson.Write(gates));
        Assert.True(GateReportTrust.TryRecordExplicitScopeRefusal(_files, _paths, _environment, Report, InvalidatedGates.All));

        GateReport? filtered = GateReportTrust.ApplyForVerdict(_files, _paths, _environment, Report, gates);

        Assert.Equal(["b"], filtered!.Gates.Select(gate => gate.Id));
    }

    /// <summary>A pass that the marker covers and this run did not produce is the stale one the marker is there for.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void TheMarkerGoesOnlyWhenEveryPassItCoversIsFresh(bool isFresh, bool stays)
    {
        GateReport gates = WritePassing("x");
        foreach (InvalidatedGates refused in new[] { InvalidatedGates.All, InvalidatedGates.Of(["x"]) })
        {
            Assert.True(GateReportTrust.TryRecordExplicitScopeRefusal(_files, _paths, _environment, Report, refused));

            GateReportTrust.TryClearAfterVerifiedWrite(_files, _paths, _environment, Report, reportWriteSucceeded: true, isFresh ? gates.Gates : []);

            Assert.Equal(stays, _files.FileExists(GateReportTrust.SidecarPath(Report)));
        }
    }

    /// <summary>A report has one marker, whichever link leads to it.</summary>
    [Theory]
    [InlineData("/repo/linked.json")]
    [InlineData("/repo/linked/report.json")]
    public void ALinkToARefusedReportIsNotTrustedEither(string linked)
    {
        _ = WritePassing("x");
        _files.CreateFileLink("/repo/linked.json", Report);
        _files.CreateDirectoryLink("/repo/linked", "/repo/out");
        InMemoryRepositoryFileStore store = new(_files);
        Assert.True(GateReportTrust.PassClaimTrusted(store, _paths, linked));

        Assert.True(GateReportTrust.TryRecordExplicitScopeRefusal(_files, _paths, _environment, Report, InvalidatedGates.Of(["x"])));
        Assert.False(GateReportTrust.PassClaimTrusted(store, _paths, linked));

        _files.DeleteFile(GateReportTrust.SidecarPath(Report));
        Assert.True(GateReportTrust.TryRecordExplicitScopeRefusal(_files, _paths, _environment, linked, InvalidatedGates.Of(["x"])));
        Assert.False(GateReportTrust.PassClaimTrusted(store, _paths, Report));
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
        _ = GateReportTrust.TryRecordExplicitScopeRefusal(_files, _paths, _environment, Report, InvalidatedGates.Of(["stale"]));

        GateReport? filtered = GateReportTrust.ApplyForVerdict(_files, _paths, _environment, Report, gates);

        Assert.NotNull(filtered);
        Assert.DoesNotContain(filtered!.Gates, gate => gate.Id == "stale");
        Assert.Contains(filtered.Gates, gate => gate.Id == "fresh");
    }

    private GateReport WritePassing(string id)
    {
        GateReport gates = new(GateReport.CurrentSchema, [new GateResult(id, true, 0, "ok")]);
        _files.CreateDirectory("/repo/out");
        _files.WriteAllText(Report, ReviewJson.Write(gates));
        return gates;
    }
}
