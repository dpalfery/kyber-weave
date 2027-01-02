using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.FileSystem;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Reports where a change breaks the project's own structure rules, without a model.</summary>
/// <param name="changes">Reads the change.</param>
/// <param name="source">Loads the rules.</param>
/// <param name="lister">Lists the repository's files.</param>
/// <param name="checker">Checks them.</param>
/// <param name="files">Probes the repository path.</param>
/// <param name="paths">Resolves the path the caller spelled.</param>
/// <param name="environment">Names the working directory a relative path resolves against.</param>
public sealed class ReviewRulesService(
    IReviewChangeReader changes,
    IReviewRuleSource source,
    IRepositoryFileLister lister,
    IReviewRuleChecker checker,
    IFileSystem files,
    IPathResolver paths,
    IProcessEnvironment environment) : IReviewRulesService
{
    private const string Subject = "review rules";

    /// <inheritdoc />
    public async Task<ReviewCommandResult> RunAsync(ReviewRulesRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!ReviewRequestRoot.TryResolve(request.Path, files, paths, environment, out string root, out ReviewCommandResult? refused))
            return refused;

        string baseRef = request.BaseRef ?? ConfigRegConfig.DefaultBaseBranch;
        if (GitChangeParsing.ValidateBase(baseRef) is { } problem)
            return ReviewCommandResultFactory.Refused($"{ReviewDiagnosticCodes.InvalidInput}: {problem}");

        DiagnosticReport report = new();
        ReviewedChange? change = null;
        if (!request.All || request.PullRequest)
        {
            try
            {
                change = await changes.ReadAsync(root, baseRef, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                report.Add(new Diagnostic(
                    ReviewRuleOutcome.ChangeUnreadable,
                    Severity.Error,
                    $"Nothing was checked: the change since '{baseRef}' could not be read ({ex.Message}).",
                    Subject,
                    Hint: "Name the branch the change goes to with --base, or list every breach with --all."));
                return ReviewCommandResultFactory.Reported(1, report);
            }
        }

        ReviewRuleSet rules = await source
            .LoadAsync(root, request.PullRequest ? change?.BaseCommit : null, request.Config, cancellationToken)
            .ConfigureAwait(false);
        AddRuleFileState(report, rules);
        IReadOnlyList<string> listed = await lister.ListAsync(root, cancellationToken).ConfigureAwait(false);
        ReviewRuleResult result = await checker.CheckAsync(root, listed, rules.Rules, cancellationToken).ConfigureAwait(false);
        ReviewRuleBreach[] shown = request.All || change is null ? [.. result.Breaches] : [.. AddedBreaches.Of(result.Breaches, change)];
        foreach (ReviewRuleBreach breach in shown)
            report.Add(Describe(breach, rules.Unconfirmed.Contains(breach.Rule.Id)));

        foreach (string remark in result.Remarks)
            report.Add(new Diagnostic(ReviewRuleOutcome.Remark, Severity.Warning, remark, Subject));

        AddRuleEdits(report, rules, change, request.PullRequest);
        report.AddMetric("rules", rules.Rules.Count);
        report.AddMetric("files", result.FilesRead);
        report.AddMetric("breaches", shown.Length);
        bool fails = rules.Problems.Count > 0 || (!request.All && shown.Any(one => SeverityOf(one.Rule) == Severity.Error && !rules.Unconfirmed.Contains(one.Rule.Id)));
        return ReviewCommandResultFactory.Reported(fails ? 1 : 0, report);
    }

    /// <summary>What a reader must know about the rule files before reading what they found.</summary>
    private static void AddRuleFileState(DiagnosticReport report, ReviewRuleSet rules)
    {
        foreach (ReviewRuleFileProblem refusedFile in rules.Problems)
        {
            report.Add(new Diagnostic(
                ReviewRuleOutcome.RuleFileRefused,
                Severity.Error,
                $"No rule of {refusedFile.File} was checked. {refusedFile.Reason}",
                refusedFile.File,
                refusedFile.File,
                Hint: "Correct the file. A rule that cannot be used is never skipped."));
        }

        if (rules.Rules.Count == 0 && rules.Problems.Count == 0)
        {
            report.Add(new Diagnostic(
                ReviewRuleOutcome.Remark,
                Severity.Info,
                $"This project has no structure rules. They go in {ReviewRuleSet.WrittenFile}.",
                Subject));
        }

        foreach (string empty in rules.WithoutFiles)
        {
            report.Add(new Diagnostic(
                ReviewRuleOutcome.Remark,
                Severity.Warning,
                $"review.skeptic.rule-sources names '{empty}', and no file is there.",
                UserStatePaths.RepositoryConfigRelativePath,
                UserStatePaths.RepositoryConfigRelativePath,
                Hint: "Correct the path, or take it out."));
        }

        if (rules.Changed.Count > 0)
        {
            report.Add(new Diagnostic(
                ReviewRuleOutcome.Remark,
                Severity.Info,
                $"No rules were made yet from the present text of {FileNames.Short(rules.Changed)}.",
                Subject,
                Hint: "The next skeptic review makes them. Until then the saved rules count."));
        }
    }

    private static void AddRuleEdits(DiagnosticReport report, ReviewRuleSet rules, ReviewedChange? change, bool isPullRequest)
    {
        foreach (string edited in change?.Files.Select(file => file.Path).Where(rules.IsJudgedBy) ?? [])
        {
            report.Add(new Diagnostic(
                ReviewRuleOutcome.RulesEdited,
                Severity.Warning,
                $"The change edits {edited}, which decides how changes like this one are judged.",
                edited,
                edited,
                Hint: isPullRequest ? "This run used the version on the base branch." : "This run used the edited version."));
        }
    }

    private static Diagnostic Describe(ReviewRuleBreach breach, bool isUnconfirmed) => new(
        ReviewRuleOutcome.Breach,
        isUnconfirmed ? Severity.Info : SeverityOf(breach.Rule),
        $"{breach.Path}:{breach.Line}: `{breach.Subject}` breaks rule `{breach.Rule.Id}`: {breach.Rule.Why}.",
        breach.Path,
        breach.Path,
        Hint: isUnconfirmed
            ? $"This rule is new. It counts once {ReviewRuleSet.GeneratedFile} is committed."
            : $"Change the code, or add an exception for `{breach.Subject}` with its reason to the rule.",
        StartLine: breach.Line,
        EndLine: breach.Line);

    private static Severity SeverityOf(ReviewRule rule) => rule.Severity switch
    {
        "critical" or "major" => Severity.Error,
        "minor" => Severity.Warning,
        _ => Severity.Info
    };
}
