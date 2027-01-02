using System.Text.Json;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Loads the structure rules a project keeps in <c>.kyber-weave</c>: its own, and the ones made from its review guidance.</summary>
/// <param name="files">Reads the rule files on disk.</param>
/// <param name="changes">Reads the rule files as they were at a commit.</param>
/// <param name="guidance">Reads what the project wrote down.</param>
public sealed class ReviewRuleSource(IFileSystem files, IReviewChangeReader changes, RuleGuidance guidance) : IReviewRuleSource
{
    /// <inheritdoc />
    public async Task<ReviewRuleSet> LoadAsync(string root, string? commit, string? config, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        List<ReviewRuleFileProblem> problems = [];
        string? written = await ReadAsync(root, commit, ReviewRuleSet.WrittenFile, problems, cancellationToken).ConfigureAwait(false);
        string? generated = await ReadAsync(root, commit, ReviewRuleSet.GeneratedFile, problems, cancellationToken).ConfigureAwait(false);

        IReadOnlyList<ReviewRule> own = written is null ? [] : Written(written, problems);
        GeneratedReviewRules made = (generated is null ? null : Generated(generated, problems)) ?? GeneratedReviewRules.None;
        GuidanceReading read = await guidance.ReadAsync(root, config, commit, made.Sources.Keys, cancellationToken).ConfigureAwait(false);
        if (read.Problem is { } unread)
            problems.Add(unread);
        else
            made = GuidanceRuleMaker.OnlyFrom(made, read.Files);

        HashSet<string> ownIds = own.Select(rule => rule.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        ReviewRule[] added = [.. made.Rules.Where(rule => !ownIds.Contains(rule.Id)).OrderBy(ReviewRuleFileParser.Rank)];

        // Rules read from a commit are committed by definition.
        IReadOnlySet<string> unconfirmed = commit is null && added.Length > 0
            ? await UncommittedAsync(root, added, cancellationToken).ConfigureAwait(false)
            : new HashSet<string>();
        // Where two rules forbid one thing at one place, the first says it: a person's own, then one that is accepted.
        return new ReviewRuleSet([.. own, .. added.OrderBy(rule => unconfirmed.Contains(rule.Id))], problems)
        {
            Unconfirmed = unconfirmed,
            Judgment = made.Judgment,
            Guidance = [.. read.Files.Select(file => file.Path)],
            Changed = [.. read.Files.Where(file => GuidanceRuleMaker.IsNew(made, file)).Select(file => file.Path)],
            WithoutFiles = read.WithoutFiles
        };
    }

    private async Task<string?> ReadAsync(
        string root, string? commit, string file, List<ReviewRuleFileProblem> problems, CancellationToken cancellationToken)
    {
        if (commit is not null)
            return await changes.ReadAtAsync(root, commit, file, cancellationToken).ConfigureAwait(false);

        try
        {
            string path = Path.Combine(root, file);
            return files.FileExists(path) ? files.ReadAllText(path) : null;
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            problems.Add(new ReviewRuleFileProblem(file, ex.Message));
            return null;
        }
    }

    private async Task<IReadOnlySet<string>> UncommittedAsync(string root, IReadOnlyList<ReviewRule> rules, CancellationToken cancellationToken)
    {
        string? committed = await changes.ReadAtAsync(root, "HEAD", ReviewRuleSet.GeneratedFile, cancellationToken).ConfigureAwait(false);
        HashSet<string> known = (committed is null ? null : GeneratedRuleFile.Parse(committed).Rules)?.Rules.Select(Text).ToHashSet(StringComparer.Ordinal) ?? [];
        return rules.Where(rule => !known.Contains(Text(rule))).Select(rule => rule.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // One more place that says the same is no other rule.
        static string Text(ReviewRule rule) => JsonSerializer.Serialize(rule with { From = [] }, ReviewRuleFileParser.Options);
    }

    private static IReadOnlyList<ReviewRule> Written(string text, List<ReviewRuleFileProblem> problems)
    {
        ReviewRuleFile parsed = ReviewRuleFileParser.Parse(text);
        if (parsed.Problem is { } problem)
            problems.Add(new ReviewRuleFileProblem(ReviewRuleSet.WrittenFile, problem));
        return parsed.Rules;
    }

    private static GeneratedReviewRules? Generated(string text, List<ReviewRuleFileProblem> problems)
    {
        (GeneratedReviewRules? rules, string? problem) = GeneratedRuleFile.Parse(text);
        if (problem is not null)
            problems.Add(new ReviewRuleFileProblem(ReviewRuleSet.GeneratedFile, problem));
        return rules;
    }
}
