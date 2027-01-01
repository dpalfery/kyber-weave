using KyberWeave.Core.FileSystem;

namespace KyberWeave.Domain.Review.Rules;

/// <summary>The rules a review uses, and what was wrong with the files they came from.</summary>
/// <param name="Rules">The rules that count: the ones a person wrote, then the ones made from <see cref="GuidanceFile"/>.</param>
/// <param name="Problems">The rule files that were refused, each with the reason.</param>
public sealed record ReviewRuleSet(IReadOnlyList<ReviewRule> Rules, IReadOnlyList<ReviewRuleFileProblem> Problems)
{
    /// <summary>Where a project keeps the rules it wrote.</summary>
    public const string WrittenFile = UserStatePaths.ReviewRulesRelativePath;

    /// <summary>Where the rules made from <see cref="GuidanceFile"/> are kept.</summary>
    public const string GeneratedFile = UserStatePaths.GeneratedReviewRulesRelativePath;

    /// <summary>The project's review guidance, in prose.</summary>
    public const string GuidanceFile = "REVIEW.md";

    /// <summary>The ids of the generated rules nobody committed yet. What they hit is a note, not a finding.</summary>
    public IReadOnlySet<string> Unconfirmed { get; init; } = new HashSet<string>();

    /// <summary>The statements of <see cref="GuidanceFile"/> about structure that code cannot decide.</summary>
    public IReadOnlyList<ReviewJudgment> Judgment { get; init; } = [];

    /// <summary>Whether <see cref="GuidanceFile"/> is not the text the generated rules were made from.</summary>
    public bool IsOutOfDate { get; init; }
}

/// <summary>A rule file that was refused.</summary>
/// <param name="File">The repository-relative file.</param>
/// <param name="Reason">What is wrong with it.</param>
public sealed record ReviewRuleFileProblem(string File, string Reason);

/// <summary>A statement of the review guidance that needs judgment.</summary>
/// <param name="Quote">The statement, word for word.</param>
/// <param name="Reason">Why code cannot decide it.</param>
public sealed record ReviewJudgment(string Quote, string Reason);

/// <summary>What was made from the review guidance.</summary>
/// <param name="Source">The fingerprint of the text it was made from.</param>
/// <param name="Rules">The rules, each with the sentence it comes from.</param>
/// <param name="Judgment">The statements that are left to judgment.</param>
public sealed record GeneratedReviewRules(string Source, IReadOnlyList<ReviewRule> Rules, IReadOnlyList<ReviewJudgment> Judgment);
