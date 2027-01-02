using KyberWeave.Core.FileSystem;

namespace KyberWeave.Domain.Review.Rules;

/// <summary>The rules a review uses, and what was wrong with the files they came from.</summary>
/// <param name="Rules">The rules that count: the ones a person wrote, then the ones made from the project's guidance.</param>
/// <param name="Problems">The rule files that were refused, each with the reason.</param>
public sealed record ReviewRuleSet(IReadOnlyList<ReviewRule> Rules, IReadOnlyList<ReviewRuleFileProblem> Problems)
{
    /// <summary>Where a project keeps the rules it wrote.</summary>
    public const string WrittenFile = UserStatePaths.ReviewRulesRelativePath;

    /// <summary>Where the rules made from the project's guidance are kept.</summary>
    public const string GeneratedFile = UserStatePaths.GeneratedReviewRulesRelativePath;

    /// <summary>The project's review guidance, in prose.</summary>
    public const string GuidanceFile = "REVIEW.md";

    /// <summary>The ids of the generated rules nobody committed yet. What they hit is a note, not a finding.</summary>
    public IReadOnlySet<string> Unconfirmed { get; init; } = new HashSet<string>();

    /// <summary>The statements of the guidance about structure that code cannot decide.</summary>
    public IReadOnlyList<ReviewJudgment> Judgment { get; init; } = [];

    /// <summary>The files in which the project wrote its rules down.</summary>
    public IReadOnlyList<string> Guidance { get; init; } = [];

    /// <summary>The ones among <see cref="Guidance"/> that are new or changed since rules were made from them.</summary>
    public IReadOnlyList<string> Changed { get; init; } = [];

    /// <summary>The places in the setting for guidance that hold no file.</summary>
    public IReadOnlyList<string> WithoutFiles { get; init; } = [];

    /// <summary>Whether a file decides how a change is judged.</summary>
    /// <param name="path">The repository-relative path.</param>
    public bool IsJudgedBy(string path) =>
        path is WrittenFile or GeneratedFile or GuidanceFile or UserStatePaths.RepositoryConfigRelativePath || Guidance.Contains(path, StringComparer.Ordinal);
}

/// <summary>A rule file that was refused.</summary>
/// <param name="File">The repository-relative file.</param>
/// <param name="Reason">What is wrong with it.</param>
public sealed record ReviewRuleFileProblem(string File, string Reason);

/// <summary>A statement of the review guidance that needs judgment.</summary>
/// <param name="Quote">The statement, word for word.</param>
/// <param name="Reason">Why code cannot decide it.</param>
public sealed record ReviewJudgment(string Quote, string Reason)
{
    /// <summary>The repository-relative file it is in.</summary>
    public string File { get; init; } = string.Empty;
}

/// <summary>What was made from the guidance of a project.</summary>
/// <param name="Sources">The files it was made from, each with the fingerprint of the text it had.</param>
/// <param name="Rules">The rules, each with the sentences it comes from.</param>
/// <param name="Judgment">The statements that are left to judgment.</param>
public sealed record GeneratedReviewRules(
    IReadOnlyDictionary<string, string> Sources, IReadOnlyList<ReviewRule> Rules, IReadOnlyList<ReviewJudgment> Judgment)
{
    /// <summary>What a project has before any rule was made.</summary>
    public static GeneratedReviewRules None { get; } = new(new Dictionary<string, string>(StringComparer.Ordinal), [], []);
}
