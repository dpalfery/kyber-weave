using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.Review;

namespace KyberWeave.Application.Review;

/// <summary>Refuses a warning suppression the change adds unless it states a reason, and lists added AI-slop scanner ignores.</summary>
/// <param name="scanner">Scans the lines the change adds.</param>
/// <param name="files">Probes the repository path.</param>
/// <param name="paths">Resolves the path the caller spelled.</param>
/// <param name="environment">Names the working directory a relative path resolves against.</param>
public sealed class ReviewSuppressionsService(
    ISuppressionScanService scanner,
    IFileSystem files,
    IPathResolver paths,
    IProcessEnvironment environment) : IReviewSuppressionsService
{
    /// <inheritdoc />
    public async Task<ReviewCommandResult> RunAsync(
        ReviewSuppressionsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryPrepare(request, out string root, out string baseRef, out DiagnosticReport report, out ReviewCommandResult? failure))
            return failure;

        SuppressionScanResult result = await scanner.ScanAsync(root, baseRef, cancellationToken).ConfigureAwait(false);
        return Report(result, baseRef, report);
    }

    /// <summary>The directory the request names and the ref it is judged against, or the refusal to return.</summary>
    private bool TryPrepare(
        ReviewSuppressionsRequest request,
        out string root,
        out string baseRef,
        out DiagnosticReport report,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out ReviewCommandResult? failure)
    {
        report = new DiagnosticReport();
        try
        {
            root = paths.GetFullPath(request.Path, environment.CurrentDirectory);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException
                                       or System.Security.SecurityException)
        {
            root = string.Empty;
            baseRef = string.Empty;
            failure = ReviewCommandResultFactory.Refused($"{ReviewDiagnosticCodes.InvalidInput}: Cannot resolve path '{request.Path}': {ex.Message}");
            return false;
        }

        if (!files.DirectoryExists(root))
        {
            baseRef = string.Empty;
            failure = ReviewCommandResultFactory.Refused($"{ReviewDiagnosticCodes.InvalidInput}: '{root}' is not a directory");
            return false;
        }

        baseRef = request.BaseRef ?? SuppressionScan.DefaultBase;
        if (GitChangeParsing.ValidateBase(baseRef) is { } baseProblem)
        {
            failure = ReviewCommandResultFactory.Refused($"{ReviewDiagnosticCodes.InvalidInput}: {baseProblem}");
            return false;
        }

        failure = null;
        return true;
    }

    /// <summary>The report for what the scan found: a failure to read the change, or each unreasoned suppression.</summary>
    private static ReviewCommandResult Report(
        SuppressionScanResult result,
        string baseRef,
        DiagnosticReport report)
    {
        if (result.Failure is { } failure)
        {
            report.Add(new Diagnostic(
                ReviewSuppressionOutcome.ChangeUnreadable,
                Severity.Error,
                $"Nothing was scanned: the change against '{baseRef}' could not be read ({failure}).",
                "review suppressions",
                Hint: "Run this inside a git repository that already has a commit, or name the ref to compare " +
                      "with using --base."));
            return ReviewCommandResultFactory.Reported(1, report);
        }

        foreach (SuppressionFinding finding in result.Findings)
        {
            report.Add(new Diagnostic(
                ReviewSuppressionOutcome.NoReason,
                Severity.Error,
                $"{finding.Path}:{finding.Line}: the added {finding.Form} states no reason.",
                finding.Path,
                finding.Path,
                Hint: $"Say why the suppression is needed: put '{SuppressionScan.ReasonToken} <why>' on the same " +
                      $"line or the line above. The line reads: {finding.Excerpt}",
                StartLine: finding.Line,
                EndLine: finding.Line));
        }

        foreach (SuppressionFinding ignore in result.ScannerIgnores)
        {
            report.Add(new Diagnostic(
                ReviewSuppressionOutcome.ScannerException,
                Severity.Warning,
                $"{ignore.Path}:{ignore.Line}: the change adds a {ignore.Form}, which hides a finding from an AI-slop scanner.",
                ignore.Path,
                ignore.Path,
                Hint: $"A reviewer judges whether the reason is true; fixing the code is better. The line reads: {ignore.Excerpt}",
                StartLine: ignore.Line,
                EndLine: ignore.Line));
        }

        foreach (string path in result.ScannerConfigChanges)
        {
            report.Add(new Diagnostic(
                ReviewSuppressionOutcome.ScannerException,
                Severity.Warning,
                $"{path}: the change edits an AI-slop scanner's baseline or configuration, which can hide findings.",
                path,
                path,
                Hint: "A reviewer judges whether the edit weakens the check."));
        }

        foreach (string path in result.UnreadFiles)
        {
            report.Add(new Diagnostic(
                ReviewSuppressionOutcome.UntrackedNotScanned,
                Severity.Warning,
                $"{path}: the untracked file was not scanned, being over the 10 MB scan budget or unreadable.",
                path,
                path,
                Hint: "Check it by hand, or ignore it in git if it is not part of the change."));
        }

        return ReviewCommandResultFactory.Reported(report.HasErrors ? 1 : 0, report);
    }
}
