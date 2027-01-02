using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Processes;
using KyberWeave.Core.Review;
using KyberWeave.Data.Processes;

namespace KyberWeave.Application.Review;

/// <summary>Requires every warning suppression a change adds to state a reason, judging added lines and never history, and lists added AI-slop scanner ignores and scanner configuration edits.</summary>
/// <param name="programs">Starts git.</param>
/// <param name="fileSystem">Probes the repository root.</param>
/// <param name="files">Reads the untracked files whose every line is added.</param>
/// <param name="paths">Resolves the working directory the caller spelled.</param>
/// <param name="environment">Names the working directory a relative one resolves against.</param>
public sealed class SuppressionScanService(
    IProcessRunner programs,
    IFileSystem fileSystem,
    IBoundedFileReader files,
    IPathResolver paths,
    IProcessEnvironment environment) : ISuppressionScanService
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(60);

    private static readonly string[] DiffPrefixArguments =
        ["diff", "--no-color", "--no-ext-diff", "-U0", "-M", "--relative", "--diff-filter=ACMRT"];

    // By name rather than from the diff: an edit that only removes lines, or removes the file, adds no line to scan.
    private static readonly string[] ScannerConfigPrefixArguments =
        ["diff", "--name-only", "-z", "--no-ext-diff", "--no-renames", "--relative"];

    private static readonly string[] UntrackedArguments =
        ["ls-files", "-z", "--others", "--exclude-standard", "--"];

    /// <inheritdoc />
    public async Task<SuppressionScanResult> ScanAsync(
        string workingDirectory,
        string baseRef,
        CancellationToken cancellationToken = default)
    {
        if (!TryPrepareScan(workingDirectory, baseRef, out string root, out SuppressionScanResult? failure))
            return failure;

        GitRunResult diffResult = await RunGitAsync(
            root,
            SuppressionScan.MaxDiffBytes,
            cancellationToken,
            [.. DiffPrefixArguments, baseRef, "--"]).ConfigureAwait(false);
        if (!TryParseDiff(baseRef, diffResult, out SuppressionCandidates? added, out SuppressionScanResult? diffFailure))
            return diffFailure;

        GitRunResult configResult = await RunGitAsync(
            root,
            SuppressionScan.MaxDiffBytes,
            cancellationToken,
            [.. ScannerConfigPrefixArguments, baseRef, "--", .. SuppressionScan.ScannerConfigPathspecs]).ConfigureAwait(false);
        if (!configResult.Succeeded)
            return new SuppressionScanResult([], $"the changed scanner configuration could not be listed: {configResult.Output}");

        GitRunResult untrackedResult = await RunGitAsync(
            root,
            SuppressionScan.MaxDiffBytes,
            cancellationToken,
            UntrackedArguments).ConfigureAwait(false);
        return FinishScan(root, added, configResult, untrackedResult);
    }

    private bool TryPrepareScan(
        string workingDirectory,
        string baseRef,
        out string root,
        [NotNullWhen(false)] out SuppressionScanResult? failure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseRef);

        try
        {
            root = paths.GetFullPath(workingDirectory, environment.CurrentDirectory);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException
                                       or System.Security.SecurityException)
        {
            root = string.Empty;
            failure = new SuppressionScanResult([], $"'{workingDirectory}' is not a usable path: {ex.Message}");
            return false;
        }

        if (!fileSystem.DirectoryExists(root))
        {
            failure = new SuppressionScanResult([], $"'{root}' is not a directory");
            return false;
        }

        if (GitChangeParsing.ValidateBase(baseRef) is { } baseProblem)
        {
            failure = new SuppressionScanResult([], baseProblem);
            return false;
        }

        failure = null;
        return true;
    }

    private static bool TryParseDiff(
        string baseRef,
        GitRunResult diffResult,
        [NotNullWhen(true)] out SuppressionCandidates? added,
        [NotNullWhen(false)] out SuppressionScanResult? failure)
    {
        if (!diffResult.Succeeded)
        {
            added = null;
            failure = diffResult.ExceededBudget
                ? new SuppressionScanResult([], $"the diff against '{baseRef}' exceeded the 10 MB scan budget")
                : new SuppressionScanResult([], $"the change against '{baseRef}' could not be read: {diffResult.Output}");
            return false;
        }

        added = SuppressionScan.FromDiff(diffResult.Output);
        failure = null;
        return true;
    }

    private SuppressionScanResult FinishScan(
        string root,
        SuppressionCandidates added,
        GitRunResult configResult,
        GitRunResult untrackedResult)
    {
        if (!untrackedResult.Succeeded)
            return new SuppressionScanResult([], $"the untracked files could not be listed: {untrackedResult.Output}");

        string[] untrackedPaths = SplitPaths(untrackedResult.Output);

        List<string> unread = [];

        foreach (string path in untrackedPaths)
        {
            if (added.Has(path))
                continue;

            string fullPath = Path.Combine(root, path);
            if (files.ReadBytes(fullPath, SuppressionScan.MaxDiffBytes) is { } content)
                _ = added.AddUntracked(path, content);
            else if (fileSystem.FileExists(fullPath))
                unread.Add(path);
        }

        return new SuppressionScanResult(added.Findings(), null)
        {
            ScannerIgnores = added.ScannerIgnores(),
            UnreadFiles = unread,
            ScannerConfigChanges =
            [
                .. SplitPaths(configResult.Output)
                    .Union(untrackedPaths.Where(SuppressionScan.IsScannerConfig), StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal),
            ],
        };
    }

    private static string[] SplitPaths(string output) =>
        [.. output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal)];

    private readonly record struct GitRunResult(bool Succeeded, string Output, bool ExceededBudget = false);

    private async Task<GitRunResult> RunGitAsync(
        string workingDirectory,
        long maxOutputBytes,
        CancellationToken cancellationToken,
        params string[] arguments)
    {
        try
        {
            ProcessResult result = await programs.RunAsync(
                "git", ["-c", "core.fsmonitor=false", .. arguments], workingDirectory, GitTimeout, maxOutputBytes, cancellationToken).ConfigureAwait(false);
            return ToGitRunResult(arguments, result);
        }
        catch (OutputLimitExceededException ex)
        {
            return new GitRunResult(false, ex.Message.Trim(), ExceededBudget: true);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or TimeoutException or IOException)
        {
            return new GitRunResult(false, ex.Message.Trim());
        }
    }

    private static GitRunResult ToGitRunResult(string[] arguments, ProcessResult result) =>
        result.ExitCode == 0
            ? new GitRunResult(true, result.StandardOutput)
            : new GitRunResult(false, $"git {string.Join(' ', arguments)} exited with code {result.ExitCode}: " +
                                      result.StandardError.Trim());
}
