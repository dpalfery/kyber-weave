using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.Review;

namespace KyberWeave.Application.Review;

/// <summary>Council gate planning refusals extracted from <see cref="ReviewGatesService"/> to keep coupling bounded.</summary>
internal static class ReviewGatesCouncilPlan
{
    internal static ReviewCommandResult? TryRefuseExplicitPaths(
        IWritableFileSystem files,
        IPathResolver paths,
        IProcessEnvironment environment,
        ReviewGatesRequest request,
        FullSuiteSelection fullSuite,
        IReadOnlyList<string>? changed,
        DiagnosticReport report)
    {
        if (!ReviewGateReporting.TryRefuseExplicitPathsForCouncil(request.Paths, fullSuite.Admitted, changed, report))
            return null;

        IReadOnlyList<string> invalidate = request.Gates.Count > 0
            ? request.Gates
            : [.. fullSuite.Admitted.Select(gate => gate.Id)];
        return ReviewGatesService.RefuseWithEmptyReport(files, paths, environment, request, report, invalidate);
    }

    internal static ReviewCommandResult? TryRefuseMissingRequirements(
        IWritableFileSystem files,
        IPathResolver paths,
        IProcessEnvironment environment,
        ReviewGatesRequest request,
        string root,
        int parallelism,
        FullSuiteSelection fullSuite,
        IReadOnlyList<string>? changed,
        DiagnosticReport report,
        IGateRunService gateRunner)
    {
        if (!request.Council && !request.All)
            return null;

        IReadOnlyList<MissingGateRequirement> missing = gateRunner.MissingRequirements(
            new ReviewConfig { Gates = fullSuite.Admitted, Parallelism = parallelism },
            root,
            changed);
        if (missing.Count == 0)
            return null;

        foreach (MissingGateRequirement requirement in missing)
        {
            report.Add(new Diagnostic(
                ReviewGateReporting.GateNotStarted,
                Severity.Error,
                $"{requirement.GateId}: required path '{requirement.Path}' is missing, so the gate cannot start. {requirement.Fix}, then run the review again.",
                requirement.GateId));
        }

        IReadOnlyList<string> invalidate = request.Gates.Count > 0
            ? request.Gates
            : [.. fullSuite.Admitted.Select(gate => gate.Id)];
        return ReviewGatesService.RefuseWithEmptyReport(files, paths, environment, request, report, invalidate);
    }
}
