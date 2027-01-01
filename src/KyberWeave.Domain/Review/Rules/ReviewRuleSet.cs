namespace KyberWeave.Domain.Review.Rules;

/// <summary>The rules a review uses, and what was wrong with the files they came from.</summary>
/// <param name="Rules">The rules that count.</param>
/// <param name="Problems">The rule files that were refused, each with the reason.</param>
public sealed record ReviewRuleSet(IReadOnlyList<ReviewRule> Rules, IReadOnlyList<ReviewRuleFileProblem> Problems)
{
    /// <summary>Where a project keeps the rules it wrote.</summary>
    public const string WrittenFile = ".kyber-weave/review-rules.json";

    /// <summary>Where the rules made from <see cref="GuidanceFile"/> are kept.</summary>
    public const string GeneratedFile = ".kyber-weave/review-rules.generated.json";

    /// <summary>The project's review guidance, in prose.</summary>
    public const string GuidanceFile = "REVIEW.md";
}

/// <summary>A rule file that was refused.</summary>
/// <param name="File">The repository-relative file.</param>
/// <param name="Reason">What is wrong with it.</param>
public sealed record ReviewRuleFileProblem(string File, string Reason);
