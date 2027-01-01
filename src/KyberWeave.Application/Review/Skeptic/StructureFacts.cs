using KyberWeave.Application.Review.Rules;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Turns the breaches of the project's own rules that a change adds into findings, one for each rule.</summary>
/// <param name="source">Loads the rules.</param>
/// <param name="checker">Checks them.</param>
public sealed class StructureFacts(IReviewRuleSource source, IReviewRuleChecker checker)
{
    private static readonly string[] JudgingFiles =
        [ReviewRuleSet.WrittenFile, ReviewRuleSet.GeneratedFile, ReviewRuleSet.GuidanceFile, UserStatePaths.RepositoryConfigRelativePath];

    /// <summary>Checks the rules on disk, or for a pull request the ones its base branch has.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="files">The repository's files.</param>
    /// <param name="change">The change.</param>
    /// <param name="commit">The commit to read the rules from, or null for the files on disk.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<(ReviewRuleSet Rules, List<SkepticFinding> Findings, List<string> Notes)> FindAsync(
        string root, IReadOnlyList<string> files, ReviewedChange change, string? commit, CancellationToken cancellationToken)
    {
        ReviewRuleSet rules = await source.LoadAsync(root, commit, cancellationToken).ConfigureAwait(false);
        ReviewRuleResult result = await checker.CheckAsync(root, files, rules.Rules, cancellationToken).ConfigureAwait(false);
        ILookup<bool, ReviewRuleBreach> added = AddedBreaches.Of(result.Breaches, change).ToLookup(breach => rules.Unconfirmed.Contains(breach.Rule.Id));

        List<string> notes =
        [
            .. rules.Problems.Select(problem => $"No rule of `{problem.File}` was checked. {problem.Reason}"),
            .. change.Files.Select(file => file.Path).Intersect(JudgingFiles, StringComparer.Ordinal).Select(file =>
                $"The change edits `{file}`, which decides how it is judged. This review used the {(commit is null ? "edited version" : "version on the base branch")}."),
            .. result.Remarks,
            .. added[true].Select(breach =>
                $"`{breach.Path}:{breach.Line}`: `{breach.Subject}` breaks the new rule `{breach.Rule.Id}`. A new rule counts once `{ReviewRuleSet.GeneratedFile}` is committed.")
        ];
        return (rules, [.. added[false].GroupBy(breach => breach.Rule.Id, StringComparer.Ordinal).Select(Describe)], notes);
    }

    private static SkepticFinding Describe(IEnumerable<ReviewRuleBreach> breaches)
    {
        ReviewRuleBreach[] all = [.. breaches];
        ReviewRuleBreach first = all[0];
        return new SkepticFinding(
            SeverityOf(first.Rule),
            SkepticKind.Structure,
            $"{first.Path}:{first.Line}",
            all.Length == 1 ? $"`{first.Subject}` breaks a rule of this project: {first.Rule.Why}." : $"{all.Length} places break a rule of this project: {first.Rule.Why}.")
        {
            Proof = $"rule `{first.Rule.Id}`",
            Fix = "change the code, or name it with a reason under `except` in the rule",
            Details = all.Length == 1 ? [] : [.. all.Select(breach => $"`{breach.Path}:{breach.Line}`: `{breach.Subject}`")]
        };
    }

    private static ReviewFixLevel SeverityOf(ReviewRule rule) => rule.Severity switch
    {
        "critical" => ReviewFixLevel.Critical,
        "minor" => ReviewFixLevel.Minor,
        "nitpick" => ReviewFixLevel.Nitpick,
        _ => ReviewFixLevel.Major
    };
}
