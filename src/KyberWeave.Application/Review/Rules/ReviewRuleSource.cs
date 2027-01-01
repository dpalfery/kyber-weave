using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Loads the structure rules a project keeps in <c>.kyber-weave</c>.</summary>
/// <param name="files">Reads the rule files on disk.</param>
/// <param name="changes">Reads the rule files as they were at a commit.</param>
public sealed class ReviewRuleSource(IFileSystem files, IReviewChangeReader changes) : IReviewRuleSource
{
    /// <inheritdoc />
    public async Task<ReviewRuleSet> LoadAsync(string root, string? commit, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        string? text;
        try
        {
            text = commit is null
                ? ReadFromDisk(root)
                : await changes.ReadAtAsync(root, commit, ReviewRuleSet.WrittenFile, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            return new ReviewRuleSet([], [new ReviewRuleFileProblem(ReviewRuleSet.WrittenFile, ex.Message)]);
        }

        if (text is null)
            return new ReviewRuleSet([], []);

        ReviewRuleFile parsed = ReviewRuleFileParser.Parse(text);
        return parsed.Problem is { } problem
            ? new ReviewRuleSet([], [new ReviewRuleFileProblem(ReviewRuleSet.WrittenFile, problem)])
            : new ReviewRuleSet(parsed.Rules, []);
    }

    private string? ReadFromDisk(string root)
    {
        string path = Path.Combine(root, ReviewRuleSet.WrittenFile);
        return files.FileExists(path) ? files.ReadAllText(path) : null;
    }
}
