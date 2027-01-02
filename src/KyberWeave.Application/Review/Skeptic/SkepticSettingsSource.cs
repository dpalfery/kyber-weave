using KyberWeave.Application.Review.Rules;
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
                ? (WithPlaces(config.Review.Skeptic, config.Ontology), null)
                : (null, string.Join(' ', report.Items.Select(one => one.Message)));
        }

        string? text = await changes.ReadAtAsync(root, commit, UserStatePaths.RepositoryConfigRelativePath, cancellationToken).ConfigureAwait(false);
        try
        {
            if (text is null)
                return (WithPlaces(new ReviewSkeptic(), OntologyConfig.ProductDefaults), null);

            KyberWeaveYamlDocument read = KyberWeaveYamlParser.Parse(text);
            return (
                WithPlaces(ReviewConfigParser.ParseSkeptic(read.Review?.Skeptic, new ReviewSkeptic()), OntologyConfigLoader.Merge(OntologyConfig.ProductDefaults, read.Ontology)),
                null);
        }
        catch (YamlException ex)
        {
            return (null, $"{UserStatePaths.RepositoryConfigRelativePath} on the base branch cannot be read: {ex.Message}");
        }
    }

    private static ReviewSkeptic WithPlaces(ReviewSkeptic read, OntologyConfig ontology) => read.RuleSources is null
        ? read with { RuleSources = RuleSourceList.Usual(ontology.DocsRoots), HasUsualRuleSources = true }
        : read;
}
