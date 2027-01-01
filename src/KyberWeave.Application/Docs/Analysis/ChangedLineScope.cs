using System.ComponentModel;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Docs.Analysis.Claims;
using KyberWeave.Core.Review;

namespace KyberWeave.Core.Docs.Analysis;

/// <summary>The documentation lines a change adds or edits, so an analysis can be limited to what the change wrote.</summary>
/// <param name="repositoryRoot">The absolute root the changed paths are relative to.</param>
/// <param name="addedLines">The added line numbers of each changed file, keyed by repository-relative path.</param>
/// <param name="untracked">The repository-relative paths git does not track yet, whose every line is new.</param>
public sealed class ChangedLineScope(
    string repositoryRoot,
    IReadOnlyDictionary<string, IReadOnlySet<int>> addedLines,
    IReadOnlySet<string> untracked)
{
    /// <summary>Reads the lines changed between the merge base of <paramref name="baseRef"/> and the files on disk.</summary>
    /// <param name="changes">Reads the change from git.</param>
    /// <param name="repositoryRoot">The absolute repository root.</param>
    /// <param name="baseRef">The ref the change is compared with.</param>
    /// <param name="cancellationToken">Cancels the git runs.</param>
    /// <exception cref="InvalidOperationException">
    /// The change cannot be read. An unknown scope is never an empty one: that would report a clean run.
    /// </exception>
    public static async Task<ChangedLineScope> ReadAsync(
        IGitChangeReader changes,
        string repositoryRoot,
        string baseRef,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        ArgumentNullException.ThrowIfNull(baseRef);

        if (GitChangeParsing.ValidateBase(baseRef) is { } refusal)
            throw Unreadable(refusal);

        try
        {
            // Only the documentation: a whole-change diff can be larger than the process output limit.
            string patch = await changes
                .DiffMatchingSinceMergeBaseAsync(repositoryRoot, baseRef, "*.md", cancellationToken)
                .ConfigureAwait(false);
            IReadOnlyList<ChangedPath> paths = await changes
                .ResolveSinceMergeBaseAsync(repositoryRoot, baseRef, cancellationToken)
                .ConfigureAwait(false);
            return FromPatch(repositoryRoot, patch, paths);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or TimeoutException)
        {
            throw Unreadable(exception.Message, exception);
        }
    }

    /// <summary>Whether the claim has at least one line the change added or edited.</summary>
    /// <param name="claim">The claim to look for.</param>
    public bool Touches(Claim claim)
    {
        ArgumentNullException.ThrowIfNull(claim);
        string path = Path.GetRelativePath(repositoryRoot, claim.FilePath).Replace('\\', '/');
        return untracked.Contains(path)
            || (addedLines.TryGetValue(path, out IReadOnlySet<int>? lines)
                && lines.Any(line => line >= claim.StartLine && line <= claim.EndLine));
    }

    private static ChangedLineScope FromPatch(string repositoryRoot, string patch, IReadOnlyList<ChangedPath> paths)
    {
        HashSet<string> known = paths.Select(path => path.Path).ToHashSet(StringComparer.Ordinal);
        Dictionary<string, IReadOnlySet<int>> added = new(StringComparer.Ordinal);
        foreach ((string path, List<SuppressionScan.AddedLine> lines) in SuppressionScan.ParseAddedLines(patch))
        {
            // git escapes some file names in a diff. The lines would then sit under a name no document has, and
            // the run would look clean.
            if (!known.Contains(path))
                throw new InvalidOperationException($"the diff names '{path}', which is not in git's list of changed files.");

            added[path] = lines.Select(line => line.Number).ToHashSet();
        }

        return new ChangedLineScope(
            repositoryRoot,
            added,
            paths.Where(path => path.Kind == ChangeKind.Untracked)
                .Select(path => path.Path)
                .ToHashSet(StringComparer.Ordinal));
    }

    private static InvalidOperationException Unreadable(string reason, Exception? inner = null) =>
        new($"{DocumentationAnalysisRuleIds.ChangeScopeRuleCode}: the changed lines could not be read: {reason.TrimEnd('.')}. "
            + "If the ref is missing, fetch the full history and re-run.", inner);
}
