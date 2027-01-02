using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Finds and reads the files in which a project wrote its rules down.</summary>
/// <param name="settings">Names them.</param>
/// <param name="lister">Lists the repository's files.</param>
/// <param name="files">Reads them on disk.</param>
/// <param name="changes">Reads them at a commit.</param>
public sealed class RuleGuidance(SkepticSettingsSource settings, IRepositoryFileLister lister, IFileSystem files, IReviewChangeReader changes)
{
    /// <summary>Reads them from disk, or as they were at a commit.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="config">An explicit configuration file, or null.</param>
    /// <param name="commit">The commit, or null for the files on disk.</param>
    /// <param name="known">Files that rules were made from before. A commit can still have one that is gone from the disk.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<GuidanceReading> ReadAsync(
        string root, string? config, string? commit, IEnumerable<string> known, CancellationToken cancellationToken)
    {
        (ReviewSkeptic? mine, string? problem) = await settings.LoadAsync(root, config, commit, cancellationToken).ConfigureAwait(false);
        if (mine is null)
            return new GuidanceReading([], [], new ReviewRuleFileProblem(UserStatePaths.RepositoryConfigRelativePath, problem ?? "It cannot be read."));

        IReadOnlyList<string> sources = mine.RuleSources ?? [];
        IReadOnlyList<string> listed = await lister.ListAsync(root, cancellationToken).ConfigureAwait(false);
        List<GuidanceText> read = [];
        foreach (string path in RuleSourceList.Select(sources, listed.Union(known, StringComparer.Ordinal)))
        {
            try
            {
                if (await TextAsync(root, path, commit, cancellationToken).ConfigureAwait(false) is { } text)
                    read.Add(new GuidanceText(path, text));
            }
            catch (Exception ex) when (FileFailure.Is(ex))
            {
                return new GuidanceReading([], [], new ReviewRuleFileProblem(path, ex.Message));
            }
        }

        return new GuidanceReading(read, mine.HasUsualRuleSources ? [] : RuleSourceList.WithoutFiles(sources, listed), null);
    }

    private async Task<string?> TextAsync(string root, string path, string? commit, CancellationToken cancellationToken)
    {
        if (commit is not null)
            return await changes.ReadAtAsync(root, commit, path, cancellationToken).ConfigureAwait(false);

        string full = Path.Combine(root, path);
        return files.FileExists(full) ? files.ReadAllText(full) : null;
    }
}

/// <summary>One file in which a project wrote rules down.</summary>
/// <param name="Path">The repository-relative path.</param>
/// <param name="Text">What it says.</param>
internal sealed record GuidanceText(string Path, string Text);

/// <summary>The files in which a project wrote its rules down.</summary>
/// <param name="Files">The files, the most important first.</param>
/// <param name="WithoutFiles">The entries of the setting that name no file.</param>
/// <param name="Problem">Why the setting or one of the files could not be read, or null.</param>
internal sealed record GuidanceReading(IReadOnlyList<GuidanceText> Files, IReadOnlyList<string> WithoutFiles, ReviewRuleFileProblem? Problem);
