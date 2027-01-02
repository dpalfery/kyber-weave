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
    /// <summary>
    ///     The results a refused run asked to replace: those of the gates <c>--gate</c> names, else of every admitted gate.
    ///     A run that asked for the whole suite and had no gate admitted leaves no earlier result to stand on.
    /// </summary>
    /// <param name="request">The run.</param>
    /// <param name="admitted">The gates the full-suite rule admitted.</param>
    internal static InvalidatedGates RequestedBy(ReviewGatesRequest request, IReadOnlyList<ReviewGate> admitted)
    {
        IReadOnlyList<string> ids = request.Gates.Count > 0 ? request.Gates : [.. admitted.Select(gate => gate.Id)];
        return ids.Count > 0 ? InvalidatedGates.Of(ids) : InvalidatedGates.All;
    }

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

        return ReviewGatesService.RefuseWithEmptyReport(
            files, paths, environment, request, report, RequestedBy(request, fullSuite.Admitted));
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

        return ReviewGatesService.RefuseWithEmptyReport(
            files, paths, environment, request, report, RequestedBy(request, fullSuite.Admitted));
    }
}
