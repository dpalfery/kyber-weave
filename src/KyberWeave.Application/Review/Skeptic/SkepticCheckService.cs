using KyberWeave.Application.Review.Rules;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Reports what code alone can find in a change.</summary>
/// <param name="facts">Runs the checks.</param>
/// <param name="files">Probes the repository path.</param>
/// <param name="paths">Resolves the path the caller spelled.</param>
/// <param name="environment">Names the working directory a relative path resolves against.</param>
public sealed class SkepticCheckService(
    ISkepticFactCollector facts, IFileSystem files, IPathResolver paths, IProcessEnvironment environment) : ISkepticCheckService
{
    /// <inheritdoc />
    public async Task<ReviewCommandResult> RunAsync(SkepticRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!ReviewRequestRoot.TryResolve(request.Path, files, paths, environment, out string root, out ReviewCommandResult? refused))
            return refused;

        SkepticFactsResult result = await facts.CollectAsync(root, request, needsTestProof: false, cancellationToken).ConfigureAwait(false);
        if (result.Facts is not { } found)
        {
            SkepticReport blocked = new(SkepticStatus.Blocked, [$"{ReviewSkepticOutcome.CannotStart}: {result.Problem}"], []);
            return new ReviewCommandResult(1, Epilogue: SkepticReportWriter.Lines(blocked));
        }

        // A refused rule file is a check that did not run, so the report may not look complete.
        string[] missing = [.. found.Rules.Problems.Select(problem => $"{ReviewSkepticOutcome.Unfinished}: the rules of {problem.File} were not checked")];
        SkepticReport report = new(missing.Length == 0 ? SkepticStatus.Complete : SkepticStatus.Incomplete, missing, found.Findings)
        {
            Similar = found.Similar,
            Suspicious = [.. found.Questions.Select(one => $"`{one.Name}` in `{one.Path}`: {string.Join("; ", one.Hints)}")],
            Notes = found.Notes
        };
        bool fails = missing.Length > 0 || found.Findings.Any(finding => finding.Severity <= ReviewFixLevel.Major);
        return new ReviewCommandResult(fails ? 1 : 0, Epilogue: SkepticReportWriter.Lines(report));
    }
}
