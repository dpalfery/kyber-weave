using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.FileSystem;
using YamlDotNet.Core;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Loads <c>review.skeptic</c> from the files on disk, or for a pull request from the commit it starts from.</summary>
/// <param name="configs">Loads the configuration on disk.</param>
/// <param name="changes">Reads the configuration at a commit.</param>
public sealed class SkepticSettingsSource(IConfigLoadService configs, IReviewChangeReader changes)
{
    /// <summary>The settings, or why they could not be read.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="configPath">An explicit file, which a caller names for a run they trust.</param>
    /// <param name="commit">The commit to read them from, or null for the files on disk.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<(ReviewSkeptic? Settings, string? Problem)> LoadAsync(
        string root, string? configPath, string? commit, CancellationToken cancellationToken)
    {
        if (commit is null || configPath is not null)
        {
            DiagnosticReport report = new();
            return configs.TryLoad(root, configPath, report, out KyberWeaveConfig config, out _)
                ? (config.Review.Skeptic, null)
                : (null, string.Join(' ', report.Items.Select(one => one.Message)));
        }

        string? text = await changes.ReadAtAsync(root, commit, UserStatePaths.RepositoryConfigRelativePath, cancellationToken).ConfigureAwait(false);
        try
        {
            return (text is null
                ? new ReviewSkeptic()
                : ReviewConfigParser.ParseSkeptic(KyberWeaveYamlParser.Parse(text).Review?.Skeptic, new ReviewSkeptic()), null);
        }
        catch (YamlException ex)
        {
            return (null, $"{UserStatePaths.RepositoryConfigRelativePath} on the base branch cannot be read: {ex.Message}");
        }
    }
}
